using Atlas.Analytics;
using Atlas.Core;
using Atlas.Engineering;
using Atlas.Infrastructure;
using Atlas.Optimizer;
using Atlas.Storage;
using Atlas.Unity;

if(!File.Exists("Atlas.slnx") || args.Length==0) throw new InvalidOperationException("Run in the Atlas repository.");
if(args[0]=="advanced"){await AdvancedVerification.Run(args[1..]);return;}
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
    case "reports":
    {
        if(previous?.State!=ActionState.Restored)throw new InvalidOperationException("Complete the apply and undo checks first.");
        var record=store.Action(project.Id,previous.Id);
        if(record.AppliedResults is not {Length:3} || record.AppliedResults.Any(r=>
            r.GuidIntact!=true || r.SameReferences!=true || r.ImportErrors!=0))throw new InvalidDataException("Unverified result.");
        await scanner.ScanAsync(project,token);
        project=db.Get(project.Id)!;
        string demo=Path.GetFullPath("samples/Signal Harbor/Atlas Reports");
        var api=new BuildImporter(store);
        var views=new BuildAnalysis(store);
        async Task<BuildView> ReadView(string file)=>await views.LoadAsync(await api.ImportAsync(project,Path.GetFullPath(file),token),token);
        async Task<Capture> ReadCapture(string name,EvidenceKind kind)=>
            await importer.ImportAsync(project,Path.Combine(demo,name+".json"),kind,token);
        var a=await ReadView("validation/engineering/reports/release.build.json");
        var b=await ReadView("validation/engineering/reports/optimized.build.json");
        var restored=await ReadView("validation/engineering/reports/restored.build.json");
        var diff=BuildComparison.Compare(a,b,BuildMetric.Packed,token);
        var reverted=BuildComparison.Compare(a,restored,BuildMetric.Packed,token);
        var bundles=await ReadView(Path.Combine(demo,"Harbor.bundles.json"));
        var play=await importer.LoadAsync(await ReadCapture("Transition.session",EvidenceKind.Session),token);
        var player=await importer.LoadAsync(await ReadCapture("Station.session",EvidenceKind.Session),token);
        var inventory=await ReadCapture("Windows.inventory",EvidenceKind.Inventory);
        var analysis=await engine.RunAsync(project,settings,new(profile,device,new(),Inventory:inventory,Build:a.Capture,
            Session:play.Capture,Layout:bundles.Capture,Git:reviewed),token);
        if(analysis.Memory.Stale!=0 || analysis.Git.State!="clean")throw new InvalidDataException("Restore check failed.");
        var scenarios=analysis.Memory.Items.Where(m=>m.Resource.Path.EndsWith("Tidal chart.png"))
            .Select(m=>MemoryEstimator.Simulate(m,device,new(2048,"BC3"))).ToArray();
        var writer=new EngineeringReports(store,new MediaExchange(state));
        string reports=Directory.CreateDirectory("artifacts/EngineeringTests/reports-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")).FullName;
        int count=0;
        foreach(bool es in new[]{true,false})
        {
            var options=new ReportOptions(es,Private:true);
            string directory=Directory.CreateDirectory(Path.Combine(reports,es?"es":"en")).FullName;
            (string Label,Func<EngineeringBook> Book)[] examples=[
                ("release",()=>EngineeringBook.Build(options,a,history:[a.Capture,b.Capture,restored.Capture])),
                ("bundles",()=>EngineeringBook.Build(options,bundles)),
                ("comparison",()=>EngineeringBook.Compare(options,[diff,reverted])),
                ("estimates",()=>EngineeringBook.Estimates(options,analysis.Memory,scenarios)),
                ("play-mode",()=>EngineeringBook.Session(options,play)),
                ("development-player",()=>EngineeringBook.Session(options,player)),
                ("recommendations",()=>EngineeringBook.Recommendations(options,analysis)),
                ("plan",()=>EngineeringBook.Plan(options,record.Plan)),
                ("results",()=>EngineeringBook.Results(options,record,diff))
            ];
            foreach(var example in examples)
            foreach(var format in Enum.GetValues<EngineeringFormat>())
            {
                string path=await writer.WriteAsync(directory,format,example.Book,token);
                string text=File.ReadAllText(path);
                foreach(string value in new[]{state.Home,project.Root,"Engineering120","Station.exe","Assets/","Tidal chart","Signal Harbor",
                    Environment.UserName+"\\", "file://","https://","<script","Atlas-build-"})
                    if(text.Contains(value,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException($"Unexpected private field in {example.Label} ({format}).");
                File.Move(path,Path.Combine(directory,example.Label+Path.GetExtension(path)));
                count++;
            }
        }
        Console.WriteLine($"{count} reports · {Path.GetFileName(reports)} · {analysis.Items.Length} recommendations · {scenarios.Length} simulation");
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
