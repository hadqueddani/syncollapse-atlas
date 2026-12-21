using Atlas.Core;
using Atlas.Engineering;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed partial class AutomationModel
{
    sealed record AuditLine(AutomationRun Owner,RuleDecision? Decision=null,ConditionRecord? Check=null,ActionLog? Action=null);
    string State(bool enabled)=>enabled?T("Enabled","Activa"):T("Disabled","Inactiva");
    string Next(ScheduledRule entry,bool shortDate=false)
    {
        if(!entry.Rule.Enabled)return "—";
        if(entry.Rule.Schedule is not {} s)return T("On event","Por evento");
        if(s.Frequency is Cadence.Idle or Cadence.Startup)return E.Name(s.Frequency);
        return shortDate?new DateTime(entry.Due,DateTimeKind.Utc).ToLocalTime().ToString("dd MMM HH:mm",E.Culture):E.Time(entry.Due);
    }
    string ActionTitle(RuleStep step)
    {
        string value=step.Action==AutoAction.Report && Enum.TryParse<AutoReport>(step.Parameter,out var title)?
            E.Name(title):step.Parameter;
        return E.Name(step.Action)+(value!=""?"   ·   "+value:"");
    }
    string TestName(RuleFact fact,TestOp op,string expected,bool not)=>(not?T("NOT ","NO "):"")+E.Name(fact)+
        (fact is RuleFact.All or RuleFact.Any?"":"   "+E.Name(op)+"   "+E.FactValue(fact,expected));
    IEnumerable<string> TestLines(RuleTest condition,int depth=0)
    {
        yield return new string(' ',depth*4)+TestName(condition.Field,condition.Operator,condition.Value,condition.Not);
        foreach(var child in condition.Children??[])
            foreach(var row in TestLines(child,depth+1))yield return row;
    }
    IEnumerable<DetailField> Description(AutomationRule r)
    {
        yield return new(EventLabel,E.Name(r.When));
        yield return new(T("Priority","Prioridad"),r.Priority.ToString());
        yield return new(StateLabel,State(r.Enabled),r.Enabled);
        yield return new(T("Source","Origen"),E.Name(r.Origin));
        yield return new(T("Availability","Disponibilidad"),E.Name(r.Availability));
        if(r.Schedule is {} s)
        {
            yield return new(T("Frequency","Frecuencia"),E.Name(s.Frequency));
            yield return new(T("Zone","Zona"),s.Zone);
        }
        yield return new(T("Cooldown","Pausa"),r.CooldownSeconds+" s");
        yield return new(T("Timeout","Límite"),r.TimeoutSeconds+" s");
        yield return new(T("Retries","Reintentos"),r.Retries.ToString());
    }
    string RequestTitle(AutomationRequest request)=>request.Action==AutoAction.Recommend &&
        Enum.TryParse<Rule>(request.Note,out var rule)?E.Name(rule):request.Note;

    protected override async Task Refilter(CancellationToken ct)
    {
        if(!Here || !Browsing)return;
        var needle=FindValue.Trim();
        int mode=filter?.Value??0;
        bool Has(string key)=>Matches(key,needle);
        Selected=null;
        switch(tab)
        {
            case 0:
                var entries=Rules.Entries.Where(x=>(mode==0 || x.Rule.Enabled==(mode==1)) &&
                    (Has(RuleTemplates.Caption(x.Rule,L.Spanish)) || Has(E.Name(x.Rule.When)) || x.Rule.Actions.Any(step=>Has(ActionTitle(step)))))
                    .OrderByDescending(x=>x.Rule.Enabled).ThenByDescending(x=>x.Rule.Priority).ThenBy(x=>x.Rule.Name).ToArray();
                Table.Set(L,RuleLabel,StateLabel,T("Priority","Prioridad"),NextLabel,entries,x=>
                    new(x,RuleTemplates.Caption(x.Rule,L.Spanish),E.Name(x.Rule.When),State(x.Rule.Enabled),x.Rule.Priority.ToString(),Next(x,true),
                        x.Rule.Enabled?"Play":"Automation"),Array.FindIndex(entries,x=>x.Rule.Id==selectId),
                    T("Create a rule or change your filter.","Crea una regla o cambia el filtro."));
                break;
            case 1:
                var source=Runs;
                var result=await Task.Run(()=>source.Where(x=>(mode==0 || (int)x.State==mode-1) &&
                    (Has(x.Name) || Has(x.Id) || Has(E.Name(x.Event)) || Has(E.Message(x.Reason)))).ToArray(),ct);
                ct.ThrowIfCancellationRequested();
                if(tab!=1 || !Here)return;
                visible=result;
                Table.Set(L,RuleLabel,StateLabel,L.Files,T("Duration","Duración"),result,x=>new(x,x.Name,
                    E.Time(x.Utc)+"   ·   "+E.Name(x.Event),E.Name(x.State),x.Files.ToString("N0"),E.Duration(x.ElapsedMs),
                    x.State is RuleState.Completed?"Check":x.State==RuleState.Skipped?"History":"Warning"),
                    emptyLabel:T("Executed rules appear here. Dry runs leave no entries.","Aquí aparecen las ejecuciones. Las simulaciones no se guardan."));
                break;
            case 2:
                AutoAction[] groups=[AutoAction.Review,AutoAction.OptimizeRequest,AutoAction.Recommend];
                var requests=Requests.Where(x=>(mode==0 || x.Action==groups[mode-1]) && (Has(x.Path) || Has(RequestTitle(x)))).ToArray();
                Table.Set(L,T("Review queue","Por revisar"),L.Actions,T("Date","Fecha"),TimeLabel,requests,x=>
                {
                    var date=new DateTime(x.Utc,DateTimeKind.Utc).ToLocalTime();
                    return new(x,x.Path==""?Shell.DisplayName:Name(x.Path),RequestTitle(x),E.Name(x.Action),
                        date.ToString("dd MMM",E.Culture),date.ToString("HH:mm"),x.Path==""?"Projects":FileIcon(x.Path));
                },emptyLabel:T("No pending requests. Add a review action to collect files here.",
                    "Sin solicitudes. Añade una acción de revisión para reunir archivos aquí."));
                break;
            default:
                Table.Reset();
                Inspect(LimitsTitle,Shell.DisplayName,"Settings",Title,[new(PolicyLabel,DirectoryHint)],[ScheduleNote,PolicyHint]);
                break;
        }
        Changed();
    }

    protected override void Select(EvidenceRow? row)
    {
        switch(row?.Data)
        {
            case ScheduledRule entry:
                Selected=entry;
                var rule=entry.Rule;
                selectId=rule.Id;
                Inspect(RuleTemplates.Caption(rule,L.Spanish),E.Name(rule.Origin),ToolIcon,RuleLabel,
                    new DetailField[]{new(LastLabel,E.Time(entry.Last)),new(NextLabel,Next(entry))}.Concat(Description(rule)),
                    RuleLines(rule),RuleLinks());
                foreach(var key in new[]{nameof(HasRule),nameof(CanRun),nameof(EnableLabel)})OnPropertyChanged(key);
                break;
            case RunHeader h:
                Inspect(h.Name,E.Time(h.Utc),"History",Title,
                    [new(StateLabel,E.Name(h.State)),new(EventLabel,E.Name(h.Event)),new(L.Files,h.Files.ToString()),
                        new("ID",h.Id),new(T("Duration","Duración"),E.Duration(h.ElapsedMs))],[E.Message(h.Reason)],
                    [Link(ResultsLabel,"List",()=>ViewRun(h.Id),true)]);
                break;
            case AutomationRequest request:
                Inspect(request.Path==""?Shell.DisplayName:Name(request.Path),request.Path,"Queue",E.Name(request.Action),
                    [new(TimeLabel,E.Time(request.Utc)),new(RuleLabel,Runs.FirstOrDefault(x=>x.Id==request.Run)?.Name??"—")],
                    [RequestTitle(request)],RequestLinks(request));
                break;
            case AuditLine line:InspectLine(line);break;
            default:Inspect(Title,"",ToolIcon,Title,[],[Footer,ScheduleNote]);break;
        }
    }

    IEnumerable<PageButton> RuleLinks()
    {
        yield return Link(EditLabel,"Settings",EditAsync,true);
        yield return Link(DryLabel,"Scan",SimulateAsync);
        yield return Link(EnableLabel,Selected!.Rule.Enabled?"Stop":"Play",ToggleAsync);
        if(CanRun)yield return Link(RunLabel,"Play",RunNowAsync);
        yield return Link(L.Duplicate,"Copy",DuplicateAsync);
        yield return Link(DeleteLabel,"Close",DeleteAsync);
    }
    IEnumerable<PageButton> RequestLinks(AutomationRequest request)
    {
        yield return Link(RequestLabel,"Check",()=>Acknowledge(request),true);
        if(request.Action is AutoAction.Recommend or AutoAction.OptimizeRequest)
            yield return Link(L.SmartTool,"Smart",()=>Shell.NavigateAsync(Area.Smart));
        if(Runs.Any(x=>x.Id==request.Run))yield return Link(ResultsLabel,"History",()=>ViewRun(request.Run));
        foreach(var link in FileLinks(request.Path))yield return link;
    }
    Task Acknowledge(AutomationRequest item)=>Run(RequestLabel,async ct=>
    {
        if(!Here || item.Project!=ProjectId || !await Ui.Confirm(RequestLabel,Footer+"\n"+item.Path,RequestLabel))return;
        await Task.Run(()=>Hub.Store.Acknowledge(item),ct);
        await Reload(ct);
    });
    protected override Task Activate(EvidenceRow row)=>row.Data switch
    {
        ScheduledRule=>EditAsync(),
        RunHeader h=>ViewRun(h.Id),
        AutomationRequest request when AssetRules.IsAsset(request.Path)=>At(request.Path,false),
        AuditLine line when line.Decision is {Path.Length:>0} d && AssetRules.IsAsset(d.Path)=>At(d.Path,false),
        _=>base.Activate(row)
    };

    Task ViewRun(string id)=>Run(ResultsLabel,async ct=>
    {
        long project=ProjectId;
        var detail=await Task.Run(()=>Hub.Store.RunDetail(project,id),ct);
        if(Here && project==ProjectId)await InspectRuns([detail],ct);
    });

    protected override Func<ReportOptions,EngineeringBook>? Book()
    {
        if(!History || visible.Length==0)return null;
        var rows=visible;var id=ProjectId;var store=Hub.Store;
        return options=>EngineeringBook.Automations(options,rows,key=>store.RunDetail(id,key));
    }
}
