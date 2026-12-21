using System.Diagnostics;
using System.Text.Json;
using Atlas.Core;
using Atlas.Desktop;
using Atlas.Desktop.Controls;
using Atlas.Engineering;
using Atlas.Infrastructure;
using Atlas.Validation;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.Tests;

public sealed partial class NativeWindowTests
{
    const string NativeData="ATLAS_ADVANCED_SET";
    const string NativeRecord="advanced-native.json";
    sealed record AdvancedSet(string Source,string Revision,string Frames,string Model,int Assets);

    // Reuse only the generated scale cases, never a project path supplied as an environment variable.
    static AdvancedSet? ScaleInput()
    {
        if(Environment.GetEnvironmentVariable(NativeData) is not string set)return null;
        var ids=set.Split(',');
        Assert.Equal(4,ids.Length);
        var parent=SafeFileSystem.Root(Path.Combine(SampleTests.Root,"artifacts","Advanced"));
        string Case(int index,string kind)
        {
            string id=ids[index];
            Assert.Matches(@"\Ascale-[0-9a-f]{10}\z",id);
            string home=SafeFileSystem.Root(SafeFileSystem.Child(parent,id));
            using var run=JsonDocument.Parse(Streams.Text(SafeFileSystem.Child(home,kind+".json"),16384,true));
            var data=run.RootElement;
            Assert.True(data.GetProperty("synthetic").GetBoolean());
            Assert.Equal(kind,data.GetProperty("workload").GetString());
            Assert.Equal(JsonValueKind.Null,data.GetProperty("error").ValueKind);
            return home;
        }
        (string Root,int Count) ProjectRoot(int index,string kind)
        {
            var folder=Case(index,kind);
            var flag=Streams.Text(SafeFileSystem.Child(folder,".atlas-scale-lab"),128,true).Split('\n');
            Assert.Equal(ids[index],flag[0]);
            Assert.True(int.TryParse(flag[1],out int count));
            Assert.InRange(count,512,200000);
            return (SafeFileSystem.Root(SafeFileSystem.Child(folder,"Bahía 音")),count);
        }
        var (first,count)=ProjectRoot(0,"seed");
        var other=ProjectRoot(1,"revision");
        Assert.Equal(count,other.Count);
        return new(first,other.Root,SafeFileSystem.Child(Case(2,"frames"),"synthetic.performance.json"),
            SafeFileSystem.Child(Case(3,"dense"),"Shoal-000.ply"),count);
    }

