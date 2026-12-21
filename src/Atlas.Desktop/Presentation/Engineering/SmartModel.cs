using Atlas.Core;
using Atlas.Engineering;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed partial class SmartModel(ShellModel shell):EngineeringPage(shell)
{
    public override Area Area=>Area.Smart;
    public override string Title=>L.SmartTool;
    int tab;
    AnalysisBatch? batch;
    OptimizationPlan? plan;
    Dictionary<string,MemoryEstimate> memory=[];
    string context="";
    public AnalysisBatch? Analysis=>batch;
    public OptimizationPlan? Plan=>plan;
    public bool Findings=>tab==0;
    public bool Preview=>tab==1;
    public bool Profiles=>tab==2;
    public bool History=>tab==3;
    public bool Exclusions=>tab==4;
    public bool ShowProfile=>Findings || Profiles;
    public bool HasFindings=>Findings && batch!=null;
    public bool Welcome=>Findings && batch==null;
    public bool HasPlan=>Preview && plan!=null;
    public bool EmptyPlan=>Preview && plan==null;
    public bool CanExport=>HasFindings || HasPlan || HasAction;
    public bool DataVisible=>HasFindings || HasPlan || Exclusions || HasAction;
    public string Message {get;private set;}="";
    public bool HasMessage=>Message.Length>0;
    public string AnalyzeLabel=>batch==null?L.SmartAnalyze:L.SmartRepeat;
    public string DeviceTitle=>Device.Name;
    public string EvidenceSummary=>Strategy.CleanupOnly?L.SmartLocal:
        string.Join("  ·  ",new[]{TestInputs?TestLabel:"",Inventory==null?L.MemSource:L.MemInventory+" #"+Inventory.Id,
            Player==null?"":L.BuildTool+" #"+Player.Id,Layout==null?"":"Bundles #"+Layout.Id,
            Recording==null?"":L.MemObserve+" #"+Recording.Id,Performance==null?"":L.PerformanceTitle+" #"+Performance.Id}.Where(x=>x!=""));
    public string GitSummary=>batch==null?"":GitLabel(batch.Git);
    public bool GitWarning=>batch?.Git.State is "untrusted" or "dirty" or "conflict";
    OptimizationProfile Strategy=>Prefs.Strategy;
    PlatformProfile Device=>Prefs.Device.Target==Strategy.Platform?Prefs.Device:
        PlatformProfile.Defaults.Single(d=>d.Target==Strategy.Platform);
    bool includeTestData;
    bool Accept(Capture? c)=>c!=null && (includeTestData || !c.Header.Synthetic);
    bool MatchesPlayer(Capture? c)=>c!=null && EngineeringWorkspace.IsPlayer(c) &&
        (Device.Matches(c.Header.Platform) || c.Header.Platform=="Unknown");
    bool MatchesLayout(Capture c)=>c.Header.Origin is "Addressables" or "Bundles" &&
        (Device.Matches(c.Header.Platform) || c.Header.Platform=="Unknown");
    Capture? Inventory=>Hub.Inventory(Device) is {} c && Accept(c)?c:null;
    Capture? Player=>Hub.CurrentBuild is {} c && MatchesPlayer(c) && Accept(c)?c:null;
    Capture? Baseline=>Player!=null && Hub.Baseline is {} earlier && EngineeringWorkspace.IsPlayer(earlier) && Accept(earlier)?earlier:null;
    Capture? Layout=>Hub.BuildHistory.FirstOrDefault(c=>MatchesLayout(c) && Accept(c));
    Capture? Recording=>Hub.Session is {} c && Device.Matches(c.Header.Platform) && Accept(c)?c:null;
    FrameBudget frameBudget=new();
    UsageOptions usageOptions=new();
    Capture? frameInput;
    Capture? Performance=>Strategy.Includes(Rule.FramePressure) && frameInput is {} c && Device.Matches(c.Header.Platform) && Accept(c)?c:null;
    async Task ReadSignals(long project,CancellationToken ct)
    {
        var loaded=await Task.Run(()=>
        {
            var prefs=Hub.Store.Preference(project,PerformanceModel.SettingsKey,new FramePreferences());
            var budget=prefs.Budget??new();
            try{budget.Validate();}catch(EngineeringException){budget=new();}
            var usage=Hub.Store.Preference(project,IntelligenceModel.OptionsKey,new UsageOptions());
            var capture=prefs.Id==0?null:Hub.Store.FindCapture(project,EvidenceKind.Performance,prefs.Id);
            capture??=Hub.Store.History(project,EvidenceKind.Performance,1).FirstOrDefault();
            return (capture,budget,usage);
        },ct);
        ct.ThrowIfCancellationRequested();
        if(Here && project==ProjectId)(frameInput,frameBudget,usageOptions)=loaded;
    }
    bool TestInputs=>!Strategy.CleanupOnly && (Hub.Inventory(Device)?.Header.Synthetic==true ||
        MatchesPlayer(Hub.CurrentBuild) && (Hub.CurrentBuild?.Header.Synthetic==true || Hub.Baseline?.Header.Synthetic==true) ||
        Hub.BuildHistory.FirstOrDefault(MatchesLayout)?.Header.Synthetic==true ||
        Strategy.Includes(Rule.FramePressure) && frameInput is {Header.Synthetic:true} f && Device.Matches(f.Header.Platform) ||
        Hub.Session is {Header.Synthetic:true} s && Device.Matches(s.Header.Platform));
    string TestLabel=>includeTestData?T("Synthetic · read only","Sintético · solo lectura"):T("Test data excluded","Pruebas excluidas");
    public Task ToggleTestInputsAsync()
    {
        if(!Here || !Findings || Shell.Busy || !TestInputs && !includeTestData)return Task.CompletedTask;
        includeTestData=!includeTestData;
        ClearBatch();ClearFiltersCore();
        return RefreshRows();
    }
    string GitLabel(GitEvidence git)=>E.GitLabel(git);
    string Context()=>System.Text.Json.JsonSerializer.Serialize(new {Strategy,Device,Prefs.Budget,inv=Inventory?.Id,build=Player?.Id,
        previous=Baseline?.Id,layout=Layout?.Id,session=Recording?.Id,frames=Performance?.Id,frameBudget,usageOptions,
        Shell.Options.GitExecutable,Shell.Options.GitLimitMiB,Shell.Options.LargeFileMiB});
    Task<Atlas.VersionControl.GitSession?> Trust(Project project,CancellationToken ct)=>Task.Run(()=>Shell.Section<VersionControlModel>().ReviewedSession(project),ct);

    protected override void Reset()
    {
        tab=0;Message="";Metrics=[];grouped=true;includeTestData=false;
        frameInput=null;frameBudget=new();usageOptions=new();
        ClearBatch();ClearJournal();ClearFiltersCore();
        ProfileOptions=[];RuleFields=[];WeightFields=[];ThresholdFields=[];LimitFields=[];
        profilePanel=0;showSteps=true;
    }
    void ClearBatch()
    {
        batch=null;plan=null;context="";memory=[];
        picked.Clear();visible=[];stepRows=[];Projection=[];inPlan=[];
        Metrics=[];Table.Reset();
    }
    protected override async Task LoadAsync(bool switched,CancellationToken ct)
    {
        await ReadSignals(ProjectId,ct);
        InitProfiles();InitFilters();
        if(!TestInputs)includeTestData=false;
        var p=Active!;
        if(batch!=null && (batch.Project!=p.Id || batch.Scanned!=p.ScannedUtc || context!=Context() ||
            batch.Revision!=await Task.Run(()=>Hub.Advice.Revision(p),ct) || batch.Git.State!="none" && (await Trust(p,ct)!=null)!=(batch.Git.State!="untrusted")))
        {
            ct.ThrowIfCancellationRequested();
            ClearBatch();
            if(Preview)tab=0;
        }
        if(History)await LoadJournal(ct);
        await Refilter(ct);
    }
    [RelayCommand] public Task AnalyzeAsync()=>Run(L.SmartRun,async ct=>
    {
        tab=0;ClearBatch();ClearFiltersCore();
        var p=await RefreshIndex(ct);
        await ReadSignals(p.Id,ct);
        var profile=Strategy;
        var device=Device;
        var trusted=await Trust(p,ct);
        var input=new AnalysisRequest(profile,device,Prefs.Budget,Inventory,Player,Baseline,Recording,
            Prefs.Excluded,Prefs.Ignored,trusted,Layout,Performance,frameBudget,usageOptions);
        string stamp=Context();
        var output=await Hub.Advice.RunAsync(p,Shell.Options,input,ct,Shell.Progress(),Hub.Estimates);
        var index=await Task.Run(()=>output.Memory.Items.ToDictionary(x=>x.Resource.Key),ct);
        ct.ThrowIfCancellationRequested();
        if(!Here || ProjectId!=output.Project || stamp!=Context())throw new EngineeringException("stale");
        batch=output;context=stamp;memory=index;
        if(!profile.CleanupOnly && device==Prefs.Device)Hub.Estimates=batch.Memory;
        await Refilter(ct);
    });
    [RelayCommand] public Task ModeAsync(string? name)=>Safe(async()=>
    {
        if(!Here || Shell.Busy)return;
        if(name=="plan" && plan==null && batch!=null && picked.Count>0){await PreviewAsync();return;}
        tab=name switch{"plan"=>1,"profiles"=>2,"history"=>3,"exclusions"=>4,_=>0};
        FindValue="";Message="";Table.Reset();
        if(Profiles && !profileDirty)InitProfiles();
        if(History)
        {
            await Run(L.SmartHistory,async ct=>{await LoadJournal(ct);await Refilter(ct);});
            return;
        }
        await RefreshRows();
    });

    protected override async Task Refilter(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Message="";Metrics=[];
        if(Findings && batch is {} analysis)await FindingsRows(analysis,ct);
        else if(Preview && plan is {} data)await PlanRows(data,ct);
        else if(Profiles)InspectProfile();
        else if(History)await HistoryRows(ct);
        else if(Exclusions)await HiddenRows(ct);
        else if(EmptyPlan)Inspect(L.SmartEmptyPlan,"","Smart",Title,[],[L.SmartStart],[Link(L.SmartAdvice,"List",()=>ModeAsync("findings"))]);
        else InspectInputs();
        ct.ThrowIfCancellationRequested();
        Changed();
    }

    protected override void Select(EvidenceRow? row)
    {
        switch(row?.Data)
        {
            case Advice a:InspectAdvice(a);break;
            case AdviceGroup group:InspectGroup(group);break;
            case StepSummary step:InspectStep(step);break;
            case Hidden hidden:InspectHidden(hidden);break;
            case HistoryItem item:InspectResult(item);break;
            case ActionEvent item:InspectEvent(item);break;
            default:
                if(History)InspectAction();
                else if(Exclusions)Inspect(L.SmartHidden,"","Smart",Title,[],[L.SmartExcludeHint]);
                else if(HasPlan)InspectPlan();
                else InspectInputs();
                break;
        }
    }

    protected override Func<ReportOptions,EngineeringBook>? Book()
    {
        if(Findings && batch is {} all)return options=>EngineeringBook.Recommendations(options,all);
        if(Preview && plan is {} ready)return options=>EngineeringBook.Plan(options,ready);
        if(History && job is {} action)
        {
            var delta=verifiedBuild;
            return options=>EngineeringBook.Results(options,action,delta);
        }
        return null;
    }

    PageButton Go(string label,Area area)=>Link(label,area.ToString(),()=>Shell.NavigateAsync(area));
    [RelayCommand] Task GitAsync()=>Safe(()=>Shell.NavigateAsync(Area.VersionControl));
    [RelayCommand] Task BackupsAsync()=>Safe(()=>Shell.NavigateAsync(Area.Backups));
    public override IEnumerable<ActionItem> Actions()
    {
        foreach(var a in base.Actions())yield return a;
        if(Active==null)yield break;
        yield return new(L.SmartAnalyze,AnalyzeAsync);
        yield return new(L.SmartProfileRead,ReadProfileAsync);
        yield return new(L.SmartProfileWrite,WriteProfileAsync);
        yield return new(L.SmartHistory,()=>ModeAsync("history"));
        if(picked.Count>0)yield return new(L.SmartPreview,PreviewAsync);
    }
}
