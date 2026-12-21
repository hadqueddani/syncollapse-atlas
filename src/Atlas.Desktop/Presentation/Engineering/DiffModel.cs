using Atlas.Core;
using Atlas.Engineering;
using Atlas.Infrastructure;
using Atlas.Optimizer;
using Atlas.VersionControl;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed record DiffPreferences(bool VerifyAll=true,bool Generated=false,bool Infer=true,bool Unified=false,
    bool IgnoreSpaces=false,int Count=32,int MiB=512);

public sealed partial class DiffModel(ShellModel shell,ProjectVersions versions,ProjectDiff engine,DiffDetails details,
    DiffEvidence evidence,EngineDiscovery discovery,Atlas.Optimizer.Geometry.GeometryEngine geometry):EngineeringPage(shell)
{
    public const string OptionsKey="project-diff.v1";
    public override Area Area=>Area.Diff;
    public override string Title=>L.DiffTitle;
    int tab;
    VersionSource? a;
    VersionSource b=new();
    SnapshotSpace usage=new(0,0,0);
    SnapshotInfo[] snapshots=[];
    OperationRecord[] archives=[];
    EvidenceDelta[] linked=[];
    Choice<FileDelta>? filter;
    Choice<int>? order;
    DiffPreferences preferences=new();
    public ProjectComparison? Pair {get;private set;}
    public VersionSource? SourceA=>a;
    public VersionSource SourceB=>b;
    public string NameA=>Label(a);
    public string NameB=>Label(b);
    public string ChooseLabel=>T("Choose version","Elegir versión");
    public string CompareLabel=>T("Compare","Comparar");
    public string OpenLabel=>T("Inspect file","Inspeccionar");
    public string MissingHint=>a!=null && a!=b ?
        (a.Key==ReferenceFolder && b.Kind==VersionOrigin.Project?T("Compare Signal Harbor 1.2 with this project","Compara Signal Harbor 1.2 con este proyecto"):
        T("Ready to compare the selected versions","Todo listo para comparar las versiones seleccionadas")) : T("Choose two versions to compare their files, GUIDs and project settings.",
        "Elige dos versiones para comparar sus archivos, GUID y ajustes del proyecto.");
    public string OriginHint=>a?.Key==ReferenceFolder && b.Kind==VersionOrigin.Project ?
        T("Select Compare. Look for HarborBeacon.cs, the sunset light in Signal Harbor.unity and the new Marker Run scene.",
            "Pulsa Comparar. Busca HarborBeacon.cs, la luz de atardecer de Signal Harbor.unity y la nueva escena Marker Run.") : T("Use folders, Git revisions, verified backups or Atlas snapshots. All sources are read-only.",
        "Usa carpetas, revisiones de Git, respaldos verificados o instantáneas. Todos los orígenes son de solo lectura.");
    static string ReferenceFolder=>Path.Combine(AppContext.BaseDirectory,"Extras","Signal Harbor 1.2");
    static bool ReferenceAvailable()
    {
        try
        {
            var root=SafeFileSystem.Root(ReferenceFolder);
            return File.Exists(SafeFileSystem.Child(root,"Assets/Harbor/Scenes/Tidal Station.unity"));
        }
        catch(Exception ex) when(SafeFileSystem.Recoverable(ex)){return false;}
    }
    public string SwapLabel=>T("Swap versions","Intercambiar versiones");
    public string CaptureLabel=>T("New snapshot","Nueva instantánea");
    public string DeleteLabel=>T("Remove snapshot","Quitar instantánea");
    public string MetaHint=>T("A snapshot stores hashes, GUIDs, sizes and references. Create a backup to recover files.",
        "Una instantánea guarda hashes, GUID, tamaños y referencias. Para recuperar archivos, crea un respaldo.");
    public string SpaceLabel=>$"{usage.Count:N0} / {preferences.Count:N0}    ·    {E.Size(usage.LogicalBytes)} / {preferences.MiB:N0} MiB   ·   "+
        T("Logical metadata size","Tamaño lógico de metadatos");
    public string VerifyLabel=>T("Read all files and recompute hashes","Leer todos los archivos y recalcular hashes");
    public string VerifyHint=>T("Turn off to reuse cached hashes when the path, size and modification time match. Edits that preserve all three may be missed.",
        "Desactiva para reutilizar hashes según ruta, tamaño y fecha. Los cambios que conserven los tres datos pueden pasar inadvertidos.");
    public string CacheLabel=>T("Include generated files and caches","Incluir archivos generados y cachés");
    public string InferLabel=>T("Suggest moves by file name and similar size","Sugerir movimientos por nombre y tamaño similar");
    public string RetentionLabel=>T("Snapshot limits","Límites de instantáneas");
    public string RetentionHint=>T("Creation stops at either limit. Previous snapshots remain until you explicitly remove them.",
        "Al alcanzar un límite, se detiene la creación. Las instantáneas anteriores se conservan hasta que las elimines.");
    public string CountLabel=>T("Count (1–2,000)","Cantidad (1–2000)");
    public string BudgetLabel=>T("Metadata (1–32,768 MiB)","Metadatos (1–32 768 MiB)");
    [ObservableProperty] bool verifyAll=true;
    [ObservableProperty] bool generated;
    [ObservableProperty] bool infer=true;
    [ObservableProperty] string keepCount="32";
    [ObservableProperty] string budgetMiB="512";

    public bool Browsing=>!Reading && tab==0;
    public bool Impact=>!Reading && tab==1;
    public bool Linking=>!Reading && tab==2;
    public bool History=>!Reading && tab==3;
    public bool Options=>!Reading && tab==4;
    public bool HasPair=>Pair!=null;
    public bool Intro=>(Browsing || Impact) && !HasPair && !Loading;
    public bool Overview=>HasPair && (Browsing || Impact);
    public bool RowsVisible=>Overview || History;
    public bool CompareReady=>Ready && a!=null && a!=b;
    public bool CanSwap=>a!=null;
    public bool CanRead=>Browsing && Table.Selection?.Data is VersionDelta;
    public bool HasSnapshot=>History && Table.Selection?.Data is SnapshotInfo;
    public string[] Tabs {get;private set;}=[];
    public Choice<FileDelta>[] Filters {get;private set;}=[];
    public Choice<int>[] Orders {get;private set;}=[];
    public string Hint {get;private set;}="";
    public Choice<FileDelta>? Filter {get=>filter;set{if(value!=null && SetProperty(ref filter,value))Schedule();}}
    public Choice<int>? Order {get=>order;set{if(value!=null && SetProperty(ref order,value))Schedule();}}
    public int Tab
    {
        get=>tab;
        set
        {
            if(value<0 || value>4 || tab==value || !Ready || Reading)return;
            tab=value;FindValue="";Table.Reset();Changed();Schedule();
        }
    }

    protected override void Reset()
    {
        ResetReading();
        a=null;b=new();Pair=null;snapshots=[];archives=[];linked=[];Metrics=[];tab=0;
        LinkEvidence=false;focused=null;filter=null;order=null;Hint="";FindValue="";Evidences=[];Attachment=null;
    }
    public override void Leave()
    {
        base.Leave();Reset();Table.Reset();
    }
    public override void Dispose(){ResetReading();base.Dispose();}

    protected override async Task LoadAsync(bool switched,CancellationToken ct)
    {
        var project=ProjectId;
        preferences=await Task.Run(()=>Hub.Store.Preference(project,OptionsKey,new DiffPreferences()),ct);
        ct.ThrowIfCancellationRequested();
        VerifyAll=preferences.VerifyAll;Generated=preferences.Generated;Infer=preferences.Infer;
        KeepCount=preferences.Count.ToString();BudgetMiB=preferences.MiB.ToString();
        unified=preferences.Unified;ignoreSpaces=preferences.IgnoreSpaces;
        Tabs=[T("Changes","Cambios"),T("Impact","Impacto"),T("Evidence","Evidencias"),
            T("Snapshots","Instantáneas"),T("Options","Opciones")];
        Filters=[..Enum.GetValues<FileDelta>().Select(k=>new Choice<FileDelta>(k,E.Revision(k)))];
        Orders=[new(0,T("Size change","Variación")),new(1,T("Path","Ruta")),new(2,T("Largest B","Mayor B")),new(3,T("New links","Nuevos enlaces"))];
        filter=Filters.FirstOrDefault(x=>x.Value==filter?.Value)??Filters[0];
        order=Orders[order?.Value??0];
        await Sources(ct);
        if(a==null && snapshots.Length>0)a=snapshots[0].Source;
        if(a==null && archives.Length>0)a=new(VersionOrigin.Backup,archives[0].Key);
        if(a==null && Active is {} p && await Trust(p,ct)!=null)a=new(VersionOrigin.Git,"HEAD");
        if(a==null && Demo && await Task.Run(ReferenceAvailable,ct))a=new(VersionOrigin.Directory,ReferenceFolder);
        await LoadChoices(ct);
        await Refilter(ct);
    }

    async Task Sources(CancellationToken ct)
    {
        long id=ProjectId;
        var set=await Task.Run(()=>(Hub.Store.Snapshots(id,ct),Hub.Store.SnapshotUsage(id),
            Shell.Db.HistoryOf(id,["full","incremental","external"],0,2000).Where(x=>x.Status=="verified").ToArray()),ct);
        ct.ThrowIfCancellationRequested();
        (snapshots,usage,archives)=set;
    }

    string Label(VersionSource? v)
    {
        if(v==null)return ChooseLabel+"…";
        string title=E.Revision(v.Kind);
        string value=v.Kind switch
        {
            VersionOrigin.Project=>Active?.Name??"",
            VersionOrigin.Snapshot=>snapshots.FirstOrDefault(s=>s.Source==v)?.Stamp.Name??"#"+v.Key,
            VersionOrigin.Backup=>archives.FirstOrDefault(x=>x.Key==v.Key) is {} row?L.Date(row.Utc):v.Key,
            VersionOrigin.Directory=>Path.GetFileName(v.Key),
            _=>v.Key
        };
        return title+"   ·   "+value;
    }
    Task<GitSession?> Trust(Project project,CancellationToken ct)=>Task.Run(()=>Shell.Section<VersionControlModel>().ReviewedSession(project),ct);

    [RelayCommand] public Task ChooseSourceAsync(string side)=>Safe(async()=>
    {
        if(Active is not {} p || !Ready)return;
        var kinds=Enum.GetValues<VersionOrigin>();
        if(await Ui.Choose(ChooseLabel+" "+side,kinds.Select(k=>E.Revision(k)).ToArray()) is not int index)return;
        var kind=kinds[index];
        string? key="";
        switch(kind)
        {
            case VersionOrigin.Git:
                if(await Trust(p,VisibleToken) is not {} git)
                {
                    Shell.Notify(E.Message("gitReview"),true);return;
                }
                var refs=await git.BranchesAsync(VisibleToken);
                string[] choices=[T("Enter commit or revision…","Indicar commit o revisión…"),"HEAD",..refs];
                if(await Ui.Choose(E.Revision(kind),choices) is not int gitChoice)return;
                key=gitChoice==0?await Ui.Prompt(E.Revision(kind),T("Commit ID or revision","ID de commit o revisión"),"HEAD",L.Continue):choices[gitChoice];
                break;
            case VersionOrigin.Directory:
                key=await Ui.Folder(E.Revision(kind));
                break;
            case VersionOrigin.Snapshot:
                if(snapshots.Length==0){Tab=3;Shell.Notify(MetaHint,true);return;}
                if(await Ui.Choose(E.Revision(kind),snapshots.Select(x=>$"#{x.Id}   {x.Stamp.Name}   ·   {L.Date(x.Stamp.Utc)}").ToArray()) is not int choice)return;
                key=snapshots[choice].Source.Key;
                break;
            case VersionOrigin.Backup:
                key=await SelectBackup();
                break;
        }
        if(key==null || !Here)return;
        SetSource(side,new(kind,key));
    });

    async Task<string?> SelectBackup()
    {
        if(archives.Length==0){Shell.Notify(T("Create or verify a backup first.","Crea o verifica un respaldo primero."),true);return null;}
        var options=archives.Select(r=>$"{L.Date(r.Utc)}   ·   {E.Size(r.Bytes)}   ·   {r.Key[..8]}").ToArray();
        return await Ui.Choose(L.Backups,options) is int i?archives[i].Key:null;
    }

    public void SetSource(string side,VersionSource selected)
    {
        if(side=="A")a=selected;else b=selected;
        ApplySource(side,selected);
        ClearComparison();
    }
    void ClearComparison()
    {
        Pair=null;linked=[];focused=null;tab=0;FindValue="";Metrics=[];Table.Reset();
        ResetReading();Changed();Schedule();
    }

    [RelayCommand] void Swap()
    {
        if(a==null)return;
        (a,b)=(b,a);
        foreach(var picker in Evidences)picker.Swap();
        ClearComparison();
    }
    [RelayCommand] public Task CompareAsync()=>Run(CompareLabel,async ct=>
    {
        if(!CompareReady || Active is not {} project)return;
        var git=await Trust(project,ct);
        var result=await engine.CompareAsync(project,a!,b,git,ct,Shell.Progress(),new(preferences.Generated,preferences.VerifyAll),preferences.Infer);
        ct.ThrowIfCancellationRequested();
        var associations=await evidence.CompareAsync(result,Selections(true),Selections(false),ct);
        ct.ThrowIfCancellationRequested();
        Shell.DiffAlerts(associations);
        Pair=result;linked=associations;focused=null;tab=0;FindValue="";filter=Filters[0];
        SetTotals();Changed();
        await Refilter(ct);
        if(result.HasWarnings)Shell.Notify(T("Check scope and matching warnings in Impact.","Revisa el alcance y las advertencias en Impacto."),true);
    });

    [RelayCommand] public Task SaveOptionsAsync()=>Run(L.Save,async ct=>
    {
        if(!int.TryParse(KeepCount,out int count) || !int.TryParse(BudgetMiB,out int size))throw new EngineeringException("budget");
        new SnapshotPolicy(count,size).Validate();
        var next=new DiffPreferences(VerifyAll,Generated,Infer,Unified,IgnoreSpaces,count,size);
        await Save(next,ct);
        Shell.Notify(L.Saved);Changed();
    });
    async Task Save(DiffPreferences next,CancellationToken ct)
    {
        var id=ProjectId;
        await Task.Run(()=>Hub.Store.SavePreference(id,OptionsKey,next),ct);
        ct.ThrowIfCancellationRequested();preferences=next;
    }
    protected override Func<ReportOptions,EngineeringBook>? Book()
    {
        if(Pair is not {} pair)return null;
        var links=linked;var src=detail;var info=review?.Structure;var impact=owners;
        return opt=>EngineeringBook.Diff(pair,opt,links,src,info,impact);
    }
    public override IEnumerable<ActionItem> Actions()
    {
        if(Active==null)yield break;
        if(!Reading)
        {
            yield return new(ChooseLabel+" A",()=>ChooseSourceAsync("A"));
            if(CompareReady)yield return new(CompareLabel,CompareAsync);
            yield return new(CaptureLabel,SnapshotAsync);
        }
        else yield return new(L.Back,CloseFileAsync);
        foreach(var action in base.Actions())yield return action;
    }
}
