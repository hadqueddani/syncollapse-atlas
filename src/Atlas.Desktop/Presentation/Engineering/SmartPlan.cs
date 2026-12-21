using Atlas.Engineering;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed record PlanValue(string Label,string Before,string After,string Saving,string Potential,string Hint);

public sealed partial class SmartModel
{
    sealed record StepSummary(int Index,PlanStep Step,Advice[] Items,string Proposal);
    StepSummary[] stepRows=[];
    Dictionary<string,Advice> inPlan=[];
    bool showSteps=true;
    public PlanValue[] Projection {get;private set;}=[];
    public bool Steps=>showSteps;
    public bool SelectedItems=>!showSteps;
    public bool HasSteps=>plan?.Steps.Length>0;
    public bool CanExecute=>HasPlan && plan!.Ready;
    public string ReviewTitle=>L.SmartSteps+"   ·   "+(plan?.Steps.Length??0).ToString("N0");
    public string IdeasTitle=>L.SmartSelected+"   ·   "+(plan?.Selected.Length??0).ToString("N0");
    public string PlanScope=>plan==null?"":!plan.Ready?L.SmartPlan:plan.Editor?L.SmartEditor:L.SmartLocal;
    public string PlanTotals=>T("Projected savings","Ahorro proyectado");
    public string ProjectionHint=>T("Known estimates only. After uses executable changes. Selection also includes manual proposals.",
        "Solo estimaciones conocidas. Después incluye cambios aplicables. La selección incluye también propuestas manuales.");
    [RelayCommand] public Task PreviewAsync()=>Run(L.SmartPreview,async ct=>
    {
        if(batch is not {} source || !CanPlan)return;
        if(context!=Context() || Active?.ScannedUtc!=source.Scanned)throw new EngineeringException("stale");
        var ids=picked.ToArray();
        var calculated=await Task.Run(()=>OptimizationPlanner.Make(source,ids,ct),ct);
        ct.ThrowIfCancellationRequested();
        if(!Here || batch!=source || !picked.SetEquals(ids))throw new EngineeringException("stale");
        plan=calculated;
        FindValue="";Table.Reset();
        showSteps=plan.Steps.Length>0;
        tab=1;
        await Refilter(ct);
    });
    [RelayCommand] Task ScopeAsync(string? name)
    {
        showSteps=name=="steps" && HasSteps;
        FindValue="";
        return RefreshRows();
    }
    async Task PlanRows(OptimizationPlan ready,CancellationToken ct)
    {
        var e=E;
        var key=Find.Trim();
        var selected=ready.Selected;
        var request=await Task.Run(()=>
        {
            var lookup=selected.ToDictionary(x=>x.Id);
            var rows=ready.Steps.Select((step,index)=>
            {
                ct.ThrowIfCancellationRequested();
                var actions=step.Recommendations.Select(id=>lookup[id]).ToArray();
                var changes=string.Join("  →  ",step.Changes.Select(c=>e.Proposed(actions.First(a=>a.Suggestion==c))));
                return new StepSummary(index+1,step,actions,changes);
            }).ToArray();
            var applicable=rows.Where(r=>Matches(r.Step.Path,key) || Matches(r.Proposal,key)).ToArray();
            var ideas=selected.Where(a=>Matches(a.Path,key) || Matches(e.Name(a.Rule),key) || Matches(a.Evidence,key)).ToArray();
            return (lookup,rows,applicable,ideas);
        },ct);
        ct.ThrowIfCancellationRequested();
        inPlan=request.lookup;stepRows=request.rows;
        Message=ready.Conflicts.Length>0?e.Choices(ready.Conflicts):!HasSteps?L.SmartManual:L.SmartOnly;
        var numbers=ready.Before??new Savings();
        Projection=Measures.Select(m=>
        {
            long? before=numbers.For(m);
            long? change=ready.AuthorizedScope.For(m);
            long? potential=ready.Potential.For(m);
            long? after=change.HasValue && before.HasValue && before.Value>=change.Value?before-change:null;
            string hint=m switch
            {
                OrderMetric.Source=>T("Indexed files under Assets, excluding .meta. Importer actions preserve source data.",
                    "Archivos indexados de Assets sin .meta. Los ajustes de importación conservan los originales."),OrderMetric.Build=>L.SmartUnknown,OrderMetric.Local=>L.ReviewWarning,
                _=>L.MemSeparate
            };
            return new PlanValue(e.Name(m),e.Size(before),e.Size(after),e.Delta(change),e.Delta(potential),hint);
        }).ToArray();
        if(showSteps)
            Table.Set(L,L.SmartSteps,L.SmartRisk,L.SmartAction,L.SmartBackupSize,request.applicable,row=>
            {
                var step=row.Step;
                return new(row,row.Index+".   "+Name(step.Path),row.Proposal,e.Name(step.Risk),e.Name(step.Execution),
                    e.Size(step.Signature?.Size+step.Signature?.MetaSize),FileIcon(step.Path));
            });
        else
            Table.Set(L,L.SmartSelected,L.SmartRisk,L.SmartAction,L.SmartScore,request.ideas,a=>
                new(a,e.Name(a.Rule),MainFile(a,e),e.Name(a.Risk),e.Name(a.Execution),Value(a,OrderMetric.Priority,e),"Smart"));
    }

    void InspectPlan()
    {
        if(plan==null)return;
        var links=new List<PageButton>{Go(L.Backups,Area.Backups)};
        if(plan.Git.State is not ("none" or "clean"))links.Add(Go(L.VersionControl,Area.VersionControl));
        Inspect(PlanScope,E.ProfileLabel(plan.Profile.Name),"Smart",L.SmartPreview,
            [new(L.SmartSelected,BenefitText(plan.Potential)),new(L.SmartExecutable,BenefitText(plan.AuthorizedScope),true),
             new("Git",GitLabel(plan.Git)),new("ID",plan.Id)],[Message,ProjectionHint],links);
    }
    void InspectStep(StepSummary row)
    {
        var step=row.Step;
        var fields=new List<DetailField>{
            new(L.SmartCurrent,string.Join("\n",row.Items.Select(CurrentSettings).Distinct())),
            new(L.SmartNext,row.Proposal,true),new(L.Potential,BenefitText(step.Estimate)),new(L.SmartRisk,E.Name(step.Risk)),
            new(L.SmartUndo,E.Undo(row.Items[0])),new(L.MemPlatform,plan!.Platform.Name),new(L.SmartBackupSize,E.Size(step.Signature?.Size+step.Signature?.MetaSize))};
        if(step.Signature is {} sig)
        {
            if(sig.Guid.Length>0)fields.Add(new("GUID",sig.Guid));
            fields.Add(new("SHA-256",sig.Hash));
            if(sig.MetaHash!="")fields.Add(new(".meta · SHA-256",sig.MetaHash));
        }
        if(step.Dependencies.Length>0)fields.Add(new(L.Dependencies,string.Join("\n",step.Dependencies.Take(12))));
        var notes=row.Items.Select(x=>E.RuleText(x.Rule).Next).Append(E.Name(step.Execution)).Append(ProjectionHint).ToList();
        foreach(var problem in plan.Conflicts)notes.Insert(0,E.Message(problem));
        var links=FileLinks(step.Path).ToList();
        if(step.Dependencies.Length>0)links.Add(Link(L.Files,"List",()=>PickFile(step.Dependencies,true)));
        if(plan.Git.State is not ("none" or "clean"))links.Insert(0,Go(L.VersionControl,Area.VersionControl));
        Inspect(Name(step.Path),step.Path,FileIcon(step.Path),PlanScope,fields,notes,links);
    }
}
