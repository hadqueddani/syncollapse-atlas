using Atlas.Engineering;
using Atlas.Infrastructure;
using Atlas.Storage;
using Atlas.Unity;
using Microsoft.Extensions.DependencyInjection;
using Atlas.Optimizer;
using Atlas.VersionControl;
using System.Text.Json;

namespace Atlas.Desktop;

/// <summary>Self-contained installation diagnostics. No user workspace, project, network or global configuration.</summary>
internal static partial class InstallationCheck
{
    public static async Task<int> RunAsync()
    {
        string? home=null;
        try
        {
            using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(3));
            var ct=timeout.Token;
            var scratch=Directory.CreateTempSubdirectory("Atlas-Verify-");
            home=SafeFileSystem.Root(scratch.FullName);
            string Folder(string name)=>SafeFileSystem.Root(Directory.CreateDirectory(SafeFileSystem.NewDirectory(home,name)).FullName);
            var state=new LocalState(Folder("state"));
            string input=Folder("sources"),output=Folder("results");
            var runner=new ToolProcess();
            var engine=await new EngineDiscovery(runner).DetectAsync(ToolPair.Resolve(),ct);
            if(engine.Tools?.Bundled!=true)throw new MediaException("engine");
            var git=await runner.RunAsync(GitSession.Included,["--version"],ct,TimeSpan.FromSeconds(8));
            git.Require("git");
            var store=new MediaStore(state);
            var probe=new MediaProbe(runner);
            var planner=new OutputPlanner(state);
            var encoder=new MediaEncoder(runner,probe,new(runner));
            var transaction=new MediaTransaction(state,store,planner,encoder);
            var queue=new MediaQueue(transaction,store);
            async Task Create(string name,string filter,params string[] options)
            {
                var res=await runner.RunAsync(engine.RequireTool(),
                    ["-v","error","-nostdin","-n","-filter_threads","1","-f","lavfi","-i",filter,
                     ..options,"-threads","1",SafeFileSystem.Child(input,name)],ct);
                res.Require("sample");
            }
            await Create("signal.png","testsrc2=s=240x144","-frames:v","1","-update","1");
            await Create("melodía.wav","sine=frequency=520:sample_rate=48000:duration=0.6");
            await Create("atlas.mkv","testsrc2=s=320x256:r=24:duration=0.5","-c:v","ffv1");
            var limits=new MediaSettings(Workers:1,Destination:output,ReserveMiB:16);
            var scan=await new MediaCatalog(store,probe,state).AnalyzeAsync([input],engine,limits,ct);
            if(scan.Files.Count!=3 || scan.ProblemCount!=0)throw new MediaException("probe");
            var jobs=scan.Files.Select(media=>MediaJob.New(media,media.Info.Family switch
            {
                Family.Image=>new("WebP",new(Family.Image,"webp",Quality:80)),
                Family.Audio=>new("FLAC",new(Family.Audio,"flac")),
                _=>new("H.264",new(Family.Video,"mp4",Device:DeviceChoice.Cpu,Speed:Speed.Fast))
            })).ToArray();
            store.SaveJobs(jobs);
            var plan=planner.Prepare(jobs,OutputMode.External,limits,engine,ct);
            var summary=await queue.RunAsync(plan,null,ct);
            var records=store.History();
            if(summary.Processed!=3 || records.Count!=3 || runner.Active!=0)throw new MediaException("verify");
            foreach(var j in records)
                if(!j.Verified || await Streams.HashAsync(j.Result!.Path,ct)!=j.Result.Sha256 ||
                    await Streams.HashAsync(j.Source.Path,ct)!=j.Source.Sha256)throw new MediaException("verify");
            var report=await new MediaExchange(state).ReportAsync(records,output,false,ct);
            using var json=JsonDocument.Parse(await File.ReadAllBytesAsync(report,ct));
            if(json.RootElement.GetProperty("completed").GetInt32()!=3)throw new MediaException("report");
            var engineering=await VerifyEngineeringAsync(state,home,output,ct);
            Console.WriteLine(MediaJson.Pack(new {ok=true,git=git.Text.Trim(),engine=engine.Version,engineering,
                system=Environment.OSVersion.VersionString,runtime=Environment.Version.ToString(),engine.ActiveHardware,
                encoders=records.Select(r=>r.Result!.Encoder),verified=summary.Processed,report=true}));
            return 0;
        }
        catch(Exception ex)
        {
            Console.WriteLine(MediaJson.Pack(new {ok=false,reason=MediaException.Reason(ex)}));
            return 2;
        }
        finally
        {
            if(home!=null)CleanLab(home);
        }
    }
    // Exercise the actual shipped sample, project manager, DI setup, importers and report writer.
    // This uses only the disposable state, never a registered user project or the persistent catalog.
    static async Task<object> VerifyEngineeringAsync(LocalState state,string parent,string output,CancellationToken ct)
    {
        using var services=App.BuildServices(state,new Interaction());
        var hub=services.GetRequiredService<EngineeringWorkspace>();
        var project=await services.GetRequiredService<ProjectManager>().CopySampleAsync(parent,"Signal Harbor",ct);
        await hub.Scanner.ScanAsync(project,ct);
        project=services.GetRequiredService<AtlasDatabase>().Get(project.Id)??throw new MediaException("sample");
        await hub.LoadAsync(project,ct);
        await hub.ImportDemoAsync(project,ct,null);
        int captures=hub.BuildHistory.Length+hub.Inventories.Length+hub.Sessions.Length;
        if(captures!=9 || hub.CurrentBuild==null || hub.Session==null)throw new MediaException("sample");
        var before=await hub.BuildViews.LoadAsync(hub.CurrentBuild,ct);
        var after=await hub.BuildViews.LoadAsync(hub.BuildHistory.Single(c=>c.Header.Label==before.Header.Label &&
            c.Id!=before.Capture.Id),ct);
        var delta=BuildComparison.Compare(before,after,BuildMetric.Packed,ct);
        if(before.Scenes.Length!=2 || delta.OutputDelta!=-10644304 || delta.Links.Length!=0)throw new MediaException("buildEvidence");
        var session=await hub.Captures.LoadAsync(hub.Session,ct);
        if(session.Samples.Length!=15 || session.Used.Peak is not >0)throw new MediaException("sessionEvidence");
        var settings=hub.Settings;
        var input=new AnalysisRequest(settings.Strategy,settings.Device,settings.Budget,hub.Inventory(settings.Device),
            hub.CurrentBuild,hub.Baseline,hub.Session,Layout:hub.BuildHistory.Single(c=>c.Header.Origin=="Bundles"));
        var audit=await hub.Advice.RunAsync(project,new(),input,ct);
        var texture=audit.Memory.Items.Single(m=>m.Resource.Path=="Assets/Harbor/Station/Tidal chart.png");
        var model=MemoryEstimator.Simulate(texture,settings.Device,new(Maximum:2048,Format:"BC3"));
        if(audit.Synthetic || audit.Memory.Stale!=0 || texture.Resource.Origin!=DataOrigin.Editor ||
            model.GpuSaving is not >0)throw new MediaException("inventoryEvidence");
        var size=audit.Items.Single(a=>a.Rule==Rule.TextureSize && a.Path==texture.Resource.Path);
        var plan=OptimizationPlanner.Make(audit,[size.Id],ct);
        if(plan.Steps.Length!=1 || !plan.Editor)throw new MediaException("plan");
        var file=await hub.Reports.WriteAsync(output,EngineeringFormat.Html,()=>EngineeringBook.Plan(new(),plan),ct);
        if(new FileInfo(file).Length<1)throw new MediaException("report");
        var advanced=await VerifyAdvancedAsync(services,hub,project,output,ct);
        return new {captures,advanced,outputDelta=delta.OutputDelta,samples=session.Samples.Length,objects=audit.Memory.Items.Length,
            modeledGpuSaving=model.GpuSaving,findings=audit.Items.Length,plannedFiles=plan.Steps.Length,html=true};
    }

    static void CleanLab(string root)
    {
        try
        {
            if(!Path.GetFileName(root).StartsWith("Atlas-Verify-",StringComparison.Ordinal) ||
                !Atlas.Core.RelativePath.Comparer.Equals(SafeFileSystem.Root(Path.GetTempPath()),Path.GetDirectoryName(root)))return;
            var entries=SafeFileSystem.Walk(root,CancellationToken.None,includeDirectories:true).ToArray();
            foreach(var item in entries.Reverse())
            {
                var path=SafeFileSystem.Child(SafeFileSystem.Root(root),item.Relative);
                if(item.Directory)Directory.Delete(path,false);else File.Delete(path);
            }
            Directory.Delete(root,false);
        }
        catch(Exception ex) when(SafeFileSystem.Recoverable(ex)){ }
    }
}
