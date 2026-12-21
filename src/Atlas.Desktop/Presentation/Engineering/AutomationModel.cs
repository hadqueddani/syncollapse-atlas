using Atlas.Core;
using Atlas.Engineering;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed partial class AutomationModel:EngineeringPage
{
    public AutomationModel(ShellModel shell):base(shell)=>Shell.AutomationUpdated+=OnRuns;
    public override Area Area=>Area.Automation;
    public override string Title=>L.AutomationTitle;
    public RuleBook Rules {get;private set;}=new(new(),[]);
    public RuleDraft? Draft {get;private set;}
    public ScheduledRule? Selected {get;private set;}
    public RunHeader[] Runs {get;private set;}=[];
    RunHeader[] visible=[];
    public AutomationRequest[] Requests {get;private set;}=[];
    public AutomationRun[] Review {get;private set;}=[];
    public AutomationRun? Focus {get;private set;}
    public string[] Tabs {get;private set;}=[];
    public bool Editing=>Draft!=null && !Reading;
    public bool Reading=>Review.Length>0;
    public bool Browsing=>!Reading && !Editing;
    public bool Listing=>Browsing && tab!=3;
    public bool Catalog=>Listing && tab==0;
    public bool History=>Listing && tab==1;
    public bool Inbox=>Listing && tab==2;
    public bool Settings=>Browsing && tab==3;
    public bool HasRule=>Selected!=null;
    public bool HasHistory=>visible.Length>0;
    public bool CanRun=>Selected?.Rule is {Enabled:true} && !Rules.Policy.Paused;
    public string PausedLabel=>T("Paused","En pausa");
    public string PauseLabel=>Rules.Policy.Paused?T("Resume rules","Reanudar reglas"):T("Pause rules","Pausar reglas");
    public string PauseIcon=>Rules.Policy.Paused?"Play":"Stop";
    public string StatusLine=>T("Enabled","Activas")+"   "+
        Rules.Entries.Count(x=>x.Rule.Enabled)+" / "+Rules.Entries.Length+"    ·    "+
        T("Pending review","Por revisar")+"   "+Requests.Length+"    ·    "+T("Runs","Ejecuciones")+"   "+Runs.Length.ToString("N0");
    public string Footer=>tab switch
    {
        0=>T("Double-click to edit. Only reviewed, enabled rules can run.","Doble clic para editar. Solo se ejecutan reglas revisadas y activas."),
        1=>T("Select an entry to see conditions, actions and file paths.","Selecciona una ejecución para ver condiciones, acciones y rutas."),
        _=>T("Requests require manual review. Completing one only clears it from this list.",
            "Las solicitudes requieren revisión. Al completarlas solo se quitan de esta lista.")
    };
    public string NewLabel=>T("New rule","Nueva regla");
    public string EditLabel=>T("Edit rule","Editar regla");
    public string SaveLabel=>T("Save rule","Guardar regla");
    public string EnableLabel=>Selected?.Rule.Enabled==true?T("Disable rule","Desactivar regla"):T("Enable rule","Activar regla");
    public string DeleteLabel=>T("Delete rule","Eliminar regla");
    public string RunLabel=>T("Run now","Ejecutar ahora");
    public string DryLabel=>T("Dry run","Simular");
    public string ValidateLabel=>T("Validate","Validar");
    public bool HarborRules=>Demo && Catalog;
    public string HarborLabel=>T("Signal Harbor rules","Reglas de Signal Harbor");
    public string ImportRulesLabel=>T("Import disabled rules","Importar reglas inactivas");
    public string ShareLabel=>T("Export rules","Exportar reglas");
    public string StateLabel=>T("Status","Estado");
    public string RuleLabel=>T("Rule","Regla");
    public string NextLabel=>T("Next run","Próxima");
    public string LastLabel=>T("Last run","Última");
    public string EventLabel=>T("Trigger","Evento");
    public string RequestLabel=>T("Mark reviewed","Revisado");
    public string ResultsLabel=>T("Inspect execution","Inspeccionar ejecución");
    public string TimeLabel=>T("Time","Hora");
    public string ScheduleNote=>T("Scheduled rules run while Atlas is open, including other registered projects. Nothing runs when Atlas is closed.",
        "Atlas debe estar abierto. La programación incluye otros proyectos registrados y se detiene al cerrar Atlas.");
    public string PolicyLabel=>T("Output folder","Carpeta de salida");
    public string PolicyHint=>T("Choose a separate folder for verified backups, converted copies and masked HTML reports.",
        "Elige una carpeta independiente para respaldos verificados, copias convertidas e informes HTML protegidos.");
    public string DirectoryHint=>Rules.Policy.Output.Length>0?Rules.Policy.Output:T("No output folder","Sin carpeta de salida");
    public string TestTitle=>Reading && Review.All(x=>x.State==RuleState.Simulated)?T("Dry run","Simulación"):ResultsLabel;
    public string TestHint=>Reading && Review.All(x=>x.State==RuleState.Simulated)?
        T("Preview only. Actions were not executed.","Vista previa. No se ejecutaron acciones."):Focus?.Reason==""?ResultsLabel:E.Message(Focus?.Reason??"");
    public string[] ScopeOptions=>[T("All rules","Todas las reglas"),T("Enabled","Activas"),T("Disabled","Inactivas")];
    public Choice<int>[] Filters {get;private set;}=[];
    public FormField[] PolicyFields {get;private set;}=[];
    Choice<int>? filter;
    public Choice<int>? Filter
    {
        get=>filter;
        set{if(value!=null && Filters.Contains(value) && SetProperty(ref filter,value))Schedule();}
    }
    int tab;
    public int Tab
    {
        get=>tab;
        set
        {
            if(value<0 || value>3 || value==tab || !Browsing || !Ready)return;
            tab=value;
            FindValue="";
            SetFilters();
            Changed();
            Schedule();
        }
    }
    string? selectId;

    protected override void Reset()
    {
        tab=0;Review=[];Focus=null;Selected=null;Draft=null;selectId=null;
        Rules=new(new(),[]);Runs=visible=[];Requests=[];Metrics=[];
    }
    protected override async Task LoadAsync(bool switched,CancellationToken ct)
    {
        Tabs=[T("Rules","Reglas"),T("History","Historial"),T("Review","Revisión"),T("Limits","Límites")];
        await Reload(ct,true);
    }
    async Task Reload(CancellationToken ct,bool setup=false)
    {
        var id=ProjectId;var store=Hub.Store;bool spanish=L.Spanish;
        var data=await Task.Run(()=>
        {
            var book=store.Rules(id,true,spanish);
            return (book,rows:store.Runs(id,ct,book.Policy.History),requests:store.Requests(id,ct));
        },ct);
        ct.ThrowIfCancellationRequested();
        if(!Here || ProjectId!=id)return;
        Rules=data.book;
        Runs=data.rows;
        Requests=data.requests;
        if(setup || PolicyFields.Length==0)MakeSettings();
        SetFilters();
        Changed();
        if(Browsing)await Refilter(ct);
    }
    void SetFilters()
    {
        string[] options=tab switch
        {
            0=>ScopeOptions,
            1=>[L.All,..Enum.GetValues<RuleState>().Select(x=>E.Name(x))],
            2=>[L.All,E.Name(AutoAction.Review),E.Name(AutoAction.OptimizeRequest),E.Name(AutoAction.Recommend)],
            _=>[]
        };
        int index=filter!=null && filter.Value<options.Length && options[filter.Value]==filter.Label?filter.Value:0;
        Filters=options.Select((s,i)=>new Choice<int>(i,s)).ToArray();
        filter=Filters.ElementAtOrDefault(index);
    }

    void MakeSettings()
    {
        var p=Rules.Policy;
        PolicyFields=[
            new("delay",T("Debounce (ms)","Agrupación (ms)"),p.DebounceMs,"100–60000"),
            new("batch",T("Files per event","Archivos por evento"),p.Batch,"1–128"),
            new("rate",T("Runs per minute","Ejecuciones por minuto"),p.PerMinute,"1–600"),
            new("chain",T("Chain depth","Profundidad de cadena"),p.Depth,"1–8"),
            new("limit",T("Retained executions","Ejecuciones guardadas"),p.History,"10–50000"),
            new("bytes",T("Log size (MiB)","Historial (MiB)"),p.HistoryMiB,"8–4096"),
            new("queue",T("Queue limit","Límite de cola"),p.QueueLimit,"10–20000"),
            new("poll",T("Unity polling (s)","Consulta a Unity (s)"),p.PollSeconds,"2–900")];
    }

    void OnRuns(long id)
    {
        if(Here && ProjectId==id && !Loading && Browsing && !Settings)_=Safe(()=>Reload(VisibleToken));
    }
    public override void Dispose()
    {
        Shell.AutomationUpdated-=OnRuns;
        base.Dispose();
    }
    public override IEnumerable<ActionItem> Actions()
    {
        if(!Here)yield break;
        if(Browsing)
        {
            yield return new(NewLabel,NewAsync);
            yield return new(ImportRulesLabel,ImportRulesAsync);
            if(HarborRules)yield return new(HarborLabel,LoadHarborAsync);
            yield return new(PauseLabel,PauseAsync);
            if(History && HasHistory)yield return new(ExportTitle,ReportAsync);
        }
        if(Editing || Catalog && HasRule)yield return new(DryLabel,SimulateAsync);
    }
}
