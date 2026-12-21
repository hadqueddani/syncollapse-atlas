using Atlas.Core;
using Atlas.Engineering;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed record FramePreferences(long Id=0,int Channels=127,FrameBudget? Budget=null,SessionLimits? Retention=null);
public sealed record TraceChoice(int Key,string Title,bool Enabled);

public sealed partial class PerformanceModel(ShellModel shell,PerformanceSessions sessions):EngineeringPage(shell)
{
    (Capture Item,int Index)? requested;
    public void Request(Capture capture,int index=0)=>requested=(capture,index);
    public override Area Area=>Area.Performance;
    public override string Title=>L.PerformanceTitle;
    internal const string SettingsKey="frame-tools.v1";
    FramePreferences options=new();
    public FrameBudget Budget=>options.Budget??new();
    public SessionLimits Retention=>options.Retention??new();
    public FrameSeries? Series {get;private set;}
    public FrameGraph? Plot {get;private set;}
    public FrameSpan Range {get;private set;}
    public FrameSpan Window {get;private set;}
    public FrameSummary? Summary {get;private set;}
    public PerformanceFinding[] Findings {get;private set;}=[];
    public PerformanceComparison[] Comparisons {get;private set;}=[];
    FrameSummary? pinned;
    public CaptureChoice[] Captures {get;private set;}=[];
    int tab,at;
    int? selectionAnchor;
    bool projecting;
    CancellationTokenSource? monitor,canvas;
    public LiveReading? Stream {get;private set;}
    protected override Capture? Raw=>Series?.Capture;
    public bool Connected=>monitor!=null;
    public bool Recorded=>Series!=null;
    public bool Intro=>!Recorded && !Connected && !Targets && !Loading;
    public bool Timeline=>Recorded && tab==0 && !Connected;
    public bool Tabular=>Recorded && tab is >=1 and <=4 && !Connected;
    public bool CompareMode=>Recorded && tab==4 && !Connected;
    public bool Targets=>tab==5 && !Connected;
    public bool CanReview=>Recorded && !Connected;
    public bool CanPick=>!projecting && Ready;
    public bool HasPeaks=>Summary?.Peaks.Length>0;
    public bool HasPin=>pinned!=null;
    public int SelectedFrame=>at;
    public TraceChoice[] Channels {get;private set;}=[];
    public FormField[] BudgetFields {get;private set;}=[];
    public string[] Tabs {get;private set;}=[];
    string[] Labels()=>[T("Timeline","Cronología"),T("Counters","Contadores"),T("Signals","Señales"),T("Events","Eventos"),
        T("Compare","Comparar"),T("Targets","Límites")];
    public int Tab
    {
        get=>tab;
        set
        {
            if(value is <0 or >5 || value==tab || Connected || !Ready)return;
            tab=value;FindValue="";
            if(Targets)EditBudget();
            Schedule();
            Changed();
        }
    }
    public CaptureChoice? Selected
    {
        get=>Captures.SingleOrDefault(c=>c.Id==Series?.Capture.Id);
        set
        {
            if(!CanPick || Shell.Busy || !Here || value?.Value is not {} c || c.Id==Series?.Capture.Id)return;
            _=Run(Title,ct=>Open(c,ct));
        }
    }

