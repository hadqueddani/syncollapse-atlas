using Atlas.Analytics;
using Atlas.Core;
using Atlas.Engineering;
using Atlas.Infrastructure;
using Atlas.Optimizer;

namespace Atlas.Desktop;

public sealed record IgnoredAdvice(Rule Rule,string Path);
public sealed record EngineeringPreferences
{
    public long BuildId {get;init;}
    public long Baseline {get;init;}
    public long InventoryId {get;init;}
    public long SessionId {get;init;}
    public long CompareSessionId {get;init;}
    public BuildBudget Budget {get;init;}=new();
    public PlatformProfile Device {get;init;}=PlatformProfile.Defaults[0];
    public PlatformProfile[] Devices {get;init;}=[];
    public OptimizationProfile Strategy {get;init;}=OptimizationProfile.Defaults[0];
    public OptimizationProfile[] Strategies {get;init;}=[];
    public string[] Excluded {get;init;}=[];
    public string[] Ignored {get;init;}=[];
    public Dictionary<string,IgnoredAdvice> IgnoredLabels {get;init;}=[];
}

public sealed record Choice<T>(T Value,string Label)
{
    public override string ToString()=>Label;
}
public sealed record CaptureChoice(Capture? Value,string Label)
{
    public long Id=>Value?.Id??0;
    public override string ToString()=>Label;
    public static CaptureChoice Of(Capture item,Words l)
    {
        var h=item.Header;
        string name=string.IsNullOrWhiteSpace(h.Label)?l.E.Source(h.Origin):h.Label;
        string tag=(h.Synthetic?l.T("[Synthetic] ","[Sintético] "):"")+
            (h.Family is EvidenceKind.Session or EvidenceKind.Performance?l.E.Source(h.Origin)+"  ·  ":"");
        string data=h.Family==EvidenceKind.Build && h.OutputBytes.HasValue?"  ·  "+l.E.Size(h.OutputBytes):"";
        return new(item,$"#{item.Id}   {tag}{name}  ·  {h.Platform}{data}  ·  {l.Date(h.Utc)}");
    }
}

