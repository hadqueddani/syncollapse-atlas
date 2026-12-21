using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text;
using Atlas.Desktop;
using Atlas.Infrastructure;
using Avalonia;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.Tests;

// Uses production Win32/Skia/HarfBuzz on a fresh, non-input desktop. A separate process keeps the
// native dispatcher independent of the headless Avalonia platform which owns the other UI tests.
public sealed partial class NativeWindowTests
{
    [DllImport("user32", CharSet=CharSet.Unicode, SetLastError=true)]
    static extern nint CreateDesktop(string name, nint device, nint mode, uint flags, uint access, nint attributes);
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    struct Startup
    {
        public int Size;
        public string? Reserved, Desktop, Title;
        public uint X,Y,Width,Height,Columns,Rows,Fill,Flags;
        public short Show, Reserved2;
        public nint Data, In, Out, Error;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Child { public nint Process,Thread; public uint Pid,Tid; }
    [DllImport("kernel32",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool CreateProcess(string app, StringBuilder command, nint procAttributes, nint threadAttributes,
        bool inherit, uint flags, nint environment, string folder, ref Startup startup, out Child child);
    [DllImport("kernel32")] static extern bool CloseHandle(nint h);
    [DllImport("kernel32")] static extern uint GetCurrentThreadId();
    [DllImport("user32")] static extern nint GetThreadDesktop(uint thread);
    [DllImport("user32",CharSet=CharSet.Unicode)]
    static extern bool GetUserObjectInformation(nint obj,int index,StringBuilder info,int bytes,out int used);
    [DllImport("user32")] static extern bool CloseDesktop(nint desk);
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(nint handle, out uint pid);
    [DllImport("user32")] static extern bool IsWindowVisible(nint handle);
    [DllImport("user32",EntryPoint="SendMessageTimeoutW",SetLastError=true)]
    static extern nint SendMessageTimeout(nint handle, uint message, nint wParam, nint lParam, uint flags, uint ms, out nint result);

    [Fact]
    public async Task ScanAndReadReportsInNativeWindow()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "This test uses the Win32 backend.");
        var ct=TestContext.Current.CancellationToken;
        if (Environment.GetEnvironmentVariable("ATLAS_NATIVE_CHILD") is string root)
        {
            string parent=SafeFileSystem.Root(Path.Combine(Path.GetTempPath(),"Atlas.TestRuns"));
            if (Path.GetDirectoryName(root)!=parent || !Guid.TryParseExact(Path.GetFileName(root),"N",out _) ||
                !File.Exists(SafeFileSystem.Child(SafeFileSystem.Root(root),"native-lab.flag"))) throw new InvalidOperationException();
            try { await RunWindow(root); }
            catch(Exception ex)
            {
                await File.WriteAllTextAsync(Path.Combine(root,"native-error.txt"),ex.ToString(),CancellationToken.None);
                throw;
            }
            return;
        }

        using var fixture=new Fixture();
        await File.WriteAllTextAsync(Path.Combine(fixture.Home,"native-lab.flag"),"Atlas test only",ct);
        await LaunchIsolated(fixture.Home, ct);
        string result=await File.ReadAllTextAsync(Path.Combine(fixture.Home,"native-window.json"),ct);
        using var report=JsonDocument.Parse(result);
        var rootElement=report.RootElement;
        Assert.True(rootElement.GetProperty("rebuild").GetProperty("probes").GetInt32()>0);
        Assert.True(rootElement.GetProperty("verified").GetBoolean());
        if (Environment.GetEnvironmentVariable("ATLAS_NATIVE_SCALE")=="full" &&
            Environment.GetEnvironmentVariable("ATLAS_NATIVE_REPORT") is string path)
            await File.WriteAllTextAsync(path,result,ct);
    }

    static async Task LaunchIsolated(string root, CancellationToken ct, bool engineering=false, bool advanced=false)
    {
        // Assign the process desktop at launch, before COM initializes an STA message window.
        string exe=Path.ChangeExtension(typeof(NativeWindowTests).Assembly.Location,".exe");
        var name="AtlasNative_"+Path.GetFileName(root);
        var info=new Startup {Size=Marshal.SizeOf<Startup>(),Desktop=name};
        var method=advanced?nameof(AdvancedToolsNativeWindow):
            engineering?nameof(EngineeringNativeWindowStress):nameof(ScanAndReadReportsInNativeWindow);
        var command=new StringBuilder($"\"{exe}\" -method {typeof(NativeWindowTests).FullName}.{method}");
        var env=new ProcessStartInfo().Environment;
        env["ATLAS_NATIVE_CHILD"]=root;
        var block=string.Join('\0',env.OrderBy(k=>k.Key,StringComparer.OrdinalIgnoreCase).Select(k=>k.Key+"="+k.Value))+"\0\0";
        nint desk=CreateDesktop(name,0,0,0,0x00c7,0);
        if (desk==0) throw new Win32Exception(Marshal.GetLastWin32Error());
        nint memory=Marshal.StringToHGlobalUni(block);
        Child handles=default;
        try
        {
            if (!CreateProcess(exe,command,0,0,false,0x08000400,memory,AppContext.BaseDirectory,ref info,out handles))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            using var child=Process.GetProcessById((int)handles.Pid);
            try { await child.WaitForExitAsync(ct).WaitAsync(TimeSpan.FromMinutes(engineering || advanced?30:5),ct); }
            finally { if (!child.HasExited) child.Kill(true); }
            var error=Path.Combine(root,"native-error.txt");
            Assert.True(child.ExitCode==0,File.Exists(error)?File.ReadAllText(error):$"Native UI test exited with {child.ExitCode}.");
        }
        finally
        {
            Marshal.FreeHGlobal(memory);
            if (handles.Thread!=0) CloseHandle(handles.Thread);
            if (handles.Process!=0) CloseHandle(handles.Process);
            CloseDesktop(desk);
        }
    }

    static async Task RunWindow(string root,Func<string,Task>? exercise=null)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        var result=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sta=new Thread(()=>
        {
            try
            {
                // A failed desktop assignment must abort before creating any window.
                var name=new StringBuilder(256);
                if (!GetUserObjectInformation(GetThreadDesktop(GetCurrentThreadId()),2,name,name.Capacity*2,out _) ||
                    name.ToString()!="AtlasNative_"+Path.GetFileName(root)) throw new InvalidOperationException("Unexpected test desktop.");
                AppBuilder.Configure<App>().UseWin32().UseSkia().UseHarfBuzz().SetupWithoutStarting();
                using var loop=new CancellationTokenSource();
                Dispatcher.UIThread.Post(async ()=>
                {
                    try { await (exercise??Exercise)(root); result.TrySetResult(); }
                    catch (Exception ex) { result.TrySetException(ex); }
                    finally { loop.Cancel(); }
                });
                Dispatcher.UIThread.MainLoop(loop.Token);
            }
            catch (Exception ex) { result.TrySetException(ex); }
        }) { IsBackground=true,Name="Atlas native UI" };
        sta.SetApartmentState(ApartmentState.STA);
        try
        {
            sta.Start();
            await result.Task;
        }
        finally
        {
            if (!sta.Join(10000)) throw new TimeoutException("UI dispatcher did not stop.");
        }
    }