    [Fact]
    public async Task AdvancedToolsNativeWindow()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(),"Exercises the Windows dispatcher on a non-input desktop.");
        const string marker="atlas-advanced-only.flag";
        var ct=TestContext.Current.CancellationToken;
        if(Environment.GetEnvironmentVariable("ATLAS_NATIVE_CHILD") is string root)
        {
            Assert.Equal(SafeFileSystem.Root(Path.Combine(Path.GetTempPath(),"Atlas.TestRuns")),Path.GetDirectoryName(root));
            Assert.True(Guid.TryParseExact(Path.GetFileName(root),"N",out _));
            Assert.True(File.Exists(SafeFileSystem.Child(SafeFileSystem.Root(root),marker)));
            try { await RunWindow(root,ExerciseAdvanced); }
            catch(Exception ex)
            {
                await File.WriteAllTextAsync(Path.Combine(root,"native-error.txt"),ex.ToString(),CancellationToken.None);
                throw;
            }
            return;
        }
        using var lab=new Fixture();
        await File.WriteAllTextAsync(Path.Combine(lab.Home,marker),"Lab only",ct);
        await LaunchIsolated(lab.Home,ct,advanced:true);
        var json=await File.ReadAllTextAsync(Path.Combine(lab.Home,NativeRecord),ct);
        using var report=JsonDocument.Parse(json);
        var info=report.RootElement;
        if(Environment.GetEnvironmentVariable("ATLAS_CAPTURE") is string output)
        {
            await using var dest=new FileStream(SafeFileSystem.Child(SafeFileSystem.Root(output),NativeRecord),FileMode.CreateNew,FileAccess.Write);
            await JsonSerializer.SerializeAsync(dest,info,Pretty,ct);
        }
        Assert.True(info.GetProperty("checkedTools").GetInt32()==5);
        Assert.True(info.GetProperty("errors").GetInt32()==0,json);
        Assert.True(info.GetProperty("retained").GetArrayLength()==0,json);
    }

    sealed record UiProbe(string Name,double ElapsedMs,double ProcessCpuMs,long PeakWorkingSet,long EndWorkingSet,
        int Samples,int Timeouts,double P50Ms,double P95Ms,double MaxMs,double Win32MaxMs,ProcessIo? Io);

    // Both the native window and the Avalonia input-priority queue have to respond.
    static async Task<UiProbe> MeasureUi(MainWindow window,string label,Func<Task> work)
    {
        var handle=window.TryGetPlatformHandle()!.Handle;
        Assert.True(IsWindowVisible(handle));
        Assert.NotEqual(0u,GetWindowThreadProcessId(handle,out uint pid));
        Assert.Equal((uint)Environment.ProcessId,pid);
        using var host=Process.GetCurrentProcess();
        List<double> samples=[];
        double nativePeak=0;
        int timeouts=0;
        var started=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var stop=new ManualResetEventSlim();
        var watcher=Task.Factory.StartNew(()=>
        {
            started.SetResult();
            do
            {
                long begin=Stopwatch.GetTimestamp();
                if(SendMessageTimeout(handle,0,0,0,2,1500,out _)==0)timeouts++;
                nativePeak=Math.Max(nativePeak,Stopwatch.GetElapsedTime(begin).TotalMilliseconds);
                var ack=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                begin=Stopwatch.GetTimestamp();
                Dispatcher.UIThread.Post(ack.SetResult,DispatcherPriority.Input);
                if(!ack.Task.Wait(1500))timeouts++;
                samples.Add(Stopwatch.GetElapsedTime(begin).TotalMilliseconds);
            }while(!stop.Wait(35));
        },CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);
        await started.Task;
        var initial=ProcessIo.Observe(host);
        var start=host.TotalProcessorTime;
        var timer=Stopwatch.StartNew();
        try { await work();window.UpdateLayout(); }
        finally { timer.Stop();stop.Set();await watcher; }
        var io=initial?.Elapsed(host);
        host.Refresh();
        samples.Sort();
        double P(double q)=>Math.Round(samples[(int)Math.Ceiling(q*samples.Count)-1],2);
        return new(label,Math.Round(timer.Elapsed.TotalMilliseconds,1),Math.Round((host.TotalProcessorTime-start).TotalMilliseconds,1),
            host.PeakWorkingSet64,host.WorkingSet64,samples.Count,timeouts,P(.5),P(.95),P(1),Math.Round(nativePeak,2),io);
    }

    static async Task ExerciseAdvanced(string root)
    {
        var input=ScaleInput();
        var ui=new TestInteraction{Accept=true,FolderResult=input?.Source??Path.Combine(root,"output"),Answer="Signal Harbor",Result=0};
        using var services=App.BuildServices(new LocalState(Path.Combine(root,"state")),ui);
        var shell=services.GetRequiredService<ShellModel>();
        var window=new MainWindow();
        window.Connect(shell);window.Show();
        try
        {
            await shell.InitializeAsync();
            var all=new List<UiProbe>();
            var references=new Dictionary<string,WeakReference>();
            void Observe(string key,object value)=>references.Add(key,new WeakReference(value));
            async Task Watch(string name,Func<Task> work)
            {
                var probe=await MeasureUi(window,name,work);
                all.Add(probe);
                Assert.False(shell.Busy);
                await File.AppendAllTextAsync(Path.Combine(root,"watch.jsonl"),JsonSerializer.Serialize(probe)+"\n");
            }
            if(input==null)await shell.OpenDemoAsync();
            else await Watch("register",shell.AddProjectAsync);
            Assert.NotNull(shell.Active);
            if(input!=null)Assert.Equal(input.Source,shell.Active.Root);
            await Watch("index",shell.RebuildAsync);
            var files=shell.Active!.FileCount;
            if(input!=null)Assert.Equal(input.Assets*2+2,files);
            await shell.NavigateAsync(Area.Performance);
            var perf=shell.Section<PerformanceModel>();
            ui.FileResult=input?.Frames;
            if(input==null)await Watch("demo-timeline",perf.SampleAsync);
            else await Watch("import-and-timeline",perf.ImportAsync);
            Assert.True(perf.Timeline,shell.Notice);
            int frames=perf.Series!.Count;
            if(input!=null)
            {
                Assert.True(perf.Series.Capture.Header.Synthetic);
                Assert.Equal(frames-1,perf.Summary!.Peaks[0]);
            }
            await Watch("scrub-zoom-range",async()=>
            {
                await perf.MoveAsync(new(FrameGesture.Focus,frames-1));
                await perf.MoveAsync(new(FrameGesture.Zoom,frames-1,.15));
                await perf.MoveAsync(new(FrameGesture.Select,frames-128,frames-1));
            });
            Assert.Equal(128,perf.Summary!.Span.Count);
            Observe("frames",perf.Series!);
            Observe("traces",perf.Plot!);
            await shell.NavigateAsync(Area.Intelligence);
            Assert.Null(perf.Series);
            var usage=shell.Section<IntelligenceModel>();
            await Watch("reference-analysis",usage.AnalyzeAsync);
            Assert.True(usage.HasGraph,shell.Notice);
            int assets=usage.Graph!.Assets,links=usage.Graph.Links;
            Assert.True(assets>0 && links>0);
            if(input!=null){Assert.Equal(input.Assets,assets);Assert.Equal(assets*3,links);}
            int realized=window.GetVisualDescendants().OfType<ListBox>().Single(b=>b.Classes.Contains("evidence") &&
                b.IsEffectivelyVisible).GetRealizedContainers().Count();
            Assert.InRange(realized,1,70);
            await Watch("filter-and-restore",async()=>
            {
                usage.Find=input==null?"Breakwater.obj":"Item000001.asset";
                await WindowTests.Until(()=>!usage.Filtering);
                Assert.Equal(1,usage.Table.Total);
                usage.Find="";
                await WindowTests.Until(()=>!usage.Filtering);
                Assert.Equal(assets,usage.Table.Total);
            });
            await Watch("transitive-relations",async()=>
            {
                await usage.Table.ActivateAsync();
                usage.Relation=usage.Directions[3];
                await WindowTests.Until(()=>!usage.Filtering);
            });
            int related=usage.Table.Total;
            if(input!=null)Assert.Equal(assets-1,related);
            Observe("graph",usage.Graph!);
            Observe("node",usage.Graph!.Nodes[0]);
            if(usage.Graph.Links>0)Observe("link",usage.Graph.Nodes.First(n=>n.Outgoing.Count>0).Outgoing[0]);
            Observe("inspector",usage.Links[0]);
            if(usage.Table.Selection!=null)Observe("selection",usage.Table.Selection);
            await shell.NavigateAsync(Area.Diff);
            Assert.Null(usage.Graph);
            Assert.Empty(usage.Links);
            Assert.Empty(usage.Table.Rows);
            var diff=shell.Section<DiffModel>();
            if(input!=null)
            {
                ui.FolderResult=input.Revision;
                ui.Result=(int)VersionOrigin.Directory;
                await diff.ChooseSourceAsync("A");
                Assert.Equal(input.Revision,diff.SourceA!.Key);
            }
            Assert.True(diff.CompareReady);
            await Watch("compare-verified",diff.CompareAsync);
            Assert.True(diff.HasPair,shell.Notice);
            int changes=diff.Pair!.Changes.Length;
            Assert.True(changes>0);
            if(input!=null)Assert.Equal(320,changes);
            Observe("comparison",diff.Pair);
            Observe("files",diff.Pair.A.Files);
            await shell.NavigateAsync(Area.Automation);
            Assert.Null(diff.Pair);
            var automation=shell.Section<AutomationModel>();
            ui.Result=0;
            await Watch("draft-and-simulate",async()=>
            {
                await automation.NewAsync();
                automation.Draft!.Name="Native lab";
                await automation.SimulateAsync();
            });
            Assert.Equal(RuleState.Simulated,Assert.Single(automation.Review).State);
            await shell.NavigateAsync(Area.Models);
            var models=shell.Models;
            var path=input?.Model??Path.Combine(shell.Active.Root,"Assets/Harbor/Markers/Breakwater.obj");
            await Watch("inspect-reduce-and-draw",async()=>
            {
                await models.LoadAsync(path);
                Assert.True(models.Loaded,shell.Notice);
                using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(3));
                window.UpdateLayout();
                while(models.Previewing || models.Viewer.Rendering ||
                    models.Viewer.FrameNote=="" && models.Viewer.RenderError=="")await Task.Delay(25,timeout.Token);
            });
            Assert.True(models.HasResult,models.PreviewNote+" "+models.Viewer.RenderError);
            Assert.Empty(models.Viewer.RenderError);
            int triangles=models.Source!.Asset.TriangleCount,reduced=models.Result!.Model.TriangleCount;
            Assert.InRange(reduced,1,triangles-1);
            Observe("inspection",models.Source);
            Observe("geometry",models.Source.Asset);
            Observe("reduced",models.Result.Model);
            await shell.NavigateAsync(Area.Overview);
            Assert.Null(models.Source);
            // Allow deferred bindings and render jobs to relinquish references before inspecting roots.
            window.UpdateLayout();
            await Dispatcher.UIThread.InvokeAsync(()=>{},DispatcherPriority.Background);
            await Task.Delay(150);
            await Task.Run(()=>{GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();});
            var retained=references.Where(x=>x.Value.IsAlive).Select(x=>x.Key).ToArray();
            using var host=Process.GetCurrentProcess();
            var report=new {checkedTools=5,large=input!=null,window.ClientSize.Width,window.ClientSize.Height,window.RenderScaling,
                files,frames,assets,links,realized,related,changes,triangles,reduced,samples=all.Sum(p=>p.Samples),
                errors=all.Sum(p=>p.Timeouts),retained,postGcManaged=GC.GetTotalMemory(false),endWorkingSet=host.WorkingSet64,
                Environment.ProcessorCount,operations=all};
            await File.WriteAllTextAsync(Path.Combine(root,NativeRecord),JsonSerializer.Serialize(report,Pretty));
        }
        finally { window.Close(); }
    }
}