    public string RangeText=>Series is not {} f?"":$"{f.SecondsAt(Range.Start):0.###} – {f.SecondsAt(Range.End):0.###} s   ·   {Range.Count:N0} "+
        T("frames","fotogramas");
    public string CursorText=>Series is not {} f?"":$"#{f[at,FrameMetric.Frame]}    {f.SecondsAt(at):0.###} s   ·   {f.SceneAt(at)}";
    public string ToolHint=>T("Click a frame or drag to select. Scroll to zoom, right-drag to pan. Use arrows, Shift and 0.",
        "Haz clic o arrastra para seleccionar. Usa la rueda para ampliar y el botón derecho para desplazar. Teclas de flecha, Mayús y 0.");
    public string IntroTitle=>T("Record a Play Mode or development session","Graba una sesión en Play Mode o desarrollo");
    public string IntroHelp=>T(
        "In Unity, open Tools → SYNCOLLAPSE Atlas → Performance → Record frames. Start Play Mode and connect here. You can also import a completed JSON or launch a development player with -atlas-performance 60.",
        "En Unity, abre Tools → SYNCOLLAPSE Atlas → Performance → Record frames. Inicia Play Mode y conecta aquí. También puedes importar un JSON completo o ejecutar el reproductor de desarrollo con -atlas-performance 60.");
    public string LiveLabel=>Connected?T("Disconnect","Desconectar"):T("Connect","Conectar");
    public string ApplyLabel=>T("Apply targets","Aplicar límites");
    public string PruneLabel=>T("Review retention","Revisar retención");
    public string CompareLabel=>T("Add reference","Añadir referencia");
    public string PinLabel=>HasPin?T("Compare to A","Comparar con A"):T("Pin as A","Fijar como A");
    public string PeakLabel=>T("Next peak","Siguiente pico");
    public string ZoomLabel=>T("Fit selection","Ajustar selección");
    public string ResetLabel=>T("Full session","Sesión completa");
    public string TargetHint=>T("Choose a rate or enter a custom FPS. Blank limits are disabled. Retention affects only local imports and requires review.",
        "Elige una frecuencia o escribe los FPS. Los límites vacíos quedan desactivados. La retención solo afecta a importaciones locales y requiere revisión.");
    public IReadOnlyList<int> Rates=>FrameBudget.Rates;
    public string BusyText=>Loading || projecting?T("Reading frames…","Leyendo fotogramas…"):"";
    public string Accuracy=>Series?.Device.Timing=="Latest"?T("GPU and timing data can lag by four frames.","Los tiempos y la GPU pueden llegar cuatro fotogramas tarde."):
        T("Missing counters are shown as —.","Los contadores ausentes se indican con —.");
    public string LiveState=>(Stream?.State switch
    {
        ConnectionState.Receiving=>T("Receiving frames","Recibiendo fotogramas"),
        ConnectionState.Disconnected=>T("Signal interrupted · retrying","Señal interrumpida · reconectando"),
        ConnectionState.Finalized=>T("Saving session","Guardando sesión"),
        _=>T("Waiting for Unity","Esperando a Unity")
    })+"    "+(Stream?.Session.Length>7?Stream.Session[..8]:"");
    public PlotPoint[] LivePlot {get;private set;}=[];
    public Metric[] LiveMetrics {get;private set;}=[];
    public string LiveEvents=>string.Join(Environment.NewLine,Stream?.Markers.Where(e=>e.Type!=PerformanceEventType.Resident)
        .TakeLast(5).Select(e=>$"#{e.Index}   {e.Detail}")??[]);

    protected override void Reset()
    {
        Stop(ref monitor);Stop(ref canvas);
        Series=null;Summary=null;Plot=null;Stream=null;pinned=null;
        Comparisons=[];Findings=[];Captures=[];Channels=[];Metrics=[];LiveMetrics=[];LivePlot=[];BudgetFields=[];
        tab=at=0;projecting=false;selectionAnchor=null;
    }
    public override void Leave()
    {
        Stop(ref monitor);Stop(ref canvas);base.Leave();
        // Keep only small persisted selections between workspaces.
        ClearAnalysis();
    }
    public override void Dispose(){Stop(ref monitor);Stop(ref canvas);base.Dispose();}

