using Atlas.Engineering;
using Atlas.Infrastructure;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed partial class AutomationModel
{
    Choice<AutomationRun>? viewed;
    public Choice<AutomationRun>[] Outcomes {get;private set;}=[];
    public Choice<AutomationRun>? Viewed
    {
        get=>viewed;
        set
        {
            if(value==null || !Reading || !Outcomes.Contains(value) || !SetProperty(ref viewed,value))return;
            ShowAudit(value.Value);
        }
    }
    public bool Several=>Outcomes.Length>1;
    Task InspectRuns(AutomationRun[] data,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Review=data;
        Outcomes=data.Select(r=>new Choice<AutomationRun>(r,r.Name+"  ·  "+E.Name(r.State)+
            (r.Reason.Length>0?"  ·  "+E.Message(r.Reason):""))).ToArray();
        viewed=Outcomes.First();
        ShowAudit(data[0]);
        return Task.CompletedTask;
    }
    void ShowAudit(AutomationRun record)
    {
        Focus=record;
        List<AuditLine> details=[new(record)];
        foreach(var action in record.Actions)details.Add(new(record,Action:action));
        foreach(var decision in record.Decisions)
        {
            details.Add(new(record,decision));
            foreach(var test in decision.Tests)details.Add(new(record,decision,test));
        }
        Table.Set(L,T("Conditions and actions","Condiciones y acciones"),T("Observed","Observado"),T("Result","Resultado"),
            L.Files,details,AuditRow);
        Changed();
    }
    EvidenceRow AuditRow(AuditLine line)
    {
        if(line.Action is {} a)
            return new(line,ActionTitle(a.Step),a.Reason.Length>0?E.Message(a.Reason):string.Join(", ",a.Step.Permissions.Select(p=>E.Name(p))),
                a.Result,E.Name(a.State),a.Paths.Length.ToString(),a.Reason==""?"Play":"Warning");
        if(line.Check is {} c)
            return new(line,new string(' ',c.Level*3)+TestName(c.Field,c.Operator,c.Expected,c.Not),"",
                E.FactValue(c.Field,c.Actual),E.Name(c.Result),"",c.Result==Decision.Matched?"Check":"Info");
        if(line.Decision is {} d)
            return new(line,d.Path.Length>0?Name(d.Path):Shell.DisplayName,d.Path,"",E.Name(d.Result),"",
                d.Path==""?"Projects":FileIcon(d.Path),group:true);
        var r=line.Owner;
        return new(line,r.Name,E.Name(r.Event),r.Enabled?State(true):State(false),E.Name(r.State),r.Files.ToString(),ToolIcon,group:true);
    }

    void InspectLine(AuditLine line)
    {
        var r=line.Owner;
        List<string> notes=[];
        List<DetailField> fields=[new(StateLabel,E.Name(r.State)),new(TimeLabel,E.Time(r.Utc))];
        List<PageButton> links=[];
        string title=r.Name;
        if(line.Action is {} a)
        {
            title=ActionTitle(a.Step);
            fields=[new(StateLabel,E.Name(a.State)),new(T("Attempts","Intentos"),a.Attempts.ToString()),
                new(T("Duration","Duración"),E.Duration(a.ElapsedMs))];
            notes.Add(E.Message(a.Reason));
            notes.Add(a.Result);notes.Add(a.Output);
            if(a.Output!="")links.Add(Link(L.Folder,"Folder",()=>
            {
                var path=Directory.Exists(a.Output)?a.Output:Path.GetDirectoryName(SafeFileSystem.ExistingFile(a.Output))!;
                Shell.Native.ShowFolder(path);return Task.CompletedTask;
            }));
            notes.AddRange(a.Paths);
            if(a.Paths.Length==1)links.AddRange(FileLinks(a.Paths[0]));
        }
        else if(line.Decision is {} d)
        {
            title=d.Path==""?Shell.DisplayName:Name(d.Path);
            notes.Add(d.Path);
            fields=[new(T("Result","Resultado"),E.Name(d.Result))];
            if(line.Check is {} c)
            {
                fields.Add(new(TestName(c.Field,c.Operator,c.Expected,c.Not),E.Name(c.Result)));
                fields.Add(new(T("Observed","Observado"),E.FactValue(c.Field,c.Actual)));
                if(c.Result==Decision.Unknown)notes.Add(E.Message("missingFact"));
            }
            notes.AddRange(d.Steps.Select(ActionTitle));
            links.AddRange(FileLinks(d.Path));
        }
        else
        {
            fields.Add(new(EventLabel,E.Name(r.Event)));fields.Add(new("ID",r.Id));
            fields.Add(new(T("Duration","Duración"),E.Duration(r.ElapsedMs)));
            if(r.Reason!="")notes.Add(E.Message(r.Reason));
            if(!r.Enabled)notes.Add(E.Message("disabled"));
            notes.AddRange(r.Permissions.Select(x=>"•   "+E.Name(x)));
            notes.AddRange(r.Actions.Select(a=>ActionTitle(a.Step)+"  ·  "+(a.Reason==""?E.Name(a.State):E.Message(a.Reason))));
        }
        Inspect(title,r.Name,ToolIcon,TestTitle,fields,notes,links);
    }
}
