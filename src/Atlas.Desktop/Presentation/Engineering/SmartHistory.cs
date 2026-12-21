using Atlas.Core;
using Atlas.Engineering;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed partial class SmartModel
{
    sealed record HistoryItem(PlanStep Step,string Proposal,ChangeEvidence? Result,ChangeEvidence? Applied);
    string actionId="";
    ActionRecord? job;
    // Persist the choice, never the (potentially very large) comparison. A restore or a newer
    // receipt represents a different project state and must not inherit an old "after" value.
    sealed record BuildPair(long Utc,int EventCount,long Before,long After,string FirstHash,string SecondHash);
    static string ComparisonKey(ActionRecord record)=>"results."+record.Plan.Id;
    BuildDelta? verifiedBuild;
    async Task<BuildDelta?> RecallBuilds(ActionRecord? item,CancellationToken ct)
    {
        if(item?.AppliedResults is not {Length:>0} || !item.Plan.Editor)return null;
        var pair=await Task.Run(()=>Hub.Store.Preference<BuildPair?>(item.Plan.Project,ComparisonKey(item),null),ct);
        if(pair==null || pair.Utc!=item.Utc || pair.EventCount!=(item.Events?.Length??0) || pair.Before==pair.After)return null;
        Capture? FindCapture(long id,string hash)=>Hub.BuildHistory.FirstOrDefault(c=>c.Project==item.Plan.Project &&
            c.Id==id && c.Digest==hash && EngineeringWorkspace.IsPlayer(c));
        if(FindCapture(pair.Before,pair.FirstHash) is not {} a || FindCapture(pair.After,pair.SecondHash) is not {} b)return null;
        if(verifiedBuild is {} cached && cached.From==a && cached.To==b)return cached;
        return await ComparePair(a,b,ct);
    }
    bool events;
    public ActionRecord? Record=>job;
    public bool Events=>events;
    public bool Results=>!events;
    public bool HasAction=>History && job!=null;
    public bool NoAction=>History && job==null;
    public bool Awaiting=>HasAction && job!.State is ActionState.AwaitingEditor or ActionState.AwaitingUndo;
    public bool Restorable=>HasAction && (job!.Plan.Editor?job.State is ActionState.EditorApplied or ActionState.PartlyRestored:
        job.State is ActionState.Applied or ActionState.PartlyRestored or ActionState.NeedsReview or ActionState.Interrupted);
    public bool HasRecovery=>HasAction && job!.BackedUp>0;
    public bool EditorResult=>HasAction && job!.Plan.Editor && job.AppliedResults?.Length>0;
    public bool Rebuilt=>HasAction && verifiedBuild!=null;
    public string ResultHeading=>job==null?"":E.Name(job.State)+"  ·  "+E.ProfileLabel(job.Plan.Profile.Name);
    public Choice<ActionSummary>[] Journal {get;private set;}=[];
    public Choice<ActionSummary>? CurrentAction
    {
        get=>Journal.FirstOrDefault(i=>i.Value.Id==actionId);
        set
        {
            if(Ready && Here && Shell.Idle && value!=null && value.Value.Id!=actionId)
                _=SelectActionAsync(value.Value.Id);
        }
    }
    void ClearJournal(){actionId="";Journal=[];job=null;verifiedBuild=null;events=false;}
    async Task LoadJournal(CancellationToken ct)
    {
        var project=ProjectId;
        var e=E;
        var focus=actionId;
        var result=await Task.Run(()=>
        {
            var all=new List<Choice<ActionSummary>>();
            while(true)
            {
                ct.ThrowIfCancellationRequested();
                var slice=Hub.Store.HistoryOfActions(project,500,all.Count);
                all.AddRange(slice.Select(a=>new Choice<ActionSummary>(a,e.Time(a.Utc)+"   ·   "+e.Name(a.State)+"   ·   "+a.Id[..8])));
                if(slice.Count!=500)break;
            }
            var key=all.FirstOrDefault(a=>a.Value.Id==focus)?.Value.Id??all.FirstOrDefault()?.Value.Id;
            var selected=key==null?null:Hub.Store.Action(project,key);
            return (all,selected);
        },ct);
        var comparison=await RecallBuilds(result.selected,ct);
        ct.ThrowIfCancellationRequested();
        if(ProjectId!=project)return;
        Journal=result.all.ToArray();job=result.selected;actionId=job?.Plan.Id??"";
        verifiedBuild=comparison;
    }
    public Task SelectActionAsync(string id)=>Run(L.SmartHistory,async ct=>
    {
        if(!Journal.Any(x=>x.Value.Id==id))return;
        var project=ProjectId;
        var record=await Task.Run(()=>Hub.Store.Action(project,id),ct);
        var comparison=await RecallBuilds(record,ct);
        ct.ThrowIfCancellationRequested();
        if(!Here || ProjectId!=project)return;
        job=record;actionId=id;verifiedBuild=comparison;FindValue="";
        await Refilter(ct);
    });
    [RelayCommand] Task JournalModeAsync(string? value)
    {
        events=value=="events";FindValue="";
        return RefreshRows();
    }
    async Task HistoryRows(CancellationToken ct)
    {
        if(job is not {} action){InspectAction();return;}
        var key=Find.Trim();
        var e=E;
        var messages=new List<string>();
        if(action.Issue!="")messages.Add(e.Message(action.Issue));
        if(Awaiting)messages.Add(L.SmartEditorHint);
        else if(EditorResult && verifiedBuild==null)messages.Add(L.SmartUnknown);
        else if(action.State is ActionState.NeedsReview or ActionState.Interrupted)
            messages.Add(T("Inspect the recovery copy before continuing.","Revisa la copia de recuperación antes de continuar."));
        if(verifiedBuild is {} delta)
        {
            messages.Add($"{L.BuildTool} #{delta.From.Id} → #{delta.To.Id}  ·  {e.Delta(delta.OutputDelta)}");
            if(delta.From.Header.Synthetic || delta.To.Header.Synthetic)messages.Add(T("Synthetic","Sintético"));
            if(delta.To.Header.Utc<action.Utc)messages.Add(e.Message("predatesAction"));
            if(delta.Warnings.Length>0)messages.Add(e.Choices(delta.Warnings));
        }
        Message=string.Join("  ·  ",messages);
        long? native=0;int count=0;
        foreach(var r in action.AppliedResults??[])
            if(r.NativeBefore is long a && r.NativeAfter is long b){native=checked(native+a-b);count++;}
        Metrics=[new(L.Files,action.Plan.Steps.Length.ToString("N0")),new(L.SmartBackupSize,action.BackedUp>0?e.Size(action.BackedUp):"—"),
            action.Plan.Editor?new(L.MemNative+" Δ",e.Delta(count>0?-native:null),L.MemSessionCaveat):
                new(L.SmartExpected,e.Size(action.Plan.AuthorizedScope.Local)),
            action.Plan.Editor?new(L.EngOutput+" Δ",e.Delta(verifiedBuild?.OutputDelta),verifiedBuild==null?L.SmartUnknown:Message):
                new(L.SmartApplied,e.Size(action.ActualLocal),L.ReviewWarning)];
        if(events)
        {
            var changes=(action.Events??[]).Where(x=>Matches(e.Name(x.State),key) || Matches(x.RequestKey,key)).OrderByDescending(x=>x.Utc).ToArray();
            Table.Set(L,L.SmartEvents,"","",L.EngStatus,changes,a=>new(a,e.Time(a.Utc),e.Message(a.Issue),"","",e.Name(a.State),"History"));
            return;
        }
        var result=await Task.Run(()=>
        {
            var values=action.Results.ToDictionary(x=>x.Path);
            var initial=(action.AppliedResults??[]).ToDictionary(x=>x.Path);
            var picked=action.Plan.Selected.ToDictionary(x=>x.Id);
            return action.Plan.Steps.Where(s=>Matches(s.Path,key)).Select(s=>
            {
                ct.ThrowIfCancellationRequested();
                var proposal=string.Join(" → ",s.Recommendations.Select(id=>e.Proposed(picked[id])));
                return new HistoryItem(s,proposal,values.GetValueOrDefault(s.Path),initial.GetValueOrDefault(s.Path));
            }).ToArray();
        },ct);
        ct.ThrowIfCancellationRequested();
        Table.Set(L,L.Files,L.EngStatus,action.Plan.Editor?L.MemBefore:L.SmartExpected,
            action.Plan.Editor?L.MemAfter:L.SmartApplied,result,item=>
            {
                var r=item.Result;
                string state=r?.Reverted==true?e.Name(ActionState.Restored):e.Name(!action.Plan.Editor && r?.ActualLocal>0?ActionState.Applied:
                    action.Plan.Editor && r?.GuidIntact==true?ActionState.EditorApplied:action.State);
                return new(item,Name(item.Step.Path),item.Proposal,state,
                    action.Plan.Editor?e.Size(item.Applied?.NativeBefore):e.Size(item.Step.Estimate.Local),
                    action.Plan.Editor?e.Size(item.Applied?.NativeAfter):e.Size(r?.ActualLocal),FileIcon(item.Step.Path));
            });
    }
    [RelayCommand] void ShowAction(){InspectAction();Shell.ShowInspector=true;}
    void InspectAction()
    {
        if(job is not {} action)
        {
            Inspect(L.SmartHistory,"","History",Title,[],[L.SmartNew],[Go(L.Backups,Area.Backups)]);
            return;
        }
        List<DetailField> fields=[
            new(L.EngStatus,E.Name(action.State),true),new(L.SmartBackupSize,action.BackedUp>0?E.Size(action.BackedUp):"—"),
            new(L.SmartExpected,BenefitText(action.Plan.AuthorizedScope)),new(L.SmartApplied,E.Size(action.ActualLocal)),
            new("Git",GitLabel(action.Plan.Git)),new(L.MemPlatform,action.Plan.Platform.Name),
            new(L.SmartEventsTitle,action.Plan.Id),new(L.SmartSnapshot,E.Time(action.Plan.Created))];
        if(action.Plan.BuildId!=null)fields.Add(new(L.BuildTool,"#"+action.Plan.BuildId));
        if(action.Request!="")fields.Insert(0,new(L.SmartPending,action.Request));
        if(Awaiting)fields.Insert(1,new(T("Expires","Caduca"),E.Time(action.Expires)));
        if(verifiedBuild is {} delta)
        {
            fields.Insert(0,new(L.EngOutput,E.Size(delta.From.Header.OutputBytes)+" → "+E.Size(delta.To.Header.OutputBytes),true));
            fields.Insert(1,new(L.EngChange,E.Delta(delta.OutputDelta)+"   ·   "+E.Percent(delta.Percent)));
        }
        var notes=new List<string>{Message};
        if(verifiedBuild!=null)notes.Add(T("User-selected builds can include unrelated changes. Inspect configuration and contents before attributing differences.",
            "Las compilaciones elegidas pueden incluir cambios independientes. Revisa configuración y contenido antes de atribuir las diferencias."));
        if(action.Plan.Editor)notes.Add(L.MemSessionCaveat);
        else notes.Add(L.ReviewWarning);
        Inspect(E.ProfileLabel(action.Plan.Profile.Name),E.Time(action.Utc),"History",L.SmartResult,fields,notes,
            [Go(L.BuildTool,Area.Builds),Go(L.MemoryTool,Area.Memory),Go(L.Backups,Area.Backups)]);
    }
    void InspectEvent(ActionEvent item)
    {
        Inspect(E.Name(item.State),E.Time(item.Utc),"History",L.SmartEvents,
            [new("ID",job!.Plan.Id),new(L.SmartPending,item.RequestKey==""?"—":item.RequestKey)],[E.Message(item.Issue)]);
    }
    void InspectResult(HistoryItem item)
    {
        var action=job!;
        var step=item.Step;
        var r=item.Result;
        List<DetailField> fields=[new(L.SmartNext,item.Proposal,true),new(L.SmartExpected,BenefitText(step.Estimate)),
            new(L.SmartBackupSize,action.BackedUp>0?E.Size(step.Signature?.Size+step.Signature?.MetaSize):"—")];
        var notes=new List<string>();
        var links=new List<PageButton>();
        if(Restorable && r?.Reverted!=true)links.Add(Link(L.SmartApplyOne,"Refresh",()=>RestoreAsync(step.Path),true));
        if(action.Plan.Editor)
        {
            fields.Add(new("GUID",step.Signature?.Guid??""));
            if(item.Applied is {} original)
            {
                fields.Insert(1,new(L.MemBefore,original.Before));
                fields.Insert(2,new(L.MemAfter,original.After));
                fields.Add(new(L.MemNative+" · Editor",E.Size(original.NativeBefore)+" → "+E.Size(original.NativeAfter)));
                if(original.NativeAfter>original.NativeBefore)
                    notes.Add(T("Native object size increased in the Editor. Review the change.","Aumentó el tamaño nativo del objeto en el editor. Revisa el cambio."));
            }
            if(r!=null)
            {
                fields.Add(new(T("GUID intact","GUID intacto"),E.Yes(r.GuidIntact)));
                fields.Add(new(T("References intact","Referencias intactas"),E.Yes(r.SameReferences)));
                fields.Add(new(T("Import errors","Errores de importación"),r.ImportErrors?.ToString()??"—"));
                fields.Add(new(".meta · SHA-256",r.MetaHash));
                if(r.References?.Length>0)fields.Add(new(L.Dependencies,string.Join("\n",r.References.Take(18))));
            }
            if(Awaiting)fields.Insert(0,new(L.SmartPending,action.Request));
            notes.Add(L.MemSessionCaveat);
        }
        else fields.Add(new(L.SmartApplied,E.Size(r?.ActualLocal)));
        if(r!=null)fields.Add(new(L.SmartUndo,E.Yes(r.Reverted)));
        fields.Add(new("SHA-256",step.Signature?.Hash??"—"));
        links.AddRange(FileLinks(step.Path));
        Inspect(Name(step.Path),step.Path,FileIcon(step.Path),L.SmartResult,fields,notes,links);
    }
}
