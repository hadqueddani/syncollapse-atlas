using System.Diagnostics;
using System.Text.Json;
using Atlas.Core;
using Atlas.Desktop;
using Atlas.Engineering;
using Atlas.Infrastructure;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.Tests;

public sealed partial class NativeWindowTests
{
    const string Scale="ATLAS_ENGINEERING_SCALE",Output="ATLAS_ENGINEERING_REPORT";
    static readonly JsonSerializerOptions Pretty=new(){WriteIndented=true};

    [Fact]
    public async Task EngineeringNativeWindowStress()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(),"Exercises the production Win32 dispatcher.");
        var ct=TestContext.Current.CancellationToken;
        const string marker="engineering-only.flag",results="engineering-native.json";
        if(Environment.GetEnvironmentVariable("ATLAS_NATIVE_CHILD") is string root)
        {
            var container=SafeFileSystem.Root(Path.Combine(Path.GetTempPath(),"Atlas.TestRuns"));
            Assert.Equal(container,Path.GetDirectoryName(root));
            Assert.True(Guid.TryParseExact(Path.GetFileName(root),"N",out _));
            Assert.True(File.Exists(SafeFileSystem.Child(SafeFileSystem.Root(root),marker)));
            try { await RunWindow(root,ExerciseEngineering); }
            catch(Exception ex)
            {
                await File.WriteAllTextAsync(Path.Combine(root,"native-error.txt"),ex.ToString(),CancellationToken.None);
                throw;
            }
            return;
        }

        using var f=new Fixture();
        await File.WriteAllTextAsync(Path.Combine(f.Home,marker),"Synthetic data only",ct);
        await LaunchIsolated(f.Home,ct,true);
        var json=await File.ReadAllTextAsync(Path.Combine(f.Home,results),ct);
        using var report=JsonDocument.Parse(json);
        var info=report.RootElement;
        Assert.True(info.GetProperty("changes").GetInt32()>0);
        Assert.True(info.GetProperty("recommendations").GetInt32()>0);
        if(Environment.GetEnvironmentVariable(Scale)=="full" && Environment.GetEnvironmentVariable(Output) is string path)
        {
            Assert.True(info.GetProperty("files").GetInt32()>200000);
            await using var destination=new FileStream(path,FileMode.CreateNew,FileAccess.Write);
            await JsonSerializer.SerializeAsync(destination,info,Pretty,ct);
        }
        Assert.True(info.GetProperty("verified").GetBoolean(),"Native event loop timeout during a measurement.");
    }

    static string SimulatedAsset(int i)=>$"Assets/Grid/{i/100:D4}/Part-{i:D6}."+(i%100==0?"png":"mat");
    // Separate orphan controls from the moved-by-GUID materials in the build report.
    const int UnlistedCount=120;
    static string Unlisted(int n)=>$"Assets/Grid/Unlisted-{n:D3}.mat";
    static long BuildSize(int i,bool current)=>1000L+i%256+(current && i%17==1?1310720L:0L);
    static void MakeProject(string demo,int count)
    {
        var png=SafeFileSystem.Child(demo,"Assets/Harbor/Textures/Tide.png");
        var image=File.ReadAllBytes(png);
        Parallel.For(0,count/100,new ParallelOptions{MaxDegreeOfParallelism=4},d=>
        {
            string folder=Path.Combine(demo,"Assets","Grid",d.ToString("D4"));
            Directory.CreateDirectory(folder);
            File.WriteAllText(folder+".meta",$"fileFormatVersion: 2\nguid: {GuidOffset+d:x32}\nfolderAsset: yes\n");
            for(int i=d*100;i<(d+1)*100;i++)
            {
                var asset=Path.Combine(demo,SimulatedAsset(i));
                if(i%100==0)
                {
                    File.WriteAllBytes(asset,image);
                    File.WriteAllText(asset+".meta",$"fileFormatVersion: 2\nguid: {i+1:x32}\nTextureImporter:\n  isReadable: 1\n");
                }
                else
                {
                    File.WriteAllText(asset,"%YAML 1.1\n--- !u!21 &2100000\nMaterial:\n  m_Name: Part "+i+"\n");
                    File.WriteAllText(asset+".meta",$"fileFormatVersion: 2\nguid: {i+1:x32}\n");
                }
            }
        });
        const int more=1;
        File.WriteAllText(Path.Combine(demo,"Assets","Grid.meta"),$"fileFormatVersion: 2\nguid: {GuidOffset-more:x32}\nfolderAsset: yes\n");
        for(int n=0;n<UnlistedCount;n++)
        {
            var file=Path.Combine(demo,Unlisted(n));
            File.WriteAllText(file,"%YAML 1.1\n--- !u!21 &2100000\nMaterial:\n  m_Name: Unlisted "+n+"\n");
            File.WriteAllText(file+".meta",$"fileFormatVersion: 2\nguid: {2*GuidOffset+n:x32}\n");
        }
        const int tempFiles=40;
        var temp=Path.Combine(demo,"Temp","生成");
        Directory.CreateDirectory(temp);
        for(int i=0;i<tempFiles;i++)File.WriteAllText(Path.Combine(temp,$"File Nº {i}.tmp"),"Atlas");
    }
    const int GuidOffset=10000000;
    static void MakeBuild(string output,int count,bool current)
    {
        using var io=new StreamWriter(new FileStream(output,FileMode.CreateNew,FileAccess.Write));
        long total=Enumerable.Range(0,count).Sum(i=>BuildSize(i,current));
        io.WriteLine("[");
        io.WriteLine(Exchange.Pack(new CaptureHeader("atlas.build",1,"header",Units.Now,"StandaloneWindows64","Unity",
            "6000.3.8f1",current?"Synthetic B":"Synthetic A","Development","DetailedBuildReport",total,Detailed:true,
            Result:"Succeeded",Synthetic:true))+",");
        io.WriteLine(Exchange.Pack(new BuildPart("file","Bench_Data/shared.assets",total))+",");
        for(int i=0;i<count;i++)
        {
            string path=i%10==9?$"Assets/Separate/{i}.mat":SimulatedAsset(i);
            io.WriteLine(Exchange.Pack(new BuildPart("asset",path,BuildSize(i,current),$"{i+1:x32}",Container:"shared.assets",
                Role:i%100==0?"Texture2D":"Material"))+",");
        }
        io.WriteLine(Exchange.Pack(new EndRecord("complete",count+1))+"]");
    }

    sealed record Measurement(string operation,double wallMs,double cpuMs,long peakWorkingSet,long currentWorkingSet,
        int probes,int timeouts,double p95ResponseMs,double maxResponseMs);
    static async Task ExerciseEngineering(string root)
    {
        bool full=Environment.GetEnvironmentVariable(Scale)=="full";
        int count=full?100000:1200;
        var ui=new TestInteraction {FolderResult=Path.Combine(root,"output"),Answer="Signal Harbor",Accept=true};
        using var provider=App.BuildServices(new LocalState(Path.Combine(root,"state")),ui);
        var shell=provider.GetRequiredService<ShellModel>();
        var window=new MainWindow();
        window.Connect(shell);window.Show();
        try
        {
            await shell.InitializeAsync();
            await shell.OpenDemoAsync();
            var project=shell.Active!;
            Assert.True(RelativePath.Under(project.Root,root));
            var handle=window.TryGetPlatformHandle()!.Handle;
            Assert.True(IsWindowVisible(handle));
            Assert.NotEqual(0u,GetWindowThreadProcessId(handle,out uint pid));
            Assert.Equal((uint)Environment.ProcessId,pid);
            using var process=Process.GetCurrentProcess();
            var measurements=new List<Measurement>();
            async Task Watch(string label,Func<Task> work)
            {
                var gaps=new List<double>();
                int timeouts=0;
                using var stop=new ManualResetEventSlim();
                var started=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var watcher=Task.Run(()=>
                {
                    started.SetResult();
                    do
                    {
                        var begin=Stopwatch.GetTimestamp();
                        if(SendMessageTimeout(handle,0,0,0,2,1500,out _)==0)timeouts++;
                        gaps.Add(Stopwatch.GetElapsedTime(begin).TotalMilliseconds);
                    }while(!stop.Wait(35));
                });
                await started.Task;
                process.Refresh();
                var cpu=process.TotalProcessorTime;
                var elapsed=Stopwatch.StartNew();
                try{await work();window.UpdateLayout();}
                finally{elapsed.Stop();stop.Set();await watcher;}
                process.Refresh();
                gaps.Sort();
                var measurement=new Measurement(label,Math.Round(elapsed.Elapsed.TotalMilliseconds,1),
                    Math.Round((process.TotalProcessorTime-cpu).TotalMilliseconds,1),process.PeakWorkingSet64,process.WorkingSet64,
                    gaps.Count,timeouts,Math.Round(gaps[(int)(gaps.Count*.95)],2),Math.Round(gaps[^1],2));
                measurements.Add(measurement);
                Assert.False(shell.Busy);
                if(full)await File.AppendAllTextAsync(Path.Combine(root,"metrics.jsonl"),JsonSerializer.Serialize(measurement)+"\n");
            }
            var a=Path.Combine(root,"before.build.json");
            var b=Path.Combine(root,"after.build.json");
            await shell.NavigateAsync(Area.Builds);
            var builds=shell.Section<BuildModel>();
            await builds.SampleAsync();
            await Task.Run(()=>{MakeProject(project.Root,count);MakeBuild(a,count,false);MakeBuild(b,count,true);});
            await Watch("scan-rebuild",shell.RebuildAsync);
            long files=shell.Active!.FileCount;
            Assert.Equal(project.FileCount+count*2+count/100+41+UnlistedCount*2,files);
            File.AppendAllText(Path.Combine(project.Root,SimulatedAsset(1)),"edited\n");
            await Watch("scan-incremental",shell.ScanAsync);
            ui.FileResult=a;
            await Watch("import-and-display-A",builds.ImportBuildAsync);
            Assert.Equal("Synthetic A",builds.Data?.Header.Label);
            var baseline=builds.Data!.Capture;
            ui.FileResult=b;
            await Watch("import-and-display-B",builds.ImportBuildAsync);
            Assert.Equal(count,builds.Table.Total);
            Assert.True(builds.Data?.Header.Synthetic);
            await builds.SelectBaseAsync(baseline.Id);
            await Watch("compare-including-baseline-resolution",()=>builds.ModeAsync("compare"));
            int changes=builds.Table.Total;
            Assert.Equal(Enumerable.Range(0,count).Count(i=>i%17==1),changes);
            Assert.InRange(builds.Table.Rows.Length,1,180);
            await shell.NavigateAsync(Area.Memory);
            var memory=shell.Section<MemoryModel>();
            await Watch("estimates-including-scan",memory.EstimateAsync);
            Assert.True(memory.HasResult,shell.Notice);
            var objects=memory.Data!.Items.Length;
            Assert.True(objects>=count/100,$"Measured {objects} estimates.");
            await shell.NavigateAsync(Area.Smart);
            var smart=shell.Section<SmartModel>();
            Assert.Contains("Test data excluded",smart.EvidenceSummary);
            await smart.ToggleTestInputsAsync();
            await Watch("recommendations-including-scan-and-diagnostics",smart.AnalyzeAsync);
            Assert.True(smart.HasFindings,shell.Notice);
            Assert.True(smart.Analysis!.Synthetic);
            var recommendations=smart.Analysis!.Items.Length;
            Assert.True(recommendations>=changes,$"{recommendations} recommendations, {changes} regressions.");
            var unlinked=smart.Analysis.Items.Where(x=>x.Rule==Rule.NoReferences)
                .Select(x=>x.Path).ToHashSet(StringComparer.Ordinal);
            // Synthetic records prove neither current inclusion nor disuse. Their matching
            // GUID is historical evidence and must prevent a no-reference recommendation.
            Assert.DoesNotContain(SimulatedAsset(9),unlinked);
            Assert.All(Enumerable.Range(0,UnlistedCount),i=>Assert.Contains(Unlisted(i),unlinked));
            Assert.True(smart.Table.Many,$"Expected more than one page, received {smart.Table.Total} rows for {recommendations} issues.");
            int realized=window.GetVisualDescendants().OfType<ListBox>()
                .Where(x=>x.Classes.Contains("evidence") && x.IsEffectivelyVisible).Single().GetRealizedContainers().Count();
            Assert.InRange(realized,1,70);
            await Watch("filter-and-display",async()=>
            {
                smart.Find="Part-000001";
                await WindowTests.Until(()=>!smart.Filtering);
            });
            Assert.True(smart.Table.Total>0,"Expected a regression for Part-000001.");
            await Watch("repeat-recommendations",smart.AnalyzeAsync);
            Assert.Equal(recommendations,smart.Analysis?.Items.Length);
            int errors=measurements.Sum(x=>x.timeouts);
            var data=new { utc=DateTime.UtcNow,os=Environment.OSVersion.ToString(),runtime=Environment.Version.ToString(),
                cpuCount=Environment.ProcessorCount,window.ClientSize.Width,window.ClientSize.Height,window.RenderScaling,
                synthetic=true,files,objects,packedPerReport=count,reportBytes=new FileInfo(a).Length+new FileInfo(b).Length,
                changes,recommendations,realized,measurements,errors,verified=errors==0 };
            await File.WriteAllTextAsync(Path.Combine(root,"engineering-native.json"),JsonSerializer.Serialize(data,Pretty));
        }
        finally {window.Close();}
    }
}
