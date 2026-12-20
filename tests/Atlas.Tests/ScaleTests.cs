using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Atlas.Desktop;
using Atlas.Analytics;
using Atlas.Infrastructure;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32.SafeHandles;

namespace Atlas.Tests;

public sealed partial class WindowTests
{
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool DeviceIoControl(SafeFileHandle device, uint code, IntPtr input, uint inputSize,
        IntPtr output, uint outputSize, out uint returned, IntPtr overlapped);

    [AvaloniaFact]
    public async Task ScanWhileDispatcherRemainsResponsive()
    {
        using var fx = new Fixture().Unity();
        var token = TestContext.Current.CancellationToken;
        var full = Environment.GetEnvironmentVariable("ATLAS_SCALE") == "full";
        int units = full ? 80000 : 300;
        await Task.Run(() =>
        {
            Parallel.For(0, (units + 99) / 100, new ParallelOptions
            {
                CancellationToken = token, MaxDegreeOfParallelism = 4
            }, dir =>
            {
                string assets = Path.Combine(fx.Project, $"Assets/Props/{dir:D4}");
                string library = Path.Combine(fx.Project, $"Library/Cache/{dir:D4}");
                Directory.CreateDirectory(assets);
                Directory.CreateDirectory(library);
                for (int i = 0; i < 100; i++)
                {
                    var id = dir * 100 + i;
                    var path = Path.Combine(assets, $"item-{id:D6}.txt");
                    File.WriteAllText(path, $"Atlas fixture {(id == units - 1 ? 0 : id):D6}");
                    File.WriteAllText(path + ".meta", $"fileFormatVersion: 2\nguid: {id + 1:x32}\n");
                    File.WriteAllText(Path.Combine(library, $"{id:D6}.data"), "cache");
                }
            });
            if (full && OperatingSystem.IsWindows())
            {
                using var file = File.Create(Path.Combine(fx.Project, "Library", "sparse.blob"));
                if (!DeviceIoControl(file.SafeFileHandle, 0x900C4, IntPtr.Zero, 0, IntPtr.Zero, 0, out _, IntPtr.Zero))
                    throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                file.SetLength(24L * 1024 * Units.MiB);
            }
        }, token);
        var (db, project, scanner) = ScanTests.Setup(fx);
        using var services = App.BuildServices(new LocalState(fx.State), new TestInteraction());
        var shell = services.GetRequiredService<ShellModel>();
        var window = new MainWindow();
        window.Connect(shell);
        window.Show();
        try
        {
            await shell.InitializeAsync();
            await shell.NavigateAsync(Area.Projects);
            Capture(window, "05-scale");
            long expected = 4L + units * 3 + (full && OperatingSystem.IsWindows() ? 1 : 0);
            using var process = Process.GetCurrentProcess();
            long before = process.WorkingSet64;
            var timer = new Stopwatch();
            var heartbeat = new List<double>();
            var tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
            double last = 0;
            tick.Tick += (_, _) =>
            {
                var now = timer.Elapsed.TotalMilliseconds;
                heartbeat.Add(now - last);
                last = now;
            };
            async Task<object> Measure(string phase)
            {
                heartbeat.Clear();
                last = 0;
                var cpu = process.TotalProcessorTime;
                timer.Restart();
                tick.Start();
                ScanSummary? summary = null;
                await shell.RunAsync("Scan", async _ =>
                {
                    summary = await scanner.ScanAsync(project, token, shell.Progress());
                });
                tick.Stop();
                timer.Stop();
                process.Refresh();
                Assert.NotNull(summary);
                Assert.Equal(expected, summary.Count);
                if (phase == "incremental") Assert.Equal(expected - 1, summary.Reused);
                var gaps = heartbeat.Order().ToArray();
                return new
                {
                    phase, summary.Count, summary.Bytes, summary.Reused,
                    wallMs = Math.Round(timer.Elapsed.TotalMilliseconds, 1),
                    cpuMs = Math.Round((process.TotalProcessorTime - cpu).TotalMilliseconds, 1),
                    peakProcessWorkingSet = process.PeakWorkingSet64,
                    processWorkingSet = process.WorkingSet64,
                    managedBytes = GC.GetTotalMemory(false),
                    dispatcherTicks = gaps.Length,
                    p95GapMs = gaps.Length > 0 ? Math.Round(gaps[(int)(gaps.Length * 0.95)], 1) : 0,
                    longestGapMs = gaps.Length > 0 ? Math.Round(gaps[^1], 1) : 0
                };
            }
            var initial = await Measure("initial");
            fx.Put("Assets/Wave.cs", "class Changed { }");
            var incremental = await Measure("incremental");
            if (full) Assert.True(heartbeat.Count > 0);
            var query = Stopwatch.StartNew();
            var page = await Task.Run(() => db.Files(project.Id, new(Search: "item-02", Sort: FileOrder.Size,
                Descending: true, Limit: 100), token), token);
            query.Stop();
            if (full) Assert.Equal(100, page.Items.Count);
            async Task<object> MeasureChecks(string topic)
            {
                heartbeat.Clear();
                last=0;
                var cpu=process.TotalProcessorTime;
                int found=-1;
                var diagnostics=new DiagnosticService(db,new());
                timer.Restart();
                tick.Start();
                await shell.RunAsync(topic, async ct =>
                {
                    found=await diagnostics.CheckAsync(db.Get(project.Id)!,new(),topic,ct,shell.Progress());
                });
                timer.Stop();
                tick.Stop();
                process.Refresh();
                var gaps=heartbeat.Order().ToArray();
                Assert.True(found>=0,shell.Notice);
                if(topic==DiagnosticService.Duplicates)
                {
                    var pair=Assert.Single(db.Findings(project.Id,topic).Items);
                    Assert.Equal("duplicate",pair.Code);
                    Assert.Equal(20,pair.Recoverable);
                }
                return new
                {
                    topic, found, wallMs=Math.Round(timer.Elapsed.TotalMilliseconds,1),
                    cpuMs=Math.Round((process.TotalProcessorTime-cpu).TotalMilliseconds,1),
                    peakProcessWorkingSet=process.PeakWorkingSet64, dispatcherTicks=gaps.Length,
                    p95GapMs=gaps.Length>0 ? Math.Round(gaps[(int)(gaps.Length*.95)],1) : 0,
                    longestGapMs=gaps.Length>0 ? Math.Round(gaps[^1],1) : 0
                };
            }
            var checks=await MeasureChecks(DiagnosticService.Problems);
            var duplicates=await MeasureChecks(DiagnosticService.Duplicates);
            if (full && Environment.GetEnvironmentVariable("ATLAS_REPORT") is string report)
            {
                var data = new
                {
                    utc = DateTime.UtcNow, os = Environment.OSVersion.ToString(), cpuCount = Environment.ProcessorCount,
                    runtime = Environment.Version.ToString(), processWorkingSetBefore = before, initial, incremental, checks, duplicates,
                    searchMs = Math.Round(query.Elapsed.TotalMilliseconds, 1), searchMatches = page.Total,
                    databaseBytes = new FileInfo(db.FilePath).Length
                };
                await File.WriteAllTextAsync(report, JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true }), token);
            }
        }
        finally { window.Close(); }
    }
}
