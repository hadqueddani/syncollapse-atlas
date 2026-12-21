using Atlas.Core;
using Atlas.Optimizer;

namespace Atlas.Engineering;

public sealed record AutomationSignal(long Project,AutomationEvent Event,AutomationFacts[] Items,long Utc,
    string? Target=null,string? Report=null,long? Capture=null,string[]? Lineage=null,string? Batch=null,
    bool? OnPower=null,string? Block=null)
{
    public static AutomationSignal For(long project,AutomationEvent kind,params AutomationFacts[] items)=>
        new(project,kind,items,Units.Now);
    public void Validate()
    {
        Guard.Require(Project>0 && Enum.IsDefined(Event) && Items is {Length:<=128} && Utc>0 && Utc<=DateTime.MaxValue.Ticks &&
            (Target==null || Guid.TryParseExact(Target,"N",out _)) && (Lineage?.Length??0)<=9,"invalidSignal");
        foreach(var item in Items)
        {
            if(item==null)throw new EngineeringException("invalidSignal");
            if(item.Path!="")
            {
                string path=Guard.Path(item.Path);
                bool normal=ProjectPaths.Classify(path) is Location.Assets or Location.ProjectSettings or
                    Location.Packages or Location.ProjectRoot;
                // Approved cleanup plans can also include regenerable files. The pre-change
                // event admits only project snapshots, local logs and notifications.
                bool generated=Event==AutomationEvent.BeforeOptimization && AssetRules.Cache(path) &&
                    !path.Split('/').Any(p=>p.StartsWith('.'));
                Guard.Require(path==item.Path && (normal || generated),"invalidSignal");
            }
        }
    }
}

public sealed record ActionPlan(RuleStep Step,string[] Paths,string Problem="");
public sealed record RulePlan(AutomationRule Rule,RuleDecision[] Decisions,ActionPlan[] Actions,string Block)
{
    public bool Conflict=>Block=="ruleCycle" || Actions.Any(x=>x.Problem=="ruleConflict");
    public AccessScope[] Permissions=>Actions.SelectMany(x=>x.Step.Permissions)
        .Concat(RuleFields.Nodes(Rule.If).Any(x=>x.Field==RuleFact.Git) || Rule.Availability==Availability.GitClean?
            new[]{AccessScope.ReadGit}:[])
        .Concat(RuleFields.Nodes(Rule.If).Any(x=>RuleFields.Media(x.Field) || x.Field==RuleFact.Triangles)?
            new[]{AccessScope.ReadMedia}:[]).Distinct().ToArray();
}

public static class RulePlanner
{
    public static HashSet<string> Cycles(IEnumerable<AutomationRule> rules)
    {
        var candidates=rules.Where(r=>r.Enabled).ToArray();
        var edges=candidates.GroupBy(x=>x.When).ToDictionary(g=>g.Key,g=>g.SelectMany(Outputs).Distinct().ToArray());
        HashSet<string> cyclic=[];
        foreach(var rule in candidates)
        {
            Queue<AutomationEvent> next=new(Outputs(rule));
            HashSet<AutomationEvent> visited=[];
            while(next.TryDequeue(out var node))
            {
                if(node==rule.When){cyclic.Add(rule.Id);break;}
                if(visited.Add(node) && edges.TryGetValue(node,out var events))foreach(var output in events)next.Enqueue(output);
            }
        }
        return cyclic;
        static IEnumerable<AutomationEvent> Outputs(AutomationRule rule)
        {
            foreach(var step in rule.Actions)
            {
                if(step.Emits is {} eventKind)yield return eventKind;
                if(step.Action==AutoAction.Diagnose)
                {
                    yield return AutomationEvent.Duplicates;yield return AutomationEvent.BrokenReferences;
                }
            }
        }
    }

