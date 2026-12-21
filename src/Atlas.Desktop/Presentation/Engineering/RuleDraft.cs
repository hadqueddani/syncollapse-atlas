using System.Collections.ObjectModel;
using Atlas.Engineering;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed partial class RuleDraft:ObservableObject
{
    readonly AutomationRule original;
    public EngineeringLanguage E {get;}
    public string Id=>original.Id;
    internal Action? OnEdit {get;set;}
    internal void RefreshSummary()=>OnEdit?.Invoke();
    [ObservableProperty] string name;
    [ObservableProperty] string priority;
    [ObservableProperty] bool enabled;
    [ObservableProperty,NotifyPropertyChangedFor(nameof(Scheduled)),NotifyPropertyChangedFor(nameof(Help))]
    Choice<AutomationEvent> trigger;
    [ObservableProperty,NotifyPropertyChangedFor(nameof(Calendar)),NotifyPropertyChangedFor(nameof(Weekly)),
        NotifyPropertyChangedFor(nameof(Monthly)),NotifyPropertyChangedFor(nameof(Idle)),NotifyPropertyChangedFor(nameof(Interval))]
    Choice<Cadence> frequency;
    public Choice<AutomationEvent>[] Triggers {get;}
    public Choice<Cadence>[] Frequencies {get;}
    public Choice<string>[] Zones {get;}
    public Choice<DayOfWeek>[] Days {get;}
    public Choice<MissedRun>[] Misses {get;}
    public Choice<Availability>[] Conditions {get;}
    [ObservableProperty] Choice<Availability> availability;
    [ObservableProperty] Choice<string> zone;
    [ObservableProperty] Choice<DayOfWeek> day;
    [ObservableProperty] Choice<MissedRun> miss;
    [ObservableProperty] string atTime;
    [ObservableProperty] string monthDay;
    [ObservableProperty] string intervalMin;
    [ObservableProperty] string idleMin;
    public bool Scheduled=>Trigger.Value==AutomationEvent.Schedule;
    public bool Calendar=>Frequency.Value is Cadence.Weekly or Cadence.Monthly or Cadence.Daily;
    public bool Weekly=>Frequency.Value==Cadence.Weekly;
    public bool Monthly=>Frequency.Value==Cadence.Monthly;
    public bool Interval=>Frequency.Value==Cadence.Interval;
    public bool Idle=>Frequency.Value==Cadence.Idle;
    public bool CatchUp=>Calendar || Interval;
    partial void OnFrequencyChanged(Choice<Cadence> value)=>OnPropertyChanged(nameof(CatchUp));
    public FormField[] Limits {get;}
    public RuleClause Root {get;}
    public RuleClause[] Clauses {get;private set;}=[];
    public ObservableCollection<RuleEffect> Then {get;}=[];
    public ObservableCollection<RuleEffect> Else {get;}=[];
    public bool IsImported=>original.Origin==RuleOrigin.Imported;
    public string Help=>Trigger.Value switch
    {
        AutomationEvent.Registered=>E.Message("registrationRule"),
        AutomationEvent.BeforeOptimization=>E.Message("preflightRule"),
        AutomationEvent.Schedule=>ScheduleHelp,
        AutomationEvent.Imported=>T("In Unity, turn on Automation → Report asset imports.","En Unity, activa Automation → Report asset imports."),
        AutomationEvent.BuildFinished=>T("In Unity, turn on Build → Record future builds.","En Unity, activa Build → Record future builds."),
        AutomationEvent.FileAdded or AutomationEvent.FileChanged or AutomationEvent.FileRemoved=>
            T("Watches Assets while Atlas is open. Metadata and temporary files are excluded.",
                "Vigila Assets con Atlas abierto. Se excluyen metadatos y temporales."),
        _=>T("Runs for this project while Atlas is open.","Se ejecuta para este proyecto mientras Atlas está abierto.")
    };
    string T(string en,string es)=>E.T(en,es);
    public string ScheduleHelp=>T("Atlas must be open. No background service. Idle and AC power require Windows.",
        "Atlas debe estar abierto. Sin servicio residente. Inactividad y corriente alterna requieren Windows.");
    public string RuleLabel=>T("Rule name","Nombre de regla");
    public string PriorityLabel=>T("Priority","Prioridad");
    public string PriorityHelp=>T("0–100. Higher priorities run first.","0–100. Primero se ejecutan las prioridades altas.");
    public string EnableLabel=>T("Enabled","Activa");
    public string WhenLabel=>T("WHEN","CUANDO");
    public string IfLabel=>T("IF","SI");
    public string ThenLabel=>T("THEN","ENTONCES");
    public string ElseLabel=>T("ELSE","SI NO");
    public string AddLabel=>T("Add action","Añadir acción");
    public string AvailabilityLabel=>T("Availability","Disponibilidad");
    public string ScheduleLabel=>T("Frequency","Frecuencia");
    public string ZoneLabel=>T("Time zone","Zona horaria");
    public string TimeLabel=>T("Time (HH:mm)","Hora (HH:mm)");
    public string DayLabel=>T("Weekday","Día semanal");
    public string MonthLabel=>T("Day (1–31)","Día (1–31)");
    public string IdleLabel=>T("Idle (min)","Inactividad (min)");
    public string IntervalLabel=>T("Every (min)","Cada (min)");
    public string MissLabel=>T("Missed runs","Omisiones");
    public string LimitsTitle=>T("Execution limits","Límites de ejecución");
    public string LimitsHelp=>T("Only repeatable analysis steps can retry after a temporary failure.",
        "Solo se reintentan análisis repetibles tras fallos temporales.");

    internal Choice<TValue>[] Pick<TValue>(IEnumerable<TValue>? items=null) where TValue:struct,Enum=>
        (items??Enum.GetValues<TValue>()).Select(v=>new Choice<TValue>(v,E.Name(v))).ToArray();

    public RuleDraft(AutomationRule rule,EngineeringLanguage language)
    {
        original=rule;
        E=language;
        name=RuleTemplates.Caption(rule,E.Spanish);
        enabled=rule.Enabled;
        priority=rule.Priority.ToString();
        Triggers=Pick<AutomationEvent>();
        trigger=Triggers.Single(x=>x.Value==rule.When);
        Conditions=Pick<Availability>();
        Availability=Conditions.Single(x=>x.Value==rule.Availability);
        var schedule=rule.Schedule??new RuleSchedule(Zone:TimeZoneInfo.Local.Id);
        Frequencies=Pick<Cadence>();
        frequency=Frequencies.Single(x=>x.Value==schedule.Frequency);
        Days=Pick<DayOfWeek>();Day=Days.Single(x=>x.Value==schedule.Weekday);
        Zones=RuleSchedule.AvailableZones.OrderBy(x=>x.BaseUtcOffset).ThenBy(x=>x.Id)
            .Select(x=>new Choice<string>(x.Id,x.DisplayName)).ToArray();
        Zone=Zones.FirstOrDefault(x=>x.Value==schedule.Zone)??Zones.First(x=>x.Value=="UTC");
        Misses=Pick<MissedRun>();Miss=Misses.Single(x=>x.Value==schedule.Missed);
        AtTime=$"{schedule.Hour:00}:{schedule.Minute:00}";
        MonthDay=schedule.Day.ToString();
        IntervalMin=schedule.IntervalMinutes.ToString();
        IdleMin=schedule.IdleMinutes.ToString();
        Limits=[
            new("cool",T("Cooldown (s)","Pausa (s)"),rule.CooldownSeconds,"0–604800"),
            new("retry",T("Retries","Reintentos"),rule.Retries,"0–5"),
            new("timeout",T("Timeout (s)","Tiempo máx. (s)"),rule.TimeoutSeconds,"1–86400")];
        var tree=rule.If.Group?rule.If:new RuleTest(RuleFact.All,Children:[rule.If]);
        Root=new(this,null,tree);
        RefreshTree();
        Then.CollectionChanged+=(_,_)=>Update(Then);
        Else.CollectionChanged+=(_,_)=>Update(Else);
        void Update(IEnumerable<RuleEffect> group)
        {
            foreach(var row in group)row.RefreshOrder();
            RefreshSummary();
        }
        foreach(var step in rule.Then)Then.Add(new(this,Then,step));
        foreach(var step in rule.Else??[])Else.Add(new(this,Else,step));
        PropertyChanged+=(_,_)=>RefreshSummary();
        foreach(var item in Limits)item.PropertyChanged+=(_,_)=>RefreshSummary();
    }

    internal void RefreshTree()
    {
        Clauses=Root.Flatten().ToArray();
        OnPropertyChanged(nameof(Clauses));
    }
    [RelayCommand] void AddThen(){if(Then.Count<12)Then.Add(new(this,Then,new(AutoAction.Notify)));}
    [RelayCommand] void AddElse(){if(Else.Count<12)Else.Add(new(this,Else,new(AutoAction.Log)));}

    static int Integer(string value,string error="invalidSchedule")=>int.TryParse(value,out int n)?n:throw new EngineeringException(error);
    RuleSchedule ReadSchedule()
    {
        TimeOnly time=new(9,0);
        if(Calendar && !TimeOnly.TryParseExact(AtTime.Trim(),["H:mm","HH:mm"],System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None,out time))throw new EngineeringException("invalidSchedule");
        return new(Frequency.Value,Zone.Value,time.Hour,time.Minute,Interval?Integer(IntervalMin):60,Day.Value,
            Monthly?Integer(MonthDay):1,Miss.Value,Idle?Integer(IdleMin):10);
    }

    public AutomationRule Read()=> (original with
    {
        Name=Name.Trim(),Enabled=Enabled,When=Trigger.Value,Priority=Integer(Priority,"invalidRule"),
        CooldownSeconds=Integer(Limits[0].Value,"invalidRule"),Retries=Integer(Limits[1].Value,"invalidRule"),
        TimeoutSeconds=Integer(Limits[2].Value,"invalidRule"),Availability=Availability.Value,
        Schedule=Scheduled?ReadSchedule():null,If=Root.Read(),Then=Then.Select(e=>e.Read()).ToArray(),
        Else=Else.Count==0?null:Else.Select(e=>e.Read()).ToArray()
    }).Validate();
}
