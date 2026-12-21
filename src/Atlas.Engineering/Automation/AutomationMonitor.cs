using System.Collections.Concurrent;
using Atlas.Core;
using Atlas.Infrastructure;
using static Atlas.Engineering.AutomationEvent;

namespace Atlas.Engineering;

public sealed record AutoTick(Project Project,AutomationSignal[] Signals,string[] Builds,string[] Issues);

public sealed partial class EngineeringStore
{
    // Reading imported evidence and polling the UPM folder may finish concurrently.
    // Recheck and reserve the immutable identity inside one short write transaction.
    internal bool TryClaimBuild(long project,string key,string identity,CancellationToken ct)
    {
        using var db=Open();
        using var tx=db.BeginTransaction();
        using var q=db.Query("SELECT value FROM preferences WHERE project=$p AND key=$k",tx,("$p",project),("$k",key));
        var ids=q.ExecuteScalar() is string json?Exchange.Read<string[]>(json):[];
        if(ids.Contains(identity))return false;
        ct.ThrowIfCancellationRequested();
        db.Execute("INSERT INTO preferences VALUES($p,$k,$v) ON CONFLICT(project,key) DO UPDATE SET value=excluded.value",
            tx,("$p",project),("$k",key),("$v",Exchange.Pack(ids.TakeLast(255).Append(identity).ToArray())));
        tx.Commit();
        return true;
    }

    internal long[] ConfiguredProjects()
    {
        using var db=Open();
        using var q=db.Query("SELECT DISTINCT project FROM rules WHERE project>0",null);
        using var reader=q.ExecuteReader();
        var result=new List<long>();
        while(reader.Read())result.Add(reader.GetInt64(0));
        return [..result];
    }
}

/// <summary>Independent per-project inboxes and schedule cursors. Only the desktop instance
/// holding the installation lock polls them. There is no resident service.</summary>
public sealed class AutomationMonitor(EngineeringStore store,AutomationSchedule clock,BuildImporter builds,BuildAnalysis analysis):IDisposable
{
    sealed class Watch(Project p,RuleBook book,AutomationWatch source)
    {
        public Project Project=>p;
        public RuleBook Book=book;
        public AutomationWatch Source=>source;
        public bool Scheduled=>Book.Entries.Any(e=>e.Rule is {Enabled:true,Schedule:not null});
    }
    readonly ConcurrentDictionary<long,Watch> watches=[];
    readonly SemaphoreSlim setup=new(1,1);
    readonly Lock gate=new();
    bool disposed;
    public bool Active=>!watches.IsEmpty;
    public bool Has(long project,AutomationEvent kind)=>watches.TryGetValue(project,out var watch) && watch.Source.Accepts(kind);

    public Task RefreshAsync(IReadOnlyList<Project> projects,bool startup,CancellationToken ct,long? changed=null)=>Task.Run(async()=>
    {
        await setup.WaitAsync(ct);
        try
        {
            var configured=store.ConfiguredProjects().ToHashSet();
            var catalog=projects.Where(p=>!p.Archived && configured.Contains(p.Id)).ToDictionary(p=>p.Id);
            foreach(var pair in watches)
            {
                if(catalog.TryGetValue(pair.Key,out var p) && p.Root==pair.Value.Project.Root &&
                    p.Info.Version==pair.Value.Project.Info.Version && changed!=p.Id)continue;
                if(watches.TryRemove(pair.Key,out var old))old.Source.Dispose();
            }
            foreach(var p in catalog.Values)
            {
                ct.ThrowIfCancellationRequested();
                if(watches.ContainsKey(p.Id))continue;
                var book=store.Rules(p.Id);
                if(book.Policy.Paused || !book.Entries.Any(x=>x.Rule.Enabled && x.Rule.When!=Registered))continue;
                if(!startup)clock.DeferStartup(p.Id,book);
                var source=new AutomationWatch(p,book);
                lock(gate)
                {
                    if(disposed || !watches.TryAdd(p.Id,new(p,book,source)))source.Dispose();
                }
            }
        }
        finally{setup.Release();}
    },ct);