    protected override async Task LoadAsync(bool switched,CancellationToken ct)
    {
        var id=ProjectId;
        Tabs=Labels();
        var value=await Task.Run(()=>Hub.Store.Preference(id,SettingsKey,new FramePreferences()),ct);
        ct.ThrowIfCancellationRequested();
        try{value.Budget?.Validate();value.Retention?.Validate();}
        catch(EngineeringException){value=new();}
        options=value with {Channels=value.Channels is >0 and <=127?value.Channels:127};
        await Reload(ct);
        var pending=requested;
        requested=null;
        long desired=pending?.Item.Id??options.Id;
        var chosen=Captures.FirstOrDefault(x=>x.Id==desired);
        if(chosen==null && desired!=0)
        {
            var prior=await Task.Run(()=>Hub.Store.FindCapture(id,EvidenceKind.Performance,desired),ct);
            ct.ThrowIfCancellationRequested();
            if(prior!=null)
            {
                chosen=CaptureChoice.Of(prior,L);
                Captures=[chosen,..Captures];
            }
        }
        if(pending is {} requestedFrame && (requestedFrame.Item.Project!=id || chosen?.Value?.Digest!=requestedFrame.Item.Digest))
            throw new EngineeringException("stale");
        chosen??=Captures.FirstOrDefault();
        if(chosen?.Value is {} capture)
        {
            await Open(capture,ct);
            if(pending is {} target && capture.Id==target.Item.Id && Series!=null)
            {
                at=Math.Clamp(target.Index,0,Series.Count-1);
                await ProjectAsync(ct);
            }
        }
        else
        {
            Inspect(Title,"","Performance",L.Inspector,[],[IntroHelp]);
            EditBudget();
            Changed();
        }
    }

    async Task Reload(CancellationToken ct)
    {
        var id=ProjectId;
        var items=await Task.Run(()=>Hub.Store.History(id,EvidenceKind.Performance),ct);
        ct.ThrowIfCancellationRequested();
        if(Here)Captures=Choices(items);
    }

    async Task Save(FramePreferences data,CancellationToken ct)
    {
        var id=ProjectId;
        await Task.Run(()=>Hub.Store.SavePreference(id,SettingsKey,data),ct);
        ct.ThrowIfCancellationRequested();
        if(Here && id==ProjectId)options=data;
    }

    async Task Open(Capture capture,CancellationToken ct)
    {
        var loaded=await sessions.LoadAsync(capture,ct);
        ct.ThrowIfCancellationRequested();
        if(!Here || capture.Project!=ProjectId)return;
        await Save(options with {Id=capture.Id},ct);
        if(!Here || capture.Project!=ProjectId)return;
        Series=loaded;Stream=null;Summary=null;Plot=null;
        Window=Range=FrameSpan.All(loaded);at=0;tab=0;selectionAnchor=null;
        Comparisons=[];pinned=null;
        await ProjectAsync(ct);
    }

    async Task ProjectAsync(CancellationToken ct)
    {
        if(Series is not {} series)return;
        Stop(ref canvas);
        var task=canvas=CancellationTokenSource.CreateLinkedTokenSource(ct,VisibleToken);
        var token=task.Token;
        var selected=Range;
        var view=Window;
        var budget=Budget;
        var words=E;
        var mask=options.Channels;
        var last=Summary;
        projecting=true;Changed();
        try
        {
            var (m,signals,plot)=await Task.Run(()=>
            {
                var m=last!=null && last.Span==selected?last:PerformanceStatistics.Measure(series,selected,budget,token);
                var signals=Bottlenecks.Analyze(series,m,budget,token);
                return (m,signals,FrameGraph.Make(series,view,mask,words,budget,m.Peaks,token));
            },token);
            token.ThrowIfCancellationRequested();
            if(!Here || Series!=series || task!=canvas)return;
            Summary=m;Findings=signals;Plot=plot;
            Channels=FrameGraph.Titles(E).Select((s,i)=>new TraceChoice(i,s,(mask&(1<<i))!=0)).ToArray();
            Metrics=[
                new(T("Mean FPS","FPS medios"),Number(m.AverageFps)),
                new(T("1% low","1% bajo"),Number(m.Low1),T("Minimum 500 frames","Mínimo 500 fotogramas")),
                new("P95",Number(m.P95," ms")),
                new(T("Over target","Sobre el límite"),E.Percent(m.OverPercent),$"{m.Over:N0} / {m.Span.Count:N0}"),
                new(T("Stutters","Tirones"),m.P50!=null?m.Stutters.ToString("N0"):"—")];
            await Refilter(token);
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested){}
        finally{if(canvas==task){Stop(ref canvas);projecting=false;Changed();}}
    }

