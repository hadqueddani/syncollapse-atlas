using Atlas.Core;
using Atlas.Engineering;
using Atlas.Infrastructure;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public abstract partial class EngineeringPage : SectionModel,IDisposable
{
    protected EngineeringPage(ShellModel shell):base(shell)
    {
        Table.Inspect=Select;
        Table.Open=row=>Safe(()=>Activate(row));
    }
    protected EngineeringWorkspace Hub=>Shell.Engineering;
    protected EngineeringPreferences Prefs=>Hub.Settings;
    public EngineeringLanguage E=>L.E;
    protected string T(string en,string es)=>L.T(en,es);
    public override object Inspector=>this;
    public EvidenceTable Table {get;}=new();
    public Metric[] Metrics {get;protected set;}=[];
    public bool HasMetrics=>Metrics.Length>0;
    public abstract string Title {get;}
    public string ToolIcon=>Area.ToString();
    public bool Demo=>Shell.HasProject && Hub.ProjectId==Active?.Id && Hub.HasDemo;
    public string DemoTitle=>T("Load Signal Harbor reports","Cargar informes de Signal Harbor");
    public string ExportTitle=>T("Export report","Exportar informe");
    public string ImportTitle=>T("Import JSON","Importar JSON");
    public string ShowReports=>T("Unity reports folder","Carpeta de informes de Unity");
    public string RecommendationsTitle=>T("Find opportunities","Buscar oportunidades");
    public string LimitsTitle=>T("Scope & limits","Alcance y límites");
    public string DisplayHint=>T("Select a row to inspect the evidence.","Selecciona una fila para inspeccionar los datos.");
    public string InspectorTitle {get;private set;}="";
    public string InspectorSubtitle {get;private set;}="";
    public string InspectorIcon {get;private set;}="Info";
    public string InspectorType {get;private set;}="";
    public DetailField[] Fields {get;private set;}=[];
    public DetailField[] HeadFields {get;private set;}=[];
    public DetailField[] MoreFields {get;private set;}=[];
    public bool HasMore=>MoreFields.Length>0;
    public string[] Notes {get;private set;}=[];
    public PageButton[] Links {get;private set;}=[];
    public bool HasNotes=>Notes.Length>0;
    public bool HasLinks=>Links.Length>0;
    public bool HasSubhead=>InspectorSubtitle.Length>0;
    public bool Ready=>!loading && Shell.HasProject;
    public bool Loading=>loading;
    public bool Filtering {get;private set;}
    protected bool Here=>Shell.Page==this && Active!=null && Active.Id==project;
    protected long ProjectId=>project;
    protected string FindValue="";
    public string Find
    {
        get=>FindValue;
        set { if(SetProperty(ref FindValue,value))Schedule(180); }
    }
    bool loading;
    long project;
    CancellationTokenSource? life,filter;

    public override Task EnterAsync()=>Safe(async()=>
    {
        Stop(ref life);
        Stop(ref filter);
        var current=life=new();
        var token=current.Token;
        bool switched=Active?.Id!=project;
        project=Active?.Id??0;
        loading=true;Filtering=false;
        if(switched || Active==null)
        {
            FindValue="";
            Table.Reset();
            Reset();
            Inspect(Title,"",ToolIcon,L.Inspector,[],[L.SelectProjectHint]);
        }
        Changed();
        try
        {
            if(Active is not {} p)return;
            await Hub.LoadAsync(p,token);
            token.ThrowIfCancellationRequested();
            if(Here)await LoadAsync(switched,token);
        }
        catch(OperationCanceledException)when(token.IsCancellationRequested){}
        finally
        {
            if(current==life){loading=false;Changed();}
        }
    });

    protected abstract Task LoadAsync(bool switched,CancellationToken ct);
    protected abstract Task Refilter(CancellationToken ct);
    protected abstract void Reset();
    protected abstract void Select(EvidenceRow? row);
    protected virtual Task Activate(EvidenceRow row)
    {
        Shell.ShowInspector=true;
        return Task.CompletedTask;
    }
    public override void Leave()
    {
        Stop(ref life);
        Stop(ref filter);
        loading=false;Filtering=false;
    }
    protected void ClearAnalysis()
    {
        // Inspector commands can capture a single node and retain its entire connected component.
        Reset();
        Table.Reset();
        Inspect(Title,"",ToolIcon,L.Inspector,[]);
    }
    protected CancellationToken VisibleToken=>life?.Token??CancellationToken.None;
    protected static void Stop(ref CancellationTokenSource? source)
    {
        var prior=source;source=null;
        prior?.Cancel();prior?.Dispose();
    }
    protected new Task Run(string name,Func<CancellationToken,Task> work)=>base.Run(name,ct=>
    {
        Stop(ref filter);
        Filtering=false;
        OnPropertyChanged(nameof(Filtering));
        return work(ct);
    });

    protected async Task<Project> RefreshIndex(CancellationToken ct)
    {
        if(!Here || Active is not {} project)throw new EngineeringException("projectMismatch");
        var cache=Hub.Estimates;
        var scan=await Hub.Scanner.ScanAsync(project,ct,Shell.Progress());
        await Shell.SelectAsync(project.Id);
        ct.ThrowIfCancellationRequested();
        if(!Here || Active?.Id!=project.Id)throw new EngineeringException("projectMismatch");
        if(cache!=null && cache.Project==project.Id && cache.Scanned==project.ScannedUtc && scan.Issues==0 &&
            scan.Count==project.FileCount && scan.Reused==scan.Count && Hub.ProjectId==project.Id)
            Hub.Estimates=cache with {Scanned=Active.ScannedUtc};
        return Active;
    }
    protected void Schedule(int delay=0)
    {
        if(Here && !Loading)_=RefreshRows(delay);
    }
    protected Task RefreshRows(int delay=0)=>Safe(async()=>
    {
        Stop(ref filter);
        var source=filter=CancellationTokenSource.CreateLinkedTokenSource(VisibleToken);
        var ct=source.Token;
        Filtering=true;OnPropertyChanged(nameof(Filtering));
        try
        {
            if(delay>0)await Task.Delay(delay,ct);
            if(Here)await Refilter(ct);
            ct.ThrowIfCancellationRequested();
        }
        catch(OperationCanceledException)when(ct.IsCancellationRequested){}
        finally
        {
            if(filter==source)
            {
                Filtering=false;
                OnPropertyChanged(nameof(Filtering));
                Stop(ref filter);
            }
        }
    });
    protected void Inspect(string title,string subtitle,string icon,string type,IEnumerable<DetailField> fields,
        IEnumerable<string>? notes=null,IEnumerable<PageButton>? links=null)
    {
        InspectorTitle=title;
        InspectorSubtitle=subtitle;
        InspectorIcon=icon;
        InspectorType=type;
        Fields=fields.ToArray();
        Notes=notes?.Where(n=>n.Length>0).Distinct().ToArray()??[];
        Links=links?.ToArray()??[];
        int count=HasLinks?Math.Min(Fields.Length,3):Fields.Length;
        HeadFields=Fields[..count];MoreFields=Fields[count..];
        foreach(string name in new[]{nameof(InspectorTitle),nameof(InspectorSubtitle),nameof(InspectorIcon),nameof(InspectorType),
            nameof(Fields),nameof(HeadFields),nameof(MoreFields),nameof(HasMore),nameof(Notes),nameof(Links),nameof(HasNotes),nameof(HasLinks),nameof(HasSubhead)}) OnPropertyChanged(name);
    }
    protected PageButton Link(string title,string icon,Func<Task> task,bool primary=false)=>
        new(title,icon,new AsyncRelayCommand(()=>Safe(task)),primary);

    protected IEnumerable<PageButton> FileLinks(string? path,bool source=true)
    {
        if(string.IsNullOrEmpty(path))yield break;
        if(source && AssetRules.IsAsset(path))
        {
            if(Atlas.Optimizer.Geometry.GeometryEngine.CanRead(path) && Active is { } project)
                yield return Link("Mesh Optimizer","Models",()=>Shell.GoModelsAsync(SafeFileSystem.Child(project.Root,path)));
            yield return Link(L.OpenInAssets,"Assets",()=>At(path,false));
            yield return Link(L.Dependencies,"Dependencies",()=>At(path,true));
            if(Area!=Area.Intelligence)yield return Link(L.IntelligenceTitle,"Intelligence",()=>Shell.GoUsageAsync(path));
        }
        yield return Link(L.CopyPath,"Copy",async()=>{await Ui.Copy(path);Shell.Notify(L.Copied);});
    }
    protected async Task At(string path,bool graph)
    {
        if(Active is not {} p || Shell.Busy)return;
        if(await Task.Run(()=>Shell.Db.FileAt(p.Id,path))==null)
        {
            Shell.Notify(T("This path is absent from the current index. Scan the project to check for changes.",
                "La ruta no está en el índice actual. Analiza el proyecto para comprobar los cambios."),true);
            return;
        }
        if(graph)
        {
            Shell.Section<DependenciesModel>().Request(path);
            await Shell.NavigateAsync(Area.Dependencies);
        }
        else await Shell.GoFileAsync(path);
    }

    protected static bool Matches(string path,string text)=>text.Length==0 || path.Contains(text,StringComparison.OrdinalIgnoreCase);
    protected static string FileIcon(string key)=>AssetRules.Classify(key).ToString();
    protected static string Name(string key)=>key.Contains('/')?RelativePath.Name(key):key;
    protected static string Parent(string key)=>key.Contains('/')?RelativePath.Parent(key):"";
    protected static double Ratio(long x,long max)=>max==0?0:Math.Clamp(100d*x/max,0,100);
    protected CaptureChoice[] Choices(IEnumerable<Capture> items)=>items.Select(c=>CaptureChoice.Of(c,L)).ToArray();

    [RelayCommand] public Task SampleAsync()=>Run(DemoTitle,async ct=>
    {
        if(!Demo || Active is not {} p)return;
        if(!await Ui.Confirm(DemoTitle,T("Import the documented Windows builds, bundle manifest, inventory and Editor and player sessions including recorded frames when present from a test copy of Signal Harbor. These are historical captures, not the current state.",
            "Importa las compilaciones de Windows, el manifiesto de paquetes, el inventario y las sesiones con sus fotogramas disponibles de una copia de prueba de Signal Harbor. Son capturas históricas del ejemplo."),L.Continue))return;
        await Hub.ImportDemoAsync(p,ct,Shell.Progress());
        await Shell.Page.EnterAsync();
        Shell.Notify(T("Loaded the example reports.","Se cargaron los informes del ejemplo."));
    });

    [RelayCommand] public Task FolderAsync()=>Safe(()=>
    {
        if(Active==null)return Task.CompletedTask;
        var directory=EngineeringWorkspace.Library(Active);
        if(Directory.Exists(directory))Shell.Native.ShowFolder(directory);
        else Shell.Notify(T("No companion reports yet. In Unity use Tools → SYNCOLLAPSE Atlas, then export a report.",
            "Aún no hay informes. En Unity usa Tools → SYNCOLLAPSE Atlas y exporta un informe."),true);
        return Task.CompletedTask;
    });
    [RelayCommand] protected Task RecommendAsync()=>Safe(()=>Shell.NavigateAsync(Area.Smart));
    [RelayCommand] public Task ScanIndexAsync()=>Shell.ScanAsync();
    protected async Task<Capture?> ImportAsync(EvidenceKind kind,CancellationToken ct)
    {
        if(Active is not {} p)return null;
        var label=kind switch
        {
            EvidenceKind.Build=>T("Build or bundle report","Informe de compilación o paquetes"),
            EvidenceKind.Inventory=>T("Unity inventory","Inventario de Unity"),_=>T("Profiler session","Sesión del perfilador")
        };
        string[] paths=await Ui.Files(label,["*.json"]);
        if(paths.Length==0)return null;
        if(!await Ui.Confirm(label,T("Associate these captures with ","Asociar estas capturas a ")+p.Name+"?",
            T("Import","Importar"),paths))return null;
        Capture? last=null;
        var progress=Shell.Progress();
        foreach(var path in paths)
        {
            ct.ThrowIfCancellationRequested();
            last=kind==EvidenceKind.Build?await Hub.Builds.ImportAsync(p,path,ct,progress):
                await Hub.Captures.ImportAsync(p,path,kind,ct,progress);
            if(kind==EvidenceKind.Build)await Shell.ObserveBuildAsync(p,last,ct);
        }
        await Hub.LoadAsync(p,ct);
        Shell.Notify(T("Reports imported","Informes importados")+"   ·   "+paths.Length);
        return last;
    }
    public string WindowsBuildTitle=>T("Build Windows x64 with Unity","Compilar para Windows x64 con Unity");
    protected async Task<Capture?> RequestBuild(Project p,CancellationToken ct)
    {
        if(!Here || p.Id!=ProjectId || await Ui.Folder(T("New build outside the project","Nueva compilación fuera del proyecto")) is not {} parent)
            return null;
        var service=Hub.Rebuild;
        var modes=new[]{T("Incremental · may omit cached asset contributions","Incremental · puede omitir recursos en caché"),
            T("Full rebuild · discards cached build results","Completa · descarta los resultados en caché")};
        if(await Ui.Choose(WindowsBuildTitle,modes) is not int mode)return null;
        var request=await service.PrepareAsync(p,parent,Shell.Options,ct,cleanBuildCache:mode==1);
        var message=T(
            "Only run trusted projects. Unity executes project and package scripts and can update generated files. Uses enabled scenes, the current development setting and detailed reports. Windows x64 must already be selected. Cancelling stops Atlas from waiting. An active Unity build may finish independently.",
            "Usa solo proyectos de confianza. Unity ejecuta scripts del proyecto y paquetes y puede actualizar archivos generados. Usa las escenas habilitadas, el ajuste de desarrollo actual e informes detallados. Selecciona Windows x64 de antemano. Al cancelar, Atlas deja de esperar y Unity puede terminar la compilación por su cuenta.");
        if(request.CleanBuildCache)message+="\n\n"+T(
            "Unity will clear cached build results, then rebuild all scripts and player data. Allow extra time and disk space.",
            "Unity descartará los resultados de compilación en caché y recompilará todos los scripts y datos del juego. Reserva más tiempo y espacio en disco.");
        string confirm=request.CleanBuildCache?T("Clear build cache and build","Borrar caché y compilar"):T("Build","Compilar");
        if(!await Ui.Confirm(WindowsBuildTitle,message,confirm,
            [p.Root,"Unity "+p.Info.Version+"   ·   "+request.Editor,request.Output,"Player/AtlasPlayer.exe  ·  BuildReport.json  ·  Editor.log"]))return null;
        if(!Here || Active?.Id!=p.Id)throw new EngineeringException("stale");
        var build=await service.RunAsync(request,request.ApprovalId,Shell.Options,ct,Shell.Progress());
        Hub.Estimates=null;
        await Hub.LoadAsync(p,ct);
        await Shell.ObserveBuildAsync(p,build,ct);
        Shell.Notify(L.EngOutput+"   ·   "+E.Size(build.Header.OutputBytes)+"   ·   "+request.Output,true);
        return build;
    }
    protected abstract Func<ReportOptions,EngineeringBook>? Book();
    protected virtual Capture? Raw=>null;
    [RelayCommand] public Task ReportAsync()=>Run(ExportTitle,async ct=>
    {
        var build=Book();
        var capture=Raw;
        if(build==null && capture==null){Shell.Notify(E.Message("nothingSelected"));return;}
        var masked=T("Mask paths and names","Ocultar rutas y nombres");
        var full=T("Include identifying fields","Incluir identificadores");
        var modes=new[]{EngineeringFormat.Html,EngineeringFormat.Csv,EngineeringFormat.Json};
        var names=build==null?new List<string>():modes.Select(m=>m.ToString().ToUpperInvariant()+"    ·    "+masked)
            .Concat(modes.Select(m=>m.ToString().ToUpperInvariant()+"    ·    "+full)).ToList();
        if(capture!=null)names.Add(T("Capture JSON    ·    For reimport, preserves identity","JSON de captura    ·    Para reimportar con identificadores"));
        if(await Ui.Choose(ExportTitle,names) is not int selection)return;
        bool raw=capture!=null && selection==names.Count-1;
        if((raw || selection>=3) && !await Ui.Confirm(ExportTitle,T(
            "This file can contain project and object names, paths, IDs and configuration. Keep it private unless reviewed.",
            "El archivo puede incluir nombres de proyecto y objetos, rutas, identificadores y ajustes. Revísalo antes de compartirlo."),L.Continue))return;
        if(await Ui.Folder(ExportTitle) is not string output)return;
        var options=new ReportOptions(L.Spanish,selection<3);
        var path=raw?await Hub.Reports.CopyCaptureAsync(capture!,output,ct,Shell.Progress()):
            await Hub.Reports.WriteAsync(output,modes[selection%3],()=>build!(options),ct,Shell.Progress());
        Shell.Notify(T("Report saved","Informe guardado")+"  ·  "+path,true);
    });

    public override IEnumerable<ActionItem> Actions()
    {
        if(Active==null)yield break;
        if(Demo)yield return new(DemoTitle,SampleAsync);
        yield return new(ShowReports,FolderAsync);
        if(Book()!=null || Raw!=null)yield return new(ExportTitle,ReportAsync);
    }

    public virtual void Dispose()
    {
        Stop(ref life);Stop(ref filter);
        GC.SuppressFinalize(this);
    }
}