    public void Push(long project,AutomationEvent kind,AutomationFacts? item=null,long? capture=null)
    {
        if(watches.TryGetValue(project,out var watch))watch.Source.Push(kind,item,capture);
    }
    public void Suppress(long project,IEnumerable<string> keys,TimeSpan grace)
    {
        if(watches.TryGetValue(project,out var watch))watch.Source.Suppress(keys,Units.Now+grace.Ticks);
    }

    public Task<AutoTick[]> PollAsync(CancellationToken ct,long? tick=null,bool force=false)=>Task.Run(async()=>
    {
        await setup.WaitAsync(ct);
        try
        {
            var session=SessionStatus.Read();
            long now=tick??Units.Now;
            List<AutoTick> ready=[];
            foreach(var (id,watch) in watches.OrderBy(x=>x.Key))
            {
                ct.ThrowIfCancellationRequested();
                var data=watch.Source.Poll(watch.Book.Policy,now,ct,force);
                var due=watch.Scheduled?clock.Due(id,watch.Book,now,session.Inactive,session.OnPower,ct):[];
                if(due.Length>0)watch.Book=store.Rules(id);
                if(data is {Signals.Length:0,Builds.Length:0,Issues.Length:0} && due.Length==0)continue;
                var signals=due.Concat(data.Signals.Select(s=>s with {OnPower=session.OnPower})).ToArray();
                ready.Add(new(watch.Project,signals,data.Builds,data.Issues));
            }
            return ready.ToArray();
        }
        finally{setup.Release();}
    },ct);

    // An explicit rebuild, an import and the companion can surface the same build.
    // Claim each immutable build identity only once per project across restarts.
    public Task<AutomationSignal[]> BuildAsync(AutomationTarget target,string? path,Capture? existing,CancellationToken ct,
        IProgress<WorkProgress>? progress=null)=>Task.Run(async()=>
    {
        var p=target.Project;
        if(!watches.TryGetValue(p.Id,out var watch) || !watch.Source.ObservesBuild)return [];
        var item=existing??await builds.ObserveAsync(p,path!,ct,progress);
        var h=item.Header;
        if(item.Project!=p.Id || h.Family!=EvidenceKind.Build || h.Origin!="Unity" || h.Synthetic ||
            h.Project!=p.Name || h.Unity!=p.Info.Version)return [];
        string unique=h.BuildId.Length>=16 && h.BuildId.Any(c=>c!='0')?h.BuildId:item.Digest;
        const string key="automation.build.v1";
        var seen=store.Preference(p.Id,key,Array.Empty<string>());
        if(seen.Contains(unique))return [];
        var view=await analysis.LoadAsync(item,ct);
        var before=store.History(p.Id,EvidenceKind.Build).FirstOrDefault(x=>x.Id!=item.Id && x.Header.Utc<=h.Utc &&
            x.Header is {Synthetic:false,Origin:"Unity",Result:"Succeeded"} && x.Header.Project==h.Project &&
            x.Header.Configuration==h.Configuration && x.Header.Platform==h.Platform);
        var baseline=before==null?null:await analysis.LoadAsync(before,ct);
        var excess=view.Overruns(target.BuildBudget??new(),baseline).ToArray();
        var facts=new AutomationFacts(Platform:h.Platform,Evidence:EvidenceKind.Build,OverBudget:excess.Length>0,Growth:h.OutputBytes-before?.Header.OutputBytes);
        bool? power=SessionStatus.Read().OnPower;
        List<AutomationSignal> signals=[];
        void Add(AutomationEvent kind)
        {
            if(watch.Source.Accepts(kind))signals.Add(new(p.Id,kind,[facts],Units.Now,Capture:item.Id,OnPower:power));
        }
        Add(BuildFinished);
        if(excess.Length>0)Add(BudgetExceeded);
        if(excess.Any(x=>x.Code=="buildGrowth"))Add(Regression);
        ct.ThrowIfCancellationRequested();
        return store.TryClaimBuild(p.Id,key,unique,ct)?signals.ToArray():[];
    },ct);

    public void Dispose()
    {
        lock(gate)
        {
            if(disposed)return;
            disposed=true;
            foreach(var watch in watches.Values)watch.Source.Dispose();
            watches.Clear();
        }
    }
}
