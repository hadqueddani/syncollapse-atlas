using Atlas.Core;
using Atlas.Engineering;
using Atlas.Infrastructure;
using Atlas.Optimizer;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using static Atlas.Engineering.AutomationEvent;

namespace Atlas.Desktop;

public sealed partial class ShellModel
{
    AutomationMonitor observer=null!;
    AutomationEngine automation=null!;
    readonly CancellationTokenSource automationLife=new();
    readonly HashSet<long> knownProjects=[];
    DispatcherTimer? timer;
    bool polling,observing,registration;
    readonly Queue<AutoTick> due=[];
    internal event Action<long>? AutomationUpdated;

    void BindAutomations(IServiceProvider services)
    {
        observer=services.GetRequiredService<AutomationMonitor>();
        automation=services.GetRequiredService<AutomationEngine>();
    }

    internal async Task ConfigureRulesAsync(long? project=null,bool startup=false)
    {
        if(disposed)return;
        var ct=automationLife.Token;
        if(startup)
        {
            int interrupted=await Task.Run(Engineering.Store.RecoverAutomations,ct);
            if(interrupted>0)Notify(L.AutomationTitle+"  ·  "+interrupted+"  ·  "+L.E.Message("interrupted"),true);
            knownProjects.UnionWith(Catalog.Select(x=>x.Id));
            knownProjects.UnionWith(await Task.Run(()=>Db.Projects(archived:true).Select(p=>p.Id).ToArray(),ct));
        }
        await observer.RefreshAsync(Catalog,startup,ct,project);
        registration=await Task.Run(()=>Engineering.Store.Rules(0).Entries.Any(x=>x.Rule.Enabled),ct);
        ct.ThrowIfCancellationRequested();
        observing=true;
        if(observer.Active)
        {
            if(timer==null)
            {
                timer=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromSeconds(2)};
                timer.Tick+=Tick;
            }
            timer.Start();
        }
        else timer?.Stop();
    }

    void StopRules()
    {
        if(timer!=null){timer.Stop();timer.Tick-=Tick;}
        automationLife.Cancel();
        automationLife.Dispose();
        observer.Dispose();
    }

    async Task SelectionEvents(Project? previous,IReadOnlyList<Project> prior)
    {
        if(!observing || disposed)return;
        var ct=automationLife.Token;
        var selected=Active;
        var fresh=Catalog.Where(p=>knownProjects.Add(p.Id)).ToArray();
        if(observer.Active && (prior.Count!=Catalog.Count || fresh.Length>0 ||
            !prior.Select(p=>(p.Id,p.Root,p.Info.Version)).ToHashSet().SetEquals(Catalog.Select(p=>(p.Id,p.Root,p.Info.Version)))))
            await observer.RefreshAsync(Catalog,false,ct);
        if(registration)
            foreach(var p in fresh)due.Enqueue(new(p,[AutomationSignal.For(p.Id,Registered)],[],[]));
        if(previous?.Id!=selected?.Id && selected!=null)observer.Push(selected.Id,Opened);
        if(due.Count>0 && timer==null)
        {
            timer=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromSeconds(2)};
            timer.Tick+=Tick;
        }
        if(due.Count>0)timer?.Start();
    }

    void Tick(object? sender,EventArgs args)=>_=TryAsync(PumpAsync);
    internal async Task PumpAsync()
    {
        if(Busy || disposed || polling)return;
        polling=true;
        try
        {
            var token=automationLife.Token;
            if(due.Count==0)
                foreach(var item in await observer.PollAsync(token))due.Enqueue(item);
            if(disposed || Busy || !due.TryDequeue(out var tick))return;
            var p=Catalog.FirstOrDefault(x=>x.Id==tick.Project.Id && RelativePath.Comparer.Equals(x.Root,tick.Project.Root));
            if(p==null)return;
            await RunAsync(L.AutomationTitle+"  ·  "+p.Name,async ct=>
            {
                var target=await AutomationContextAsync(p,ct);
                List<AutomationRun> records=[];
                List<string> issues=[..tick.Issues];
                async Task Dispatch(AutomationSignal signal)
                {
                    ct.ThrowIfCancellationRequested();
                    try{records.AddRange(await automation.DispatchAsync(target,signal,ct,Progress()));}
                    catch(Exception ex) when(ex is not OperationCanceledException)
                    {state.Log("automation-event",ex);issues.Add(L.Error(ex));}
                }
                foreach(var signal in tick.Signals)await Dispatch(signal);
                foreach(var path in tick.Builds)
                {
                    try
                    {
                        var signals=await observer.BuildAsync(target,path,null,ct,Progress());
                        foreach(var signal in signals)await Dispatch(signal);
                    }
                    catch(Exception ex) when(ex is not OperationCanceledException)
                    {state.Log("automation-build",ex);issues.Add(L.Error(ex));}
                }
                await AppliedAsync(p.Id,[..records],ct);
                if(issues.Count>0)
                {
                    string Message(string s)=>s.Length>0 && s.All(char.IsAsciiLetter)?L.E.Message(s):s;
                    Notify(L.AutomationTitle+"  ·  "+string.Join("  ·  ",issues.Distinct().Take(2).Select(Message)),true);
                }
            });
        }
        finally
        {
            polling=false;
            if(due.Count==0 && !observer.Active)timer?.Stop();
        }
    }

    internal Task<AutomationTarget> AutomationContextAsync(Project project,CancellationToken ct)
    {
        var memory=Engineering.Estimates;
        var smart=Section<SmartModel>().Analysis;
        var options=Options;
        var store=Engineering.Store;
        var vc=Section<VersionControlModel>();
        return Task.Run(()=>
        {
            var p=Db.Get(project.Id);
            if(p==null || p.Archived || !RelativePath.Comparer.Equals(p.Root,project.Root))
                throw new EngineeringException("projectMismatch");
            var e=store.Preference(p.Id,"engineering.v1",new EngineeringPreferences());
            var frames=store.Preference(p.Id,PerformanceModel.SettingsKey,new FramePreferences());
            var diff=store.Preference(p.Id,DiffModel.OptionsKey,new DiffPreferences());
            var usage=store.Preference(p.Id,IntelligenceModel.OptionsKey,new UsageOptions());
            long? Chosen(long key,EvidenceKind kind)=>key>0?key:key<0?null:store.History(p.Id,kind,1).FirstOrDefault()?.Id;
            var selection=new VersionEvidence(Chosen(e.BuildId,EvidenceKind.Build),Chosen(e.SessionId,EvidenceKind.Session),
                Chosen(frames.Id,EvidenceKind.Performance),Chosen(e.InventoryId,EvidenceKind.Inventory));
            return new AutomationTarget(p,options,vc.ReviewedSession(p),e.Device,e.Strategy,frames.Budget,e.Budget,
                new SnapshotPolicy(diff.Count,diff.MiB),usage,smart,memory,selection);
        },ct);
    }

    internal async Task<AutomationRun[]> ExecuteRuleAsync(Project p,AutomationSignal signal,CancellationToken ct,
        bool simulate=false,AutomationRule? draft=null)
    {
        var target=await AutomationContextAsync(p,ct);
        var result=await automation.DispatchAsync(target,signal with {OnPower=SessionStatus.Read().OnPower},ct,Progress(),simulate,draft);
        if(!simulate)await AppliedAsync(p.Id,result,ct);
        return result;
    }

    async Task AppliedAsync(long id,AutomationRun[] runs,CancellationToken ct)
    {
        if(disposed || runs.Length==0)return;
        var steps=runs.SelectMany(x=>x.Actions).Where(x=>x.State==RuleState.Completed).ToArray();
        if(steps.Any(x=>x.Step.Action is AutoAction.Queue or AutoAction.ConvertCopy))await Media.AutomationResultsAsync(ct);
        if(steps.Any(x=>x.Step.Action is AutoAction.Scan or AutoAction.Tag or AutoAction.Diagnose or AutoAction.Report or
            AutoAction.Dependencies or AutoAction.Recommend))LoadCatalog(Active?.Id);
        var bad=runs.FirstOrDefault(x=>x.State is RuleState.Failed or RuleState.Conflict or RuleState.Timeout or RuleState.Interrupted);
        if(bad!=null)Notify(bad.Name+"  ·  "+L.E.Message(bad.Reason),true);
        else
        {
            var alerts=steps.Where(x=>x.Step.Action==AutoAction.Notify).Select(x=>x.Result).Distinct().ToArray();
            if(alerts.Length>0)Notify(string.Join("   ·   ",alerts.Take(3))+(alerts.Length>3?"   +"+(alerts.Length-3):""));
        }
        AutomationUpdated?.Invoke(id);
    }

    internal void Signal(long project,AutomationEvent kind,AutomationFacts? item=null,long? capture=null)=>
        observer.Push(project,kind,item,capture);
    internal bool Listens(long project,AutomationEvent kind)=>observer.Has(project,kind);

    internal async Task ObserveBuildAsync(Project project,Capture capture,CancellationToken ct)
    {
        if(!observer.Has(project.Id,BuildFinished) && !observer.Has(project.Id,BudgetExceeded) && !observer.Has(project.Id,Regression))return;
        var target=await AutomationContextAsync(project,ct);
        var signals=await observer.BuildAsync(target,null,capture,ct,Progress());
        if(signals.Length>0)due.Enqueue(new(project,signals,[],[]));
    }

    internal async Task BeforeChangesAsync(Project project,IEnumerable<string> paths,CancellationToken ct)
    {
        if(!observer.Active)return;
        var keys=paths.Distinct(RelativePath.Comparer).ToArray();
        if(observer.Has(project.Id,BeforeOptimization))
        {
            var items=keys.Where(AssetRules.IsAsset).Take(128).Select(x=>new AutomationFacts(x)).ToArray();
            var results=await ExecuteRuleAsync(project,AutomationSignal.For(project.Id,BeforeOptimization,items),ct);
            // An enabled protection must never silently become optional on a failed or blocked snapshot.
            if(results.SelectMany(r=>r.Actions).Any(a=>a.Step.Action==AutoAction.Snapshot &&
                a.State!=RuleState.Completed && a.Reason!="ruleConflict"))throw new EngineeringException("preflightFailed");
        }
        observer.Suppress(project.Id,keys,TimeSpan.FromSeconds(20));
    }
    internal void Conversions(IReadOnlyList<MediaJob> jobs)
    {
        if(!observer.Active)return;
        foreach(var p in Catalog)
        {
            foreach(var job in jobs.Where(x=>x.Verified && x.Result!=null))
            {
                if(RelativePath.Under(job.Result!.Path,p.Root))
                    observer.Suppress(p.Id,[Path.GetRelativePath(p.Root,job.Result.Path).Replace('\\','/')],TimeSpan.FromSeconds(20));
                if(RelativePath.Under(job.Source.Path,p.Root))
                {
                    string key=Path.GetRelativePath(p.Root,job.Source.Path).Replace('\\','/');
                    if(AssetRules.IsAsset(key))observer.Push(p.Id,Converted,new(key));
                }
            }
        }
    }
}
