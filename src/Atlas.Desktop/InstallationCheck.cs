using Atlas.Infrastructure;
using Atlas.Optimizer;
using Atlas.VersionControl;
using System.Text.Json;

namespace Atlas.Desktop;

/// <summary>Self-contained installation diagnostics. No user workspace, project, network or global configuration.</summary>
internal static class InstallationCheck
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
            Console.WriteLine(MediaJson.Pack(new {ok=true,git=git.Text.Trim(),engine=engine.Version,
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
