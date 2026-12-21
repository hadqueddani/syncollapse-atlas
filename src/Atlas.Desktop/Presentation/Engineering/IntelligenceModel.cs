using Atlas.Core;
using Atlas.Engineering;
using Atlas.Optimizer;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed partial class IntelligenceModel(ShellModel shell,AssetIntelligence analyzer,AssetSimilarity similarity,
    PerformanceSessions captures,EngineDiscovery discovery,GeometryEvidence geometry):EngineeringPage(shell)
{
    internal const string OptionsKey="usage.v1";
    int tab;
    string? request;
    bool rebuilding;
    UsageOptions options=new();
    UsageNode? focus;
    readonly HashSet<string> picked=new(RelativePath.Comparer);
    readonly Stack<UsageNode> previous=new();
    Choice<int>? group,relation,sort;
    Choice<UsageScope?>? left,right;
    public UsageGraph? Graph {get;private set;}
    public SimilarityResult? MatchesFound {get;private set;}
    public override Area Area=>Area.Intelligence;
    public override string Title=>L.IntelligenceTitle;
    public bool HasGraph=>Graph!=null;
    public bool Browse=>tab==0;
    public bool Relations=>tab==1;
    public bool Scenes=>tab==2;
    public bool Similar=>tab==3;
    public bool History=>tab==4;
    public bool Rules=>tab==5;
    public bool Models=>tab==6;
    public ModelSurvey? ModelCosts {get;private set;}
    public bool HasModelCosts=>ModelCosts!=null;
    public string MeasureLabel=>T("Measure models","Medir modelos");
    public string ModelHint=>T("Rank supported sources by triangle count. Check the buffer estimate and review links before opening a model in Mesh Optimizer.",
        "Ordena por triángulos. Comprueba los búferes estimados y revisa los vínculos antes de abrir el modelo en Mesh Optimizer.");
    Choice<int>? byModel;
    public Choice<int>[] ModelOrder {get;private set;}=[];
    public Choice<int>? ModelSort {get=>byModel;set{if(value!=null && SetProperty(ref byModel,value))Schedule();}}
    public bool HasPrevious=>previous.Count>0;
    public bool Reviewing=>!Rules && (History || HasGraph);
    public bool Intro=>!Rules && !History && !HasGraph && !Loading;
    public bool HasPicked=>Browse && picked.Count>0;
    public bool HasScenes=>Graph?.Scopes.Count>0;
    public bool HasMatches=>MatchesFound!=null;
    public string QuarantineLabel=>T("Review","Revisar")+" "+picked.Count;
    public string AnalyzeLabel=>HasGraph?L.Rescan:L.Analyze;
    public string PairLabel=>T("Find matches","Buscar pares");
    public string ExactLabel=>T("Exact only","Solo exactos");
    public string IntroHeading=>T("Trace how your project uses assets","Sigue el uso de recursos en tu proyecto");
    public string IntroHint=>T("Analyze build scenes, scripts, importer settings and content keys. Import a Unity session to compare observed use across scenes.",
        "Analiza escenas de compilación, scripts, importadores y claves de contenido. Importa una sesión de Unity para comparar el uso observado entre escenas.");
    public string RouteLabel=>T("Follow links","Seguir vínculos");
    public string FocusName=>focus?.Path??RouteLabel;
    public string Hint {get;private set;}="";
    public string[] Tabs {get;private set;}=[];
    public Choice<int>[] Groups {get;private set;}=[];
    public Choice<int>[] Directions {get;private set;}=[];
    public Choice<int>[] Sorts {get;private set;}=[];
    public Choice<UsageScope?>[] ScopeList {get;private set;}=[];
    public FormField[] OptionsFields {get;private set;}=[];
    public string RuleHint=>T("Use one or more values separated by |. Root and exclusion patterns accept * and ?. Registered files are logical keys only. Atlas does not open external paths.",
        "Separa los valores con |. Las raíces y exclusiones admiten * y ?. Las claves externas solo se comparan como texto. Atlas no abre las rutas externas.");
    public string ApplyLabel=>T("Save and analyze","Guardar y analizar");
    public int Tab
    {
        get=>tab;
        set
        {
            if(value<0 || value>6 || tab==value || !Ready)return;
            if(value==1 && Table.Selection?.Data is UsageNode selected)focus=selected;
            tab=value;FindValue="";Changed();Schedule();
        }
    }
    public Choice<int>? Group {get=>group;set{if(value!=null && SetProperty(ref group,value))Schedule();}}
    public Choice<int>? Relation {get=>relation;set{if(value!=null && SetProperty(ref relation,value))Schedule();}}
    public Choice<int>? Sort {get=>sort;set{if(value!=null && SetProperty(ref sort,value))Schedule();}}
    public Choice<UsageScope?>? Left {get=>left;set{if(value!=null && SetProperty(ref left,value))Schedule();}}
    public Choice<UsageScope?>? Right {get=>right;set{if(value!=null && SetProperty(ref right,value))Schedule();}}
    public void Request(string path){request=path;locate=null;}

    protected override void Reset()
    {
        Graph=null;Related=null;focus=null;MatchesFound=null;ModelCosts=null;picked.Clear();previous.Clear();left=right=null;
        Metrics=[];Hint="";tab=0;FindValue="";
    }
    public override void Leave()
    {
        base.Leave();
        request=null;locate=null;
        Reset();Table.Reset();
    }
    protected override async Task LoadAsync(bool switched,CancellationToken ct)
    {
        var id=ProjectId;
        options=await Task.Run(()=>Hub.Store.Preference(id,OptionsKey,new UsageOptions()),ct);
        ct.ThrowIfCancellationRequested();
        Tabs=[L.Assets,T("Links","Vínculos"),T("Sessions","Sesiones"),T("Matches","Pares"),L.EngHistory,T("Rules","Reglas"),"3D"];
        ModelOrder=[new(0,L.MTriangles),new(1,L.MVertices),new(2,T("Buffers","Búferes")),new(3,L.EngSize)];
        byModel=ModelOrder[byModel?.Value??0];
        var groups=new[]{T("Assets","Recursos"),T("All sources","Todas las fuentes"),
            T("Entry points","Puntos de entrada"),T("Shared","Compartidos"),T("Exclusive","Exclusivos"),
            T("Cycles","Ciclos"),T("Dynamic gaps","Cargas inciertas"),T("Duplicate IDs","ID duplicados"),
            T("Read gaps","Lectura parcial"),T("Candidates","Candidatos")}
            .Select((name,i)=>new Choice<int>(i,name));
        Groups=[..groups,..Enum.GetValues<UsageState>().Select(s=>new Choice<int>(100+(int)s,E.Usage(s))),
            ..Enum.GetValues<AssetKind>().Where(k=>k!=AssetKind.Metadata).Select(k=>new Choice<int>(200+(int)k,L.CategoryName(k)))];
        group=Groups.FirstOrDefault(x=>x.Value==group?.Value)??Groups[0];
        Directions=[..new[]{T("Evidence","Evidencia"),T("Dependencies","Dependencias"),T("Used by","Referenciado por"),
            T("Transitive","Transitivas"),T("All users","Todos los orígenes"),T("Entry chain","Ruta de entrada"),
            T("Cycle","Ciclo")}.Select((name,i)=>new Choice<int>(i,name))];
        relation=Directions.ElementAtOrDefault(relation?.Value??0)??Directions[0];
        Sorts=[new(0,T("Largest first","Mayor tamaño")),new(1,T("Path","Ruta")),new(2,T("Most used","Más referencias"))];
        sort=Sorts.ElementAtOrDefault(sort?.Value??0)??Sorts[0];
        FillOptions();
        if(rebuilding)return;
        if((request!=null || locate!=null) && Active is {ScannedUtc:0}){await AnalyzeAsync();return;}
        if((request!=null || locate!=null) && Active is {ScannedUtc:>0} project)
        {
            await Populate(project,ct,null);
            return;
        }
        await Refilter(ct);
    }

    [RelayCommand] public Task AnalyzeAsync()=>Run(Title,async ct=>
    {
        if(!Here)return;
        rebuilding=true;
        try
        {
            var p=await RefreshIndex(ct);
            await Populate(p,ct,Shell.Progress());
        }
        finally{rebuilding=false;Changed();}
    });

    async Task Populate(Project p,CancellationToken ct,IProgress<WorkProgress>? progress)
    {
        var visit=locate;
        locate=null;
        if(visit!=null)await Task.Run(()=>visit.Resolve(Hub.Store,p.Id),ct);
        var graph=await analyzer.AnalyzeAsync(p,options,ct,progress,includePerformance:visit?.Session);
        var relatives=visit==null?null:await Task.Run(()=>FrameResources.Find(graph,visit,ct),ct);
        ct.ThrowIfCancellationRequested();
        if(!Here)return;
        var prior=request??focus?.Path;
        Graph=graph;Related=relatives;MatchesFound=null;ModelCosts=null;
        previous.Clear();picked.Clear();
        focus=prior==null?null:graph.Find(prior);
        if(visit!=null)
        {
            FindValue="";tab=2;request=null;
        }
        else if(request!=null)
        {
            FindValue="";tab=focus==null?0:1;
            if(focus==null)Shell.Notify(L.EngChanged);
            request=null;
        }
        focus??=graph.Nodes.FirstOrDefault(x=>x.IsAsset);
        if(tab==5)tab=0;
        ScopeList=[new(null,T("All observations","Todas las observaciones")),
            ..graph.Scopes.Select(s=>new Choice<UsageScope?>(s,"#"+s.Session+" · "+(s.Scene==""?"—":s.Scene)+"  ("+s.Count+")"+(s.Historical?" *":"")))];
        left=ScopeList[0];right=ScopeList.ElementAtOrDefault(2)??ScopeList[0];
        Metrics=[new(L.Assets,graph.Assets.ToString("N0"),T("Cache hits","Lecturas reutilizadas")+"  "+graph.CacheHits.ToString("N0")),
            new(T("Links","Vínculos"),graph.Links.ToString("N0"),E.Usage(UsageSignal.Cycle)+"  "+graph.Components),
            new(T("Candidates","Candidatos"),graph.Candidates.ToString("N0"),Units.Size(graph.CandidateBytes)+"  ·  "+E.EvidenceLimit),
            new(T("Unknown loads","Cargas inciertas"),graph.DynamicGaps.ToString("N0"),T("Read gaps","Lectura parcial")+"  "+graph.ReadGaps)];
        await Refilter(ct);
        Changed();
    }
    protected override Func<ReportOptions,EngineeringBook>? Book()
    {
        if(Graph is not {} graph)return null;
        var matches=MatchesFound;
        var survey=ModelCosts;
        var related=Related;
        return options=>EngineeringBook.Usage(graph,matches,options,survey,related);
    }
    public override IEnumerable<ActionItem> Actions()
    {
        if(Active==null)yield break;
        yield return new(Title+" · "+AnalyzeLabel,AnalyzeAsync);
        yield return new(Title+" · "+ImportTitle,ImportUsageAsync);
        if(HasGraph)yield return new(PairLabel,SimilaritiesAsync);
        if(HasGraph)yield return new(Title+" · "+MeasureLabel,MeasureModelsAsync);
        foreach(var action in base.Actions())yield return action;
    }
}