    static async Task Exercise(string root)
    {
        bool full=Environment.GetEnvironmentVariable("ATLAS_NATIVE_SCALE")=="full";
        int folders=full ? 400 : 4;
        var ui=new TestInteraction {FolderResult=Path.Combine(root,"output"),Answer="Signal Harbor"};
        var state=new LocalState(Path.Combine(root,"state"));
        using var services=App.BuildServices(state,ui);
        var shell=services.GetRequiredService<ShellModel>();
        var window=new MainWindow();
        window.Connect(shell);
        window.Show();
        try
        {
            await shell.InitializeAsync();
            await shell.OpenDemoAsync();
            var demo=shell.Active;
            Assert.NotNull(demo);
            Assert.True(shell.Indexed,shell.Notice);
            var handle=window.TryGetPlatformHandle()!.Handle;
            Assert.True(IsWindowVisible(handle));
            Assert.NotEqual(0u,GetWindowThreadProcessId(handle,out uint pid));
            Assert.Equal((uint)Environment.ProcessId,pid);
            await shell.NavigateAsync(Area.Storage);
            await Task.Run(()=>Parallel.For(0,folders,new ParallelOptions {MaxDegreeOfParallelism=4},d=>
            {
                string props=Path.Combine(demo.Root,"Assets","Generated test",d.ToString("D4"));
                string cache=Path.Combine(demo.Root,"Library","Atlas scale",d.ToString("D4"));
                Directory.CreateDirectory(props);
                Directory.CreateDirectory(cache);
                for (int file=0;file<100;file++)
                {
                    int id=d*100+file;
                    string path=Path.Combine(props,$"part-{id:D6}.txt");
                    File.WriteAllText(path,$"Component {id}");
                    File.WriteAllText(path+".meta",$"fileFormatVersion: 2\nguid: {id+1:x32}\n");
                    File.WriteAllText(Path.Combine(cache,$"{id:D6}.bin"),"local cache");
                }
            }));
            using var process=Process.GetCurrentProcess();
            var storage=shell.Section<StorageModel>();
            long expected=demo.FileCount+folders*300L;
            async Task<object> Measure(bool refresh)
            {
                var measurements=new List<double>();
                int timeouts=0;
                using var stop=new ManualResetEventSlim();
                var started=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var watcher=Task.Run(()=>
                {
                    started.SetResult();
                    do
                    {
                        var begin=Stopwatch.GetTimestamp();
                        // WM_NULL only reaches this test process's own window.
                        if (SendMessageTimeout(handle,0,0,0,2,1500,out _)==0) timeouts++;
                        measurements.Add(Stopwatch.GetElapsedTime(begin).TotalMilliseconds);
                    } while (!stop.Wait(35));
                });
                await started.Task;
                var before=process.TotalProcessorTime;
                var timer=Stopwatch.StartNew();
                try
                {
                    if (refresh) await shell.ScanAsync();
                    else await shell.RebuildAsync();
                }
                finally {timer.Stop();stop.Set();await watcher;}
                process.Refresh();
                Assert.Equal(0,timeouts);
                Assert.True(storage.Latest?.Count==expected,shell.Notice);
                Assert.Equal(expected,storage.Categories.Sum(x=>x.Count));
                Assert.True(storage.HasMap);
                Assert.Equal(refresh ? expected-1 : 0,storage.Latest!.Reused);
                Assert.False(shell.Busy);
                measurements.Sort();
                return new { files=expected,reused=storage.Latest.Reused,wallMs=Math.Round(timer.Elapsed.TotalMilliseconds,1),
                    cpuMs=Math.Round((process.TotalProcessorTime-before).TotalMilliseconds,1),peakWorkingSet=process.PeakWorkingSet64,
                    probes=measurements.Count,timeouts,p95ResponseMs=Math.Round(measurements[(int)(measurements.Count*0.95)],2),
                    maxResponseMs=Math.Round(measurements[^1],2) };
            }
            var rebuild=await Measure(false);
            File.AppendAllText(Path.Combine(demo.Root,"Assets","Generated test","0000","part-000000.txt")," edit");
            var incremental=await Measure(true);
            Assert.True(storage.HasHistory);
            await shell.GoFileAsync("Assets/Harbor/Textures/Tide.png");
            Assert.Equal("Assets/Harbor/Textures/Tide.png",shell.Section<AssetsModel>().Selected?.Path);
            await shell.NavigateAsync(Area.Diagnostics);
            var diagnostics=shell.Section<DiagnosticsModel>();
            await diagnostics.ChangeTabAsync("2");
            await diagnostics.CheckAsync();
            Assert.Contains(diagnostics.Results,r=>r.Data.Code=="duplicate" && r.Data.Path.Contains("Tide"));
            var data=new { utc=DateTime.UtcNow,os=Environment.OSVersion.ToString(),runtime=Environment.Version.ToString(),
                cpuCount=Environment.ProcessorCount,window.ClientSize.Width,window.ClientSize.Height,window.RenderScaling,
                rebuild,incremental,verified=true };
            await File.WriteAllTextAsync(Path.Combine(root,"native-window.json"),
                JsonSerializer.Serialize(data,new JsonSerializerOptions {WriteIndented=true}));
        }
        finally { window.Close(); }
    }
}