public sealed class EngineeringWorkspace(EngineeringStore store,BuildImporter builds,BuildAnalysis buildViews,
    MemoryImporter captures,MemoryAnalysis memory,OptimizationAnalysis advice,OptimizationExecutor executor,EngineeringReports reports,
    MediaExchange exchange,Scanner scanner,UnityRebuild rebuild)
{
    public EngineeringStore Store=>store;
    public BuildImporter Builds=>builds;
    public BuildAnalysis BuildViews=>buildViews;
    public MemoryImporter Captures=>captures;
    public MemoryAnalysis Memory=>memory;
    public OptimizationAnalysis Advice=>advice;
    public OptimizationExecutor Executor=>executor;
    public EngineeringReports Reports=>reports;
    public MediaExchange Exchange=>exchange;
    public Scanner Scanner=>scanner;
    public UnityRebuild Rebuild=>rebuild;
    public long ProjectId {get;private set;}
    public EngineeringPreferences Settings {get;private set;}=new();
    public Capture[] BuildHistory {get;private set;}=[];
    public Capture[] Sessions {get;private set;}=[];
    public Capture[] Inventories {get;private set;}=[];
    public bool HasDemo {get;private set;}
    public MemoryResult? Estimates {get;set;}
    internal BuildView? OpenBuild {get;set;}
    long revision;
    readonly SemaphoreSlim writes=new(1,1);

    public Capture? CurrentBuild=>Find(BuildHistory,Settings.BuildId)??BuildHistory.FirstOrDefault(IsPlayer)??BuildHistory.FirstOrDefault();
    public Capture? Baseline=>Find(BuildHistory,Settings.Baseline) is {} b && b.Id!=CurrentBuild?.Id?b:
        Previous(CurrentBuild);
    public Capture? Previous(Capture? item)=>item==null?null:BuildHistory.FirstOrDefault(c=>
        c.Id!=item.Id && c.Header.Utc<=item.Header.Utc && IsPlayer(c)==IsPlayer(item) && c.Header.Platform==item.Header.Platform);
    public Capture? Session=>Find(Sessions,Settings.SessionId)??Sessions.FirstOrDefault();
    public Capture? Inventory(PlatformProfile device)=>Settings.InventoryId<0?null:
        Inventories.FirstOrDefault(c=>c.Id==Settings.InventoryId && device.Matches(c.Header.Platform))??
        Inventories.FirstOrDefault(c=>device.Matches(c.Header.Platform));
    public static Capture? Find(Capture[] items,long id)=>items.FirstOrDefault(c=>c.Id==id);
    public static bool IsPlayer(Capture c)=>c.Header.Origin is "Unity" or "Folder";

    public async Task LoadAsync(Project project,CancellationToken ct)
    {
        long generation=++revision;
        var other=ProjectId!=project.Id;
        var data=await Task.Run(()=>
        {
            Capture[] Records(EvidenceKind k)
            {
                List<Capture> all=[];
                while(true)
                {
                    ct.ThrowIfCancellationRequested();
                    var chunk=store.History(project.Id,k,512,all.Count);
                    all.AddRange(chunk);
                    if(chunk.Count!=512)return all.ToArray();
                }
            }
            var prefs=other?store.Preference(project.Id,"engineering.v1",new EngineeringPreferences()):null;
            return (prefs,build:Records(EvidenceKind.Build),sessions:Records(EvidenceKind.Session),inventory:Records(EvidenceKind.Inventory),
                demo:IsExample(project));
        },ct);
        ct.ThrowIfCancellationRequested();
        if(generation!=revision)throw new OperationCanceledException(ct);
        if(other)
        {
            Settings=data.prefs!;
            ProjectId=project.Id;
            Estimates=null;
            OpenBuild=null;
        }
        if(Estimates?.Scanned!=project.ScannedUtc)Estimates=null;
        BuildHistory=data.build;Sessions=data.sessions;Inventories=data.inventory;HasDemo=data.demo;
    }

    public async Task SaveAsync(EngineeringPreferences value)
    {
        if(ProjectId<=0)throw new EngineeringException("projectMismatch");
        var project=ProjectId;
        Settings=value;
        await writes.WaitAsync();
        try { await Task.Run(()=>store.SavePreference(project,"engineering.v1",value)); }
        finally {writes.Release();}
    }

    public async Task<BuildView?> OpenAsync(Capture? item,CancellationToken ct)
    {
        if(item==null)return null;
        if(OpenBuild?.Capture.Id==item.Id && OpenBuild.Capture.Project==item.Project)return OpenBuild;
        var value=await buildViews.LoadAsync(item,ct);
        ct.ThrowIfCancellationRequested();
        if(item.Project==ProjectId)OpenBuild=value;
        return value;
    }

    public static string Library(Project project)=>SafeFileSystem.Child(project.Root,"Library/SyncollapseAtlas");
    static readonly string[] DemoFiles=["Harbor.build","Station.build","Station-optimized.build","Harbor.bundles",
        "Windows.inventory","Editor.session","Harbor.session","Station.session","Transition.session"];
    static string DemoFile(string root,string key)=>SafeFileSystem.Child(root,"Atlas Reports/"+key+".json");
    static bool IsExample(Project p)
    {
        try
        {
            if(!File.Exists(SafeFileSystem.Child(p.Root,"Assets/Harbor/Scenes/Tidal Station.unity")))return false;
            string meta=SafeFileSystem.Child(p.Root,"Assets/Harbor/Station/Tidal chart.png.meta");
            return File.Exists(meta) && Streams.Text(meta,128*1024,true).Contains("guid: 0f4471ac3ee02e94a959948f930cee95",StringComparison.Ordinal)
                && DemoFiles.All(k=>File.Exists(DemoFile(p.Root,k)));
        }
        catch(Exception e) when(SafeFileSystem.Recoverable(e)){return false;}
    }

    public async Task ImportDemoAsync(Project p,CancellationToken ct,IProgress<WorkProgress>? progress)
    {
        if(!IsExample(p) || ProjectId!=p.Id)throw new EngineeringException("projectMismatch");
        var install=SafeFileSystem.Child(AppContext.BaseDirectory,"Extras/Signal Harbor");
        Dictionary<string,Capture> loaded=[];
        string[] frames=["Editor.performance","DevelopmentPlayer.performance",
            "MarkerRun.Editor.performance","MarkerRun.DevelopmentPlayer.performance"];
        foreach(var name in DemoFiles.Concat(frames.Where(x=>File.Exists(DemoFile(p.Root,x)))))
        {
            ct.ThrowIfCancellationRequested();
            var copy=DemoFile(p.Root,name);
            var original=DemoFile(install,name);
            if(new FileInfo(copy).Length!=new FileInfo(original).Length ||
                await Streams.HashAsync(copy,ct)!=await Streams.HashAsync(original,ct))throw new EngineeringException("changed");
            // Read only the packaged capture. A writable sample can never redirect import elsewhere.
            if(name.EndsWith(".performance",StringComparison.Ordinal))
            {
                await new PerformanceSessions(Store).ImportAsync(p,original,ct,progress);
                continue;
            }
            loaded[name]=name.EndsWith(".inventory") || name.EndsWith(".session")?
                await captures.ImportAsync(p,original,name.EndsWith(".session")?EvidenceKind.Session:EvidenceKind.Inventory,ct,progress):
                await builds.ImportAsync(p,original,ct,progress);
        }
        await SaveAsync(Settings with { BuildId=loaded["Station.build"].Id,Baseline=loaded["Harbor.build"].Id,
            InventoryId=loaded["Windows.inventory"].Id,SessionId=loaded["Station.session"].Id,
            CompareSessionId=loaded["Harbor.session"].Id,Device=PlatformProfile.Defaults[0] });
        await LoadAsync(p,ct);
    }
}