    static string Number(double? value,string suffix="")=>value is double v?v.ToString("0.##")+suffix:"—";
    static string Delta(double? value,string suffix="")=>value is double v?v.ToString("+0.##;-0.##;0")+suffix:"—";

    [RelayCommand] public Task ImportAsync()=>Run(ImportTitle,async ct=>
    {
        if(Active is not {} project)return;
        var files=await Ui.Files(ImportTitle,["*.json"]);
        if(files.Length==0)return;
        Capture? end=null;
        foreach(var path in files)
        {
            end=await sessions.ImportAsync(project,path,ct,Shell.Progress());
            await AddedCapture(project,end,ct);
            if(!Here || project.Id!=ProjectId)return;
        }
        await Reload(ct);
        if(end!=null)await Open(end,ct);
    });

    [RelayCommand(AllowConcurrentExecutions=true)] public Task ConnectAsync()=>Safe(async()=>
    {
        if(Connected){Stop(ref monitor);Stream=null;Changed();return;}
        if(Active is not {} project || Shell.Busy)return;
        int? mode=await Ui.Choose(LiveLabel,[T("Editor · current project","Editor · proyecto actual"),
            T("Development player · select local recording folder","Reproductor de desarrollo · seleccionar carpeta local")]);
        if(mode==null)return;
        string? folder=mode==0?EngineeringWorkspace.Library(project):await Ui.Folder(LiveLabel);
        if(folder==null || !Here || ProjectId!=project.Id || Connected)return;
        await MonitorAsync(project,folder);
    });

    internal async Task MonitorAsync(Project project,string folder)
    {
        var source=monitor=CancellationTokenSource.CreateLinkedTokenSource(VisibleToken);
        var token=source.Token;
        LivePlot=[];LiveMetrics=[];Stream=null;tab=0;
        Inspect(Title,"","Performance",LiveLabel,[new(T("Local folder","Carpeta local"),folder)],[IntroHelp]);
        Changed();
        try
        {
            var link=await Task.Run(()=>new UnityTelemetry(folder),token);
            string? completed=null;
            await link.FollowAsync(r=>Dispatcher.UIThread.InvokeAsync(()=>
            {
                if(monitor!=source || !Here || project.Id!=ProjectId)return;
                Stream=r;
                var v=r.Latest;
                string Counter(FrameMetric m)=>v==null || v[(int)m]<0?"—":E.Counter(m,v[(int)m]);
                LiveMetrics=[new(T("Frames","Fotogramas"),r.Received.ToString("N0")),
                    new("FPS",v==null?"—":Number(1_000_000d/v[1])),new("CPU",Counter(FrameMetric.CpuUs)),
                    new("GPU",Counter(FrameMetric.GpuUs)),new(T("Memory","Memoria"),Counter(FrameMetric.Used))];
                LivePlot=r.Durations.TakeLast(300).Select((us,i)=>new PlotPoint(i.ToString(),us,i,E.Counter(FrameMetric.FrameUs,us))).ToArray();
                if(r.State==ConnectionState.Finalized)completed=r.CompletedPath;
                Changed();
            }).GetTask(),token);
            token.ThrowIfCancellationRequested();
            if(completed!=null && Here && project.Id==ProjectId)
            {
                var c=await sessions.ImportAsync(project,completed,token);
                await AddedCapture(project,c,token);
                await Reload(token);
                await Open(c,token);
            }
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested){}
        finally
        {
            if(monitor==source){Stop(ref monitor);Stream=null;if(Here)await Refilter(CancellationToken.None);Changed();}
        }
    }

    protected override Func<ReportOptions,EngineeringBook>? Book()
    {
        if(Series is not {} s || Summary is not {} m)return null;
        var b=Budget;
        var issues=Findings;
        var deltas=Comparisons;
        return o=>EngineeringBook.Performance(o,s,m,b,issues,deltas);
    }

    public override IEnumerable<ActionItem> Actions()
    {
        if(Active==null)yield break;
        foreach(var item in base.Actions())yield return item;
        yield return new(LiveLabel,ConnectAsync);
        if(!Connected)yield return new(ImportTitle,ImportAsync);
    }
}
