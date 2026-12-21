using Atlas.Core;
using Atlas.Engineering;
using Atlas.Infrastructure;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed partial class AutomationModel
{
    [RelayCommand] public Task NewAsync()=>Safe(()=>OpenEditor(new(AutomationRule.NewId(),NewLabel,AutomationEvent.Manual,
        RuleTest.Always,[new(AutoAction.Notify)])));

    Task OpenEditor(AutomationRule rule)
    {
        if(!Here || !Ready || Shell.Busy)return Task.CompletedTask;
        Review=[];Focus=null;
        Draft=new(rule,E);
        Draft.OnEdit=QueueReview;
        PreviewDraft();
        Changed();
        return Task.CompletedTask;
    }
    bool reviewPending;
    void QueueReview()
    {
        if(reviewPending || !Editing)return;
        reviewPending=true;
        Avalonia.Threading.Dispatcher.UIThread.Post(()=>
        {
            reviewPending=false;
            if(Here && Editing)PreviewDraft();
        });
    }

    void PreviewDraft()
    {
        if(Draft is not {} d)return;
        try
        {
            var rule=d.Read();
            var guidance=T("An empty AND group matches every event. Missing data leaves both branches inactive.",
                "Un grupo Y vacío coincide con todo evento. Si faltan datos para decidir, ambas ramas quedan inactivas.");
            var fields=Description(rule).ToList();
            if(rule.Schedule?.Next(Units.Now) is long next)fields.Insert(0,new(NextLabel,E.Time(next)));
            Inspect(rule.Name,d.Trigger.Label,ToolIcon,EditLabel,fields,RuleLines(rule).Append(guidance));
        }
        catch(EngineeringException ex)
        {
            Inspect(d.Name,d.Trigger.Label,"Info",EditLabel,[],[E.Message(ex.Code),d.Help]);
        }
    }

    [RelayCommand] public Task EditAsync()=>Safe(()=>Selected==null?Task.CompletedTask:OpenEditor(Selected.Rule));
    [RelayCommand] public Task DuplicateAsync()=>Safe(async()=>
    {
        if(Selected?.Rule is not {} source)return;
        string name=source.Name[..Math.Min(source.Name.Length,88)]+T(" · Copy"," · Copia");
        await OpenEditor(source.CloneDisabled(name));
    });
    [RelayCommand] public Task BackAsync()=>Safe(async()=>
    {
        if(Reading)
        {
            Review=[];Focus=null;
            if(Draft!=null)
            {
                PreviewDraft();
                Changed();return;
            }
        }
        else Draft=null;
        Changed();await Reload(VisibleToken);
    });

    AutomationRule RuleForEditing()=>Draft?.Read()??Selected?.Rule??throw new EngineeringException("nothingSelected");
    IEnumerable<string> RuleLines(AutomationRule rule)
    {
        yield return E.Name(rule.When)+"   ·   "+E.Name(rule.Availability)+"   ·   "+rule.Priority+"/100";
        if(rule.Schedule is {} s)yield return E.Name(s.Frequency)+"  ·  "+s.Zone+"  ·  "+E.Time(s.Next(Units.Now)??0);
        foreach(var line in TestLines(rule.If))yield return line;
        foreach(var step in rule.Then)yield return T("THEN","ENTONCES")+"   "+ActionTitle(step);
        foreach(var step in rule.Else??[])yield return T("ELSE","SI NO")+"   "+ActionTitle(step);
        if(rule.Actions.Any(x=>x.NeedsOutput))yield return PolicyLabel+"   ·   "+DirectoryHint;
        foreach(var permission in Permissions(rule))yield return "•   "+E.Name(permission);
    }
    static AccessScope[] Permissions(AutomationRule rule)=>new RulePlan(rule,[],
        rule.Actions.Select(x=>new ActionPlan(x,[])).ToArray(),"").Permissions;

    [RelayCommand] public Task ValidateAsync()=>Safe(()=>
    {
        var rule=RuleForEditing();
        var others=Rules.Entries.Select(x=>x.Rule).Where(r=>r.Id!=rule.Id);
        if(RulePlanner.Cycles(others.Append(rule with {Enabled=true})).Contains(rule.Id))
            throw new EngineeringException("ruleCycle");
        if(rule.Actions.Any(x=>x.NeedsOutput) && Rules.Policy.Output=="")throw new EngineeringException("automationOutput");
        Inspect(rule.Name,E.Name(rule.When),ToolIcon,ValidateLabel,Description(rule),RuleLines(rule));
        Shell.Notify(T("Valid rule. Use Dry run to check actual inputs.","Regla válida. Simula para comprobar los datos reales."));
        return Task.CompletedTask;
    });
    [RelayCommand] public Task SaveRuleAsync()=>Run(SaveLabel,ct=>Save(RuleForEditing(),ct));
    [RelayCommand] public Task ToggleAsync()=>Run(EnableLabel,ct=>Selected?.Rule is {} r?Save(r with {Enabled=!r.Enabled},ct):Task.CompletedTask);
    async Task Save(AutomationRule rule,CancellationToken ct)
    {
        if(!Here || Active is not {} p)return;
        if(rule.Enabled)
        {
            if(rule.Actions.Any(x=>x.NeedsOutput) && Rules.Policy.Output=="")
                throw new EngineeringException("automationOutput");
            var scope=rule.When==AutomationEvent.Registered?E.Message("registrationRule"):p.Name;
            if(!await Ui.Confirm(T("Enable rule","Activar regla"),scope+"\n\n"+rule.Name+"\n"+
                T("This allows automatic execution while Atlas is open. Review the steps and access below.",
                    "Permite la ejecución automática mientras Atlas esté abierto. Revisa las acciones y el acceso."),
                    T("Enable","Activar"),RuleLines(rule).ToArray()))return;
        }
        if(!Here || Active?.Id!=p.Id)return;
        await Task.Run(()=>Hub.Store.SaveRules(p.Id,[rule],rule.Enabled,ct),ct);
        await Shell.ConfigureRulesAsync(p.Id);
        Draft=null;Review=[];tab=0;filter=null;selectId=rule.Id;FindValue="";
        await Reload(ct);
        Shell.Notify(T("Rule saved","Regla guardada")+"   ·   "+rule.Name);
    }
    [RelayCommand] public Task DeleteAsync()=>Run(DeleteLabel,async ct=>
    {
        if(Selected?.Rule is not {} rule || Active is not {} p)return;
        if(!await Ui.Confirm(DeleteLabel,rule.Name+"\n"+
            T("Remove this rule? Existing history and outputs are kept.","¿Quitar esta regla? Se conservan el historial y las salidas."),DeleteLabel))return;
        await Task.Run(()=>Hub.Store.DeleteRule(p.Id,rule,true),ct);
        await Shell.ConfigureRulesAsync(p.Id);
        selectId=null;await Reload(ct);
    });

    [RelayCommand] public Task ImportRulesAsync()=>Run(ImportRulesLabel,ct=>ReadRules(false,ct));
    [RelayCommand] public Task LoadHarborAsync()=>Run(HarborLabel,ct=>ReadRules(true,ct));
    async Task ReadRules(bool example,CancellationToken ct)
    {
        if(!Here || Active is not {} p || example && !HarborRules)return;
        string? path=example?Path.Combine(AppContext.BaseDirectory,"Extras","Signal Harbor","Atlas Rules",
            L.Spanish?"Puerto.es.json":"Harbor.en.json"):await Ui.File(ImportRulesLabel,["*.json"]);
        if(path==null)return;
        var items=await Task.Run(()=>AutomationDocument.Import(path,ct),ct);
        if(example)
        {
            items=items.Where(item=>!Rules.Entries.Any(r=>r.Rule.Name==item.Name)).ToArray();
            if(items.Length==0)
            {
                Shell.Notify(T("These examples are already listed.","Estos ejemplos ya están en la lista."));
                return;
            }
        }
        if(!await Ui.Confirm(ImportRulesLabel,T("Import as disabled copies? Review each rule before enabling it.",
            "¿Importar copias inactivas? Revisa cada regla antes de activarla."),L.Continue,
            items.Select(r=>r.Name+"   ·   "+E.Name(r.When)+"   ·   "+string.Join(", ",r.Actions.Select(x=>E.Name(x.Action)))).ToArray()))return;
        await Task.Run(()=>Hub.Store.SaveRules(p.Id,items,false,ct),ct);
        tab=0;filter=null;FindValue="";selectId=items[0].Id;
        await Reload(ct);
        Shell.Notify(T("Imported disabled rules","Reglas importadas desactivadas")+"  ·  "+items.Length);
    }
    [RelayCommand] public Task ExportRulesAsync()=>Run(ShareLabel,async ct=>
    {
        if(Selected==null || !Here)return;
        string[] names=[Selected.Rule.Name,T("All rules","Todas las reglas")];
        if(await Ui.Choose(ShareLabel,names) is not int which)return;
        var rules=which==0?[Selected.Rule]:Rules.Entries.Select(x=>x.Rule).ToArray();
        if(!await Ui.Confirm(ShareLabel,T("Files include your rules, conditions and notes. Review them before sharing.",
            "El archivo incluye tus reglas, condiciones y notas. Revísalo antes de compartirlo."),L.Continue,rules.Select(r=>r.Name).ToArray()))return;
        if(await Ui.Folder(ShareLabel) is not {} output)return;
        var file=await Task.Run(()=>AutomationDocument.ExportAsync(Hub.Exchange,output,rules,ct),ct);
        Shell.Notify(file,true);
    });

    [RelayCommand] public Task SimulateAsync()=>Run(DryLabel,ct=>Evaluate(true,ct));
    [RelayCommand] public Task RunNowAsync()=>Run(RunLabel,ct=>Evaluate(false,ct));
    async Task Evaluate(bool dry,CancellationToken ct)
    {
        if(!Here || Active is not {} p || !dry && !CanRun)return;
        var rule=RuleForEditing();
        var items=Array.Empty<AutomationFacts>();
        bool file=rule.Actions.Any(s=>s.NeedsFile) || rule.When is AutomationEvent.FileAdded or AutomationEvent.FileChanged or
            AutomationEvent.FileRemoved or AutomationEvent.Imported || RuleFields.Nodes(rule.If).Any(t=>
                RuleFields.Media(t.Field) || t.Field is RuleFact.Directory or RuleFact.Extension or RuleFact.Kind or
                    RuleFact.Triangles or RuleFact.SizeMiB);
        if(!file && (rule.When==AutomationEvent.Manual || dry))
        {
            if(await Ui.Choose(dry?DryLabel:RunLabel,[p.Name,T("Choose project files","Elegir archivos del proyecto")]) is not int index)return;
            file=index==1;
        }
        if(file)
        {
            var paths=await Ui.Files(L.Files,["*"]);
            if(paths.Length==0)return;
            if(paths.Length>128)throw new EngineeringException("eventLimit");
            items=await Task.Run(()=>paths.Select(path=>
            {
                ct.ThrowIfCancellationRequested();
                string full=SafeFileSystem.ExistingFile(path);
                if(!RelativePath.Under(full,p.Root))throw new EngineeringException("unsafe");
                return new AutomationFacts(Path.GetRelativePath(p.Root,full).Replace('\\','/'));
            }).ToArray(),ct);
        }
        if(!dry && !await Ui.Confirm(RunLabel,rule.Name+"\n"+p.Name,RunLabel,
            RuleLines(rule).Concat(items.Select(i=>i.Path)).ToArray()))return;
        var signal=AutomationSignal.For(p.Id,dry?rule.When:AutomationEvent.Manual,items) with {Target=rule.Id};
        var results=await Shell.ExecuteRuleAsync(p,signal,ct,dry,dry?rule:null);
        if(!Here || results.Length==0)return;
        await InspectRuns(results.OrderByDescending(x=>x.Rule==rule.Id).ToArray(),ct);
    }

    [RelayCommand] Task PickOutputAsync()=>Run(PolicyLabel,async ct=>
    {
        if(await Ui.Folder(PolicyLabel,Rules.Policy.Output) is not {} output)return;
        await ApplyPolicy(Rules.Policy with {Output=output},ct,false);
    });
    [RelayCommand] public Task PauseAsync()=>Run(PauseLabel,ct=>ApplyPolicy(Rules.Policy with {Paused=!Rules.Policy.Paused},ct,false));
    [RelayCommand] public Task SaveLimitsAsync()=>Run(L.Save,async ct=>
    {
        int N(string key)=>PolicyFields.Single(x=>x.Key==key).Number;
        var limits=Rules.Policy with {DebounceMs=N("delay"),Batch=N("batch"),PerMinute=N("rate"),Depth=N("chain"),
            History=N("limit"),HistoryMiB=N("bytes"),QueueLimit=N("queue"),PollSeconds=N("poll")};
        limits.Validate();
        if((limits.History<Rules.Policy.History || limits.HistoryMiB<Rules.Policy.HistoryMiB) &&
            !await Ui.Confirm(LimitsTitle,T("Lower limits can remove older history at the next execution. Keep these limits?",
                "Reducir los límites puede eliminar historial antiguo en la próxima ejecución. ¿Guardar estos límites?"),L.Save))return;
        await ApplyPolicy(limits,ct,true);
    });

    async Task ApplyPolicy(AutomationPolicy policy,CancellationToken ct,bool setup)
    {
        if(!Here || Active is not {} p)return;
        if(policy.Output!=Rules.Policy.Output && Rules.Entries.Any(x=>x.Rule.Enabled && x.Rule.Actions.Any(a=>a.NeedsOutput)) &&
            !await Ui.Confirm(PolicyLabel,PolicyHint+"\n"+policy.Output,L.Apply))return;
        await Task.Run(()=>Hub.Store.SaveAutomationPolicy(p,policy),ct);
        await Shell.ConfigureRulesAsync(p.Id);
        await Reload(ct,setup);
        Shell.Notify(policy.Paused?E.Message("paused"):T("Saved","Guardado"));
    }
}
