using Atlas.Core;
using Atlas.Engineering;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed partial class BuildModel(ShellModel shell) : EngineeringPage(shell)
{
    public override Area Area=>Area.Builds;
    public override string Title=>L.BuildTool;

    BuildView? view,previous;
    public BuildView? Data=>view;
    BuildMetric metric=BuildMetric.Packed;
    int tab,display,compareMode;
    string folder="";
    BuildCategory? category,deltaCategory;
    BundleGroup? group;
    public bool ByCategory=>Overview && metric!=BuildMetric.Bundles;
    public bool ByGroup=>Overview && metric==BuildMetric.Bundles;
    public Choice<BundleGroup?>[] Groups {get;private set;}=[];
    public Choice<BundleGroup?>? Group
    {
        get=>Groups.FirstOrDefault(x=>x.Value==group);
        set
        {
            if(!Ready || value==null || value.Value==group)return;
            group=value.Value;folder="";Schedule();
        }
    }
    string? scene;
    long baseline;
    readonly HashSet<long> marked=[];
    BuildDelta[] comparisons=[];
    int changeIndex;
    BuildLimit[] warnings=[];
    public bool Overview=>tab==0;
    public bool Scenes=>tab==1;
    public bool Compare=>tab==2;
    public bool History=>tab==3;
    public bool Budgets=>tab==4;
    public bool HasView=>view!=null;
    public bool HasContent=>HasView || Budgets;
    public bool Missing=>!HasContent;
    public bool CompareReady=>Compare && Base!=null;
    public bool NeedBaseline=>Compare && Base==null;
    public bool ShowScenes=>Scenes && SceneOptions.Length>0;
    public bool NeedScenes=>Scenes && !ShowScenes;
    public bool TableVisible=>Overview || ShowScenes || CompareReady || History;
    public bool HasMap=>Overview && display==0 && Map.Length>0;
    public bool HasTree=>Overview && display==2;
    public bool CanAscend=>folder.Length>0;
    public string Breadcrumb=>folder.Length==0?L.EngAllFolders:folder;
    public string ContextTitle=>view==null?"":string.Join("  ·  ",new[]{E.Name(view.Scope),view.MissingPacked?T("Packed assets unavailable","Sin datos de empaquetado"):E.Source(view.Header.Origin),
        view.Header.Synthetic?T("Synthetic","Sintético"):"",E.Source(view.Header.Configuration)}.Where(x=>x is not ("" or "—")).Distinct());
    public string WarnText=>warnings.Length+" "+(warnings.Length==1?T("warning","advertencia"):L.EngWarnings.ToLower(E.Culture));
    public bool HasWarning=>warnings.Length>0;
    public bool HasMultiple=>Compare && comparisons.Length>0 && (comparisons.Length>1 || comparisons[0].To.Id!=view?.Capture.Id);
    public bool CanCompareMarked=>marked.Count>0;
    public string HistoryHeading=>L.EngCompareSelected+"  ("+marked.Count+")";
    public string NoticeText {get;private set;}="";
    public bool HasNotice=>NoticeText.Length>0;
    public string[] Displays {get;private set;}=[];
    public string[] Differences {get;private set;}=[];
    public string[] SelectedComparisons {get;private set;}=[];
    public CaptureChoice[] Captures {get;private set;}=[];
    public CaptureChoice[] Baselines {get;private set;}=[];
    public Choice<BuildMetric>[] MetricsList {get;private set;}=[];
    public Choice<BuildCategory?>[] Categories {get;private set;}=[];
    public Choice<string>[] SceneOptions {get;private set;}=[];
    public FormField[] GeneralLimits {get;private set;}=[];
    public FormField[] CategoryLimits {get;private set;}=[];
    public ChartRow[] Map {get;private set;}=[];
    public MeterRow[] Distribution {get;private set;}=[];
    public PlotPoint[] Plot {get;private set;}=[];
    public int PlotIndex {get;private set;}=-1;
    public string Top=>E.Size(Plot.Length>0?Plot.Max(x=>x.Bytes):null);
    public string Bottom=>E.Size(Plot.Length>0?Plot.Min(x=>x.Bytes):null);
    public bool HasPlot=>History && Plot.Length>0;
    public MeterRow[] SceneBars {get;private set;}=[];
    public bool HasSceneBars=>ShowScenes && SceneBars.Length>0;
    protected override Capture? Raw=>view?.Capture;
    public CaptureChoice? Current
    {
        get=>Captures.FirstOrDefault(c=>c.Id==view?.Capture.Id);
        set
        {
            if(Ready && Shell.Idle && Here && value?.Value is {} data && data.Id!=view?.Capture.Id && data.Project==ProjectId)
                _=SelectBuildAsync(data);
        }
    }
    public CaptureChoice? Base
    {
        get=>Baselines.FirstOrDefault(c=>c.Id==baseline);
        set
        {
            if(Ready && Shell.Idle && Here && value!=null && value.Id!=baseline && value.Id!=Current?.Id)
                _=SelectBaseAsync(value.Id);
        }
    }
    public Choice<BuildMetric>? Measure
    {
        get=>MetricsList.FirstOrDefault(m=>m.Value==metric);
        set
        {
            if(!Ready || value==null || value.Value==metric)return;
            metric=value.Value;
            deltaCategory=category=null;group=null;folder="";FindValue="";comparisons=[];
            UpdateCategories();
            Schedule();
        }
    }
    public Choice<BuildCategory?>? Category
    {
        get=>Categories.FirstOrDefault(x=>x.Value==category);
        set
        {
            if(!Ready || value==null || value.Value==category)return;
            category=value.Value;folder="";Schedule();
        }
    }
    public Choice<string>? Scene
    {
        get=>SceneOptions.FirstOrDefault(c=>c.Value==scene);
        set {if(value!=null && Ready && value.Value!=scene){scene=value.Value;FindValue="";Schedule();}}
    }
    public int Display
    {
        get=>display;
        set {if(value>=0 && value<=2 && value!=display && Ready){display=value;folder="";Schedule();}}
    }
    public int Comparison
    {
        get=>changeIndex;
        set {if(value>=0 && value<comparisons.Length && changeIndex!=value && Ready){changeIndex=value;Schedule();}}
    }
    public int DeltaMode
    {
        get=>compareMode;
        set {if(value>=0 && value<=2 && value!=compareMode && Ready){compareMode=value;deltaCategory=null;FindValue="";Schedule();}}
    }
    protected override void Reset()
    {
        view=previous=null;baseline=0;tab=display=compareMode=0;Captures=[];Baselines=[];MetricsList=[];
        marked.Clear();ClearView();
    }
    void ClearView()
    {
        scene=null;deltaCategory=category=null;group=null;folder="";changeIndex=0;comparisons=[];warnings=[];
        Metrics=[];Map=[];Plot=[];SceneOptions=[];Distribution=[];SceneBars=[];
        visible=[];DeltaBars=[];SelectedComparisons=[];PlotIndex=-1;
        NoticeText="";FindValue="";
        Table.Reset();
    }

    protected override async Task LoadAsync(bool switched,CancellationToken ct)
    {
        Captures=Choices(Hub.BuildHistory);
        var chosen=Hub.CurrentBuild;
        if(view?.Capture.Id!=chosen?.Id){ClearView();marked.Clear();baseline=Prefs.Baseline;metric=BuildMetric.Packed;}
        Displays=[L.EngMap,L.EngRanking,L.EngHierarchy];
        Differences=[L.EngChanges,L.EngCategory,L.EngLinks];
        BuildBudgetFields();
        if(chosen==null)
        {
            view=null;
            Captures=[];
            Empty();
            return;
        }
        view=await Hub.OpenAsync(chosen,ct);
        ct.ThrowIfCancellationRequested();
        await PrepareView(ct);
    }

    async Task PrepareView(CancellationToken ct)
    {
        var current=view!;
        Baselines=Captures.Where(c=>c.Id!=current.Capture.Id).ToArray();
        if(baseline==0 || !Baselines.Any(c=>c.Id==baseline))baseline=Hub.Baseline?.Id??Baselines.LastOrDefault()?.Id??0;
        var array=Enum.GetValues<BuildMetric>().Where(m=>current.Items(m).Length>0).ToArray();
        MetricsList=array.Select(m=>new Choice<BuildMetric>(m,E.Name(m))).ToArray();
        if(!array.Contains(metric))metric=current.Preferred;
        UpdateCategories();
        SceneOptions=current.Scenes.Select(s=>new Choice<string>(s.Scene,s.Scene)).ToArray();
        scene=Scene?.Value??SceneOptions.FirstOrDefault()?.Value;
        marked.Remove(baseline);
        previous=null;
        await CalculateWarnings(ct);
        await Refilter(ct);
    }

    void UpdateCategories()
    {
        if(view==null)return;
        Categories=[new(null,L.AllKinds),..Enum.GetValues<BuildCategory>().Select(k=>new Choice<BuildCategory?>(k,E.Name(k)))];
    }
    async Task CalculateWarnings(CancellationToken ct)
    {
        var data=view;
        if(data==null)return;
        if(Base?.Value is {} earlier && (Compare || Prefs.Budget.GrowthPercent.HasValue) && earlier.Id!=previous?.Capture.Id)
            previous=await Hub.BuildViews.LoadAsync(earlier,ct);
        var budget=Prefs.Budget;
        var prior=previous;
        var alerts=await Task.Run(()=>data.Overruns(budget,prior).ToArray(),ct);
        ct.ThrowIfCancellationRequested();
        warnings=alerts;
    }
    void Empty()
    {
        Inspect(T("Supported sources","Fuentes compatibles"),"","Builds",Title,
            [new("Unity Editor","BuildReport · JSON v1"),new("Addressables / AssetBundles","Atlas · JSON v1"),
             new(L.Folder,T("Output files and optional hashes","Archivos de salida y hashes opcionales"))],
            [T("Export from Unity with Tools → SYNCOLLAPSE Atlas → Build. Existing output folders can be inspected offline.",
                "Exporta desde Unity con Tools → SYNCOLLAPSE Atlas → Build. Puedes examinar carpetas compiladas sin conexión.")],
            [Link(ShowReports,"Folder",FolderAsync)]);
    }

    [RelayCommand] public Task ImportBuildAsync()=>Run(L.EngImportBuild,async ct=>
    {
        if(await ImportAsync(EvidenceKind.Build,ct) is {} imported)await Switch(imported,ct,true);
    });
    [RelayCommand] public Task RegisterFolderAsync()=>Run(L.EngInspectFolder,async ct=>
    {
        if(Active is not {} p || await Ui.Folder(L.EngInspectFolder) is not string root)return;
        string[] modes=[T("Sizes and paths","Tamaños y rutas"),T("Include SHA-256 to detect same-size changes","Incluir SHA-256 para detectar cambios de igual tamaño")];
        if(await Ui.Choose(L.EngInspectFolder,modes) is not int choice)return;
        var item=await Hub.Builds.RegisterFolderAsync(p,root,ct,Shell.Progress(),choice==1);
        await Hub.LoadAsync(p,ct);
        await Switch(item,ct,true);
    });

    [RelayCommand] public Task BuildWindowsAsync()=>Run(WindowsBuildTitle,async ct=>
    {
        if(Active is {} p && await RequestBuild(p,ct) is {} build)await Switch(build,ct,true);
    });

    public Task SelectBuildAsync(Capture item)=>Run(Title,ct=>Switch(item,ct,false));
    async Task Switch(Capture item,CancellationToken ct,bool home)
    {
        if(item.Project!=ProjectId)return;
        var loaded=await Hub.OpenAsync(item,ct);
        if(!Here)return;
        var prior=Hub.Previous(item);
        await Hub.SaveAsync(Prefs with {BuildId=item.Id,Baseline=prior?.Id??0});
        view=loaded;metric=view!.Preferred;
        ClearView();
        baseline=prior?.Id??0;
        marked.Clear();
        Captures=Choices(Hub.BuildHistory);
        if(home || History || Scenes && view.Scenes.Length==0)tab=0;
        await PrepareView(ct);
        Changed();
    }
    internal async Task ShowComparisonAsync(long earlier,BuildMetric? preferred=null)
    {
        marked.Clear();
        if(preferred.HasValue && MetricsList.Any(x=>x.Value==preferred.Value))metric=preferred.Value;
        compareMode=0;comparisons=[];changeIndex=0;
        if(baseline!=earlier)await SelectBaseAsync(earlier);
        await ModeAsync("compare");
    }
    public Task SelectBaseAsync(long id)=>Run(L.EngBaseline,async ct=>
    {
        if(!Baselines.Any(c=>c.Id==id))return;
        baseline=id;previous=null;comparisons=[];changeIndex=0;marked.Remove(id);
        await Hub.SaveAsync(Prefs with {Baseline=id});
        await CalculateWarnings(ct);
        await Refilter(ct);
    });

    [RelayCommand] public Task ModeAsync(string? key)=>Safe(async()=>
    {
        if(!Here)return;
        tab=key switch{"scenes"=>1,"compare"=>2,"history"=>3,"budget"=>4,_=>0};
        deltaCategory=null;FindValue="";NoticeText="";Table.Reset();
        if(Budgets)BuildBudgetFields();
        await RefreshRows();
    });

    [RelayCommand] void ClearFilters()
    {
        category=null;group=null;folder="";FindValue="";Schedule();
    }
    [RelayCommand] void Up(){folder=Parent(folder);Schedule();}
    [RelayCommand] void CategoryBar(MeterRow? row)
    {
        if(row?.Data is BundleGroup partition)
            group=group==partition?null:partition;
        else if(row?.Data is BuildCategory kind)
            category=category==kind?null:kind;
        else return;
        folder="";FindValue="";Schedule();
    }
    [RelayCommand] public void Tile(ChartRow? row)
    {
        if(row?.Select==null)return;
        int which=Array.FindIndex(visible,x=>x is Contribution item && item.Key==row.Select);
        if(which>=0)
        {
            Table.Focus(which);
            Shell.ShowInspector=true;
        }
    }
    [RelayCommand] void SceneBar(MeterRow? row)
    {
        if(row?.Data is string name)Scene=SceneOptions.FirstOrDefault(x=>x.Value==name);
    }
    [RelayCommand] void TimePoint(PlotPoint? point)
    {
        if(point?.Data is not Capture c)return;
        var i=Array.FindIndex(visible,r=>r is Capture data && data.Id==c.Id);
        if(i>=0)Table.Focus(i);
    }
    [RelayCommand] Task CompareMarkedAsync()
    {
        if(marked.Count==0)return Task.CompletedTask;
        comparisons=[];changeIndex=0;
        return ModeAsync("compare");
    }
    protected override Func<ReportOptions,EngineeringBook>? Book()
    {
        if(view is not {} data)return null;
        if(Compare && comparisons.Length>0)
        {
            var all=comparisons;
            return options=>EngineeringBook.Compare(options,all);
        }
        var limits=Prefs.Budget;
        var prior=previous;
        var history=Hub.BuildHistory;
        return options=>EngineeringBook.Build(options,data,limits,prior,history);
    }
    public override IEnumerable<ActionItem> Actions()
    {
        foreach(var a in base.Actions())yield return a;
        if(Active==null)yield break;
        if(OperatingSystem.IsWindows())yield return new(WindowsBuildTitle,BuildWindowsAsync);
        yield return new(L.EngImportBuild,ImportBuildAsync);
        yield return new(L.EngInspectFolder,RegisterFolderAsync);
        yield return new(L.EngBudget,()=>ModeAsync("budget"));
    }
}
