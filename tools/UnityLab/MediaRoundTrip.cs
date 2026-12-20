// Compile against the exact desktop DLLs in a disposable lab. No arbitrary project arguments.
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json;
using Atlas.Infrastructure;
using Atlas.Optimizer;

internal static class MediaRoundTrip
{
    static void Require(bool passed, string issue)
    {
        if (!passed) throw new InvalidDataException(issue);
    }

    static async Task Main()
    {
        using var clock = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var ct = clock.Token;
        var runner = SafeFileSystem.Root(AppContext.BaseDirectory);
        var lab = SafeFileSystem.Root(Path.GetDirectoryName(runner)!);
        var folder = Path.GetFileName(runner);
        Require(folder.EndsWith(".runner", StringComparison.Ordinal) &&
            Path.GetFileName(lab) == "UnityLab" && Path.GetFileName(Path.GetDirectoryName(lab)) == "artifacts",
            "Use the temporary Atlas lab.");
        var project = SafeFileSystem.Root(SafeFileSystem.Child(lab, folder[..^7]));
        Require(!SafeFileSystem.EditorActive(project), "The test editor is still open.");
        var proof = SafeFileSystem.NewDirectory(lab, folder[..^7] + ".proof");
        Directory.CreateDirectory(proof);
        var state = new LocalState(SafeFileSystem.NewDirectory(proof,"data"));
        var reports = Directory.CreateDirectory(SafeFileSystem.NewDirectory(proof, "results")).FullName;
        var recovered = Directory.CreateDirectory(SafeFileSystem.NewDirectory(proof, "recovered")).FullName;
        var image = SafeFileSystem.Child(project, "Assets/Harbor/Textures/Tide.png");
        var wave = SafeFileSystem.Child(project, "Assets/Harbor/Audio/Signal pair.wav");
        var store = new MediaStore(state);
        var processes = new ToolProcess();
        var probe = new MediaProbe(processes);
        var engine = await new EngineDiscovery(processes).DetectAsync(ToolPair.Resolve(),ct);
        var limits = new MediaSettings(Workers:1,Destination:reports);
        var scan = await new MediaCatalog(store,probe,state).AnalyzeAsync([project],engine,limits,ct,assetsOnly:true);
        Require(scan.ProblemCount == 0, "Failed to read the included example.");
        var texture = scan.Files.Single(i=>i.Path==image);
        var sound = scan.Files.Single(i=>i.Path==wave);
        // The check will operate only on these exact original files and their sample identities.
        Require(texture.Sha256 == "63c78fb9f7593c89befe19b1440310113dec6df5aec9648f7ba59fa42113034d" &&
            texture.Unity.Guid == "a822023fe3b9369488966793e8125392" && texture.Unity.Root==project &&
            sound.Sha256 == "912e2402a2fc07e799aa8f84fa4b8b2d3f87a92dd3ce6c7db67d7df764a3304d" &&
            sound.Unity.Guid == "e253d82e244ff7443ba44d8b33746239" && sound.Unity.Root==project &&
            engine.Tools?.Bundled==true, "Wrong fixture or engine.");
        var planner = new OutputPlanner(state);
        var transaction = new MediaTransaction(state,store,planner,new MediaEncoder(processes,probe,new MediaViews(processes)));
        var queue = new MediaQueue(transaction,store);
        async Task<MediaJob> ConvertOne(MediaInput input, Preset preset, OutputMode mode)
        {
            var job = MediaJob.New(input,preset);
            store.Save(job);
            var plan = planner.Prepare([job],mode,limits,engine,ct);
            Require(plan.Blocked==0 && plan.Jobs.Count==1, "Plan blocked: " + plan.Jobs.Single().Error);
            var result = await queue.RunAsync(plan,null,ct,mode==OutputMode.Replace?plan.Batch:null);
            var record = store.Get(job.Id)!;
            Require(result.Processed==1 && record.Verified, "Output failed: " + record.Error);
            return record;
        }
        var music = await ConvertOne(sound,new Preset("Game Music",new Recipe(Family.Audio,"flac")),OutputMode.External);
        Require(music.Result!.PcmSha256?.Length==64 && await Streams.HashAsync(wave,ct)==sound.Sha256,
            "FLAC verification or source preservation failed.");
        var optimized = await ConvertOne(texture,new Preset("Lossless Optimization",
            new Recipe(Family.Image,"png",Lossless:true,Compression:9)),OutputMode.Replace);
        var output = optimized.Result!;
        var restore = await transaction.RecoverCopyAsync(optimized.Id,recovered,ct);
        Require(output.IdenticalPixels && output.Sha256!=texture.Sha256 &&
            await Streams.HashAsync(image,ct)==output.Sha256 &&
            await Streams.HashAsync(restore,ct)==texture.Sha256 &&
            await Streams.HashAsync(image+".meta",ct)==texture.Unity.MetaHash &&
            await Streams.HashAsync(wave+".meta",ct)==sound.Unity.MetaHash && processes.Active==0,
            "Image or recovery verification failed.");
        var exchange = new MediaExchange(state);
        foreach (var csv in new[]{true,false}) await exchange.ReportAsync(store.History(),reports,csv,ct);
        Console.WriteLine(JsonSerializer.Serialize(new {
            engine=engine.Version, media=scan.Files.Count,
            texture=new {guid=texture.Unity.Guid, input=texture.Size, result=output.Bytes, samePixels=output.IdenticalPixels,
                sourceSha256=texture.Sha256, outputSha256=output.Sha256, recoveryMatches=true},
            audio=new {guid=sound.Unity.Guid, input=sound.Size, result=music.Result.Bytes, pcm=music.Result.PcmSha256,
                sourcePreserved=true}, sidecarsPreserved=true, reports=2
        }));
    }
}
