using Atlas.Analytics;
using Atlas.Core;
using Atlas.Engineering;
using Atlas.Infrastructure;
using Atlas.Optimizer;
using Atlas.Storage;
using Atlas.Unity;

if(!File.Exists("Atlas.slnx") || args.Length==0) throw new InvalidOperationException("Run in the Atlas repository.");
var lab=SafeFileSystem.Root(Path.GetFullPath("artifacts/UnityLab/Engineering120"));
if(!File.Exists(Path.Combine(lab,".atlas-lab-only")) || !Directory.Exists(Path.Combine(lab,".git")) ||
    SafeFileSystem.EditorActive(lab) || !File.Exists(Path.Combine(lab,"Assets/Harbor/Scenes/Tidal Station.unity")))
    throw new InvalidOperationException("Closed Signal Harbor copy with its own test repository required.");
var state=new LocalState(Directory.CreateDirectory("artifacts/UnityLab/Review120").FullName);
var db=new AtlasDatabase(state);
var store=new EngineeringStore(state);
var importer=new MemoryImporter(store);
var scanner=new Scanner(db,new(),new());
var memory=new MemoryAnalysis(db,store,importer,new(new ToolProcess()),new(state));
var engine=new OptimizationAnalysis(db,store,memory,importer,new(db,new()),new(store));
var executor=new OptimizationExecutor(store,db,state,engine,scanner);
var project=db.Register(new ProjectProbe().Inspect(lab));
var token=CancellationToken.None;
var settings=new Preferences();
var reviewed=await Atlas.VersionControl.GitSession.ConnectAsync(lab,lab,"",true,token);
var profile=new OptimizationProfile("Lab",TextureLimit:2048,TextureFormat:"BC3",Vertices:4000,SampleRate:32000,ProtectTiming:false);
var device=PlatformProfile.Defaults[0];
var previous=store.HistoryOfActions(project.Id).FirstOrDefault();
var request=Path.Combine(state.Home,"active.txt");

async Task Issue(string id,bool undo,string? only=null)
{
    var q=await executor.RequestEditorAsync(project,id,id,reviewed,state.Home,token,undo,only);
    File.WriteAllLines(request,[Path.GetFileName(q.Request),q.RequestKey]);
    Console.WriteLine($"Unity request {q.State} {q.RequestKey} · backed up {q.BackedUp}");
}

switch(args[0])
{
    case "full":
    case "rebuild":
    {
        var service=new UnityRebuild(db,new(),new(),new(store));
        var run=await service.PrepareAsync(project,state.Home,settings,token,cleanBuildCache:args[0]=="full");
        Console.WriteLine($"Windows rebuild in {Path.GetFileName(run.Output)}");
        var capture=await service.RunAsync(run,run.ApprovalId,settings,token);
        var data=await new BuildAnalysis(store).LoadAsync(capture,token);
        if(data.Scope!=BuildScope.Detailed || data.Scenes.Length!=2 || !data.Packed.Any(x=>x.Path.EndsWith("Tidal chart.png")))
            throw new InvalidDataException("Incomplete detailed build.");
        Console.WriteLine($"{data.Header.Result} · {data.Header.Configuration} · {data.Header.OutputBytes} bytes · {data.Files.Length} files · {data.Packed.Length} assets · {data.Scenes.Length} scenes");
        break;
    }
    case "plan":
    {
        await scanner.ScanAsync(project,token);
        project=db.Get(project.Id)!;
        var src=Directory.GetFiles(Path.Combine(lab,"Library/SyncollapseAtlas"),"inventory-*.json").Order().Last();
        var inventory=await importer.ImportAsync(project,src,EvidenceKind.Inventory,token);
        var before=store.History(project.Id,EvidenceKind.Build,100)
            .FirstOrDefault(x=>x.Header.Origin=="Unity" && x.Header.Configuration=="Release" && x.Header.Options=="0x20000080");
        var batch=await engine.RunAsync(project,settings,new(profile,device,new(),Inventory:inventory,Build:before,Git:reviewed),token);
        Console.WriteLine($"Inventory {inventory.Count} · rejected {batch.Memory.Stale} · Git {batch.Git.State} · findings {batch.Items.Length}");
        var items=batch.Items.Where(a=>a.Execution==Execution.EditorReview && a.Path.StartsWith("Assets/Harbor/Station/",StringComparison.Ordinal)).ToArray();
        foreach(var item in items) Console.WriteLine($"{item.Rule} {item.Path} {item.Suggestion}");
        if(items.Length!=4 || items.Any(x=>x.Path.Contains("music")) || items.Select(x=>x.Path).Distinct().Count()!=3)
            throw new InvalidDataException("Expected chart, bell and grid. Check diagnostic output.");
        var plan=OptimizationPlanner.Make(batch,items.Select(x=>x.Id),token);
        if(!plan.Ready) throw new InvalidOperationException(string.Join(", ",plan.Conflicts));
        Console.WriteLine($"Plan {plan.Id} · GPU estimate {plan.AuthorizedScope.Gpu} · CPU estimate {plan.AuthorizedScope.Cpu}");
        await executor.PrepareAsync(project,plan,reviewed,token);
        await Issue(plan.Id,false);
        break;
    }
    case "read":
    {
        var result=await executor.ReconcileEditorAsync(project,previous!.Id,token);
        Console.WriteLine($"Reconciliation {result.State} · {result.Issue}");
        foreach(var r in result.Results)
            Console.WriteLine($"{r.Path} · {r.Before} → {r.After} · native {r.NativeBefore} → {r.NativeAfter} · GUID {r.GuidIntact} · references {r.SameReferences} · errors {r.ImportErrors}");
        if(result.State is not (ActionState.EditorApplied or ActionState.PartlyRestored or ActionState.Restored))
            throw new InvalidOperationException(result.Issue);
        break;
    }
    case "undoOne":
        await Issue(previous!.Id,true,"Assets/Harbor/Station/Depth bell.wav");
        break;
    case "undo":
        await Issue(previous!.Id,true);
        break;
    default: throw new ArgumentOutOfRangeException(nameof(args));
}