    public static RulePlan[] Plan(RuleBook book,AutomationSignal signal,long now,bool simulate,CancellationToken ct)
    {
        signal.Validate();book.Policy.Validate();
        foreach(var entry in book.Entries)entry.Rule.Validate();
        var cycles=Cycles(book.Entries.Select(s=>simulate && s.Rule.Id==signal.Target?s.Rule with {Enabled=true}:s.Rule));
        var result=new List<RulePlan>();
        HashSet<(AutoAction Action,string Key)> reserved=[];
        var items=signal.Items.Length>0?signal.Items:[new AutomationFacts()];
        foreach(var scheduled in book.Entries.OrderByDescending(s=>s.Rule.Priority).ThenBy(s=>s.Rule.Id,StringComparer.Ordinal))
        {
            ct.ThrowIfCancellationRequested();
            var rule=scheduled.Rule;
            if(signal.Target==null && rule.When!=signal.Event || signal.Target!=null && signal.Target!=rule.Id &&
                (!simulate || signal.Event!=rule.When || !rule.Enabled))continue;
            if(!rule.Enabled && signal.Target!=rule.Id)continue;
            string block="";
            if(!rule.Enabled && !simulate)block="disabled";
            else if(book.Policy.Paused && !simulate)block="paused";
            else if(cycles.Contains(rule.Id))block="ruleCycle";
            else if((signal.Lineage?.Length??0)>=book.Policy.Depth || signal.Lineage?.Contains(rule.Id)==true)block="recursion";
            else if(!simulate && rule.When!=AutomationEvent.Registered && scheduled.Last>0 && now-scheduled.Last<rule.CooldownSeconds*TimeSpan.TicksPerSecond)block="cooldown";
            else if(!Available(rule.Availability,items[0],signal.OnPower))block="availability";
            if(signal.Block is {Length:>0} reason)block=reason;

            var decisions=items.Select(item=>RuleEvaluator.EvaluateValidated(rule,item)).ToArray();
            var groups=decisions.SelectMany(d=>d.Steps.Select(s=>(d.Path,Step:s))).GroupBy(x=>x.Step);
            List<ActionPlan> planned=[];
            foreach(var group in groups)
            {
                var step=group.Key;
                var paths=group.Select(x=>x.Path).Where(x=>x!="").Distinct(RelativePath.Comparer).ToArray();
                string problem="";
                if(step.NeedsOutput && book.Policy.Output=="")problem="automationOutput";
                else if(step.NeedsFile && paths.Length==0)problem="fileRequired";
                else if(step.NeedsFile)
                {
                    // An asset with unknown or incompatible media kind may be reviewed, never converted by guessing.
                    var preset=step.Action==AutoAction.ConvertCopy?Presets.BuiltIn.Single(p=>p.Name==step.Parameter):null;
                    bool Compatible(string p)=>AssetRules.IsAsset(p) && Formats.Category(Formats.Suffix(p)) is {} family &&
                        (preset==null || family==preset.Options.Family);
                    var rejected=paths.Where(p=>!Compatible(p)).ToArray();
                    if(rejected.Length>0)planned.Add(new(step,rejected,"unsupported"));
                    paths=paths.Where(Compatible).ToArray();
                    if(paths.Length==0)continue;
                }
                if(problem=="" && block=="" && step.Action is not (AutoAction.Notify or AutoAction.Log))
                {
                    if(step.PerItem)
                    {
                        string[] keys=paths.Length==0?[""]:paths;
                        var conflict=keys.Where(k=>!reserved.Add((step.Action,k))).ToArray();
                        if(conflict.Length>0)planned.Add(new(step,conflict,"ruleConflict"));
                        if(conflict.Length==keys.Length)continue;
                        if(conflict.Length>0)paths=paths.Except(conflict).ToArray();
                    }
                    else if(!reserved.Add((step.Action,step.Parameter)))problem="ruleConflict";
                }
                planned.Add(new(step,paths,problem));
            }
            if(block=="" && planned.Count==0)
                block=decisions.Any(x=>x.Result==Decision.Unknown)?"missingFact":"noMatch";
            result.Add(new(rule,decisions,[..planned],block));
        }
        return [..result];
    }
    static bool Available(Availability condition,AutomationFacts data,bool? power)=>condition switch
    {
        Availability.EditorClosed=>data.Unity==UnityCondition.Closed,
        Availability.EditorOpen=>data.Unity==UnityCondition.Open,
        Availability.GitClean=>data.Git==GitCondition.Clean,
        Availability.OnPower=>power==true,
        _=>true
    };
}
