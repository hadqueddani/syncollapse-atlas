using Atlas.Core;

namespace Atlas.Engineering;

public sealed partial class AutomationEngine
{
    /// <summary>
    /// Check one approved operation in bounded chunks while holding the same project lock.
    /// Preserve the original cooldown cursor across chunks. Log every decision, but take at
    /// most one whole-project metadata snapshot and send each notification only once.
    /// </summary>
    public Task<string[]> BeforeChangesAsync(AutomationTarget target,IEnumerable<string> paths,CancellationToken ct,
        IProgress<WorkProgress>? progress=null,bool? onPower=null)=>Locked<string[]>(target.Project.Id,ct,async()=>
    {
        long id=target.Project.Id;
        var review=new Preflight(store.Rules(id));
        if(review.Book.Policy.Paused || !review.Book.Entries.Any(e=>e.Rule is
            { Enabled:true,When:AutomationEvent.BeforeOptimization }))return [];
        long start=Now;
        async Task Inspect(string[] keys)
        {
            ct.ThrowIfCancellationRequested();
            var signal=new AutomationSignal(id,AutomationEvent.BeforeOptimization,
                Array.ConvertAll(keys,path=>new AutomationFacts(path)),start,OnPower:onPower);
            signal.Validate();
            await Process(target,signal,ct,progress,false,null,review);
        }
        bool files=false;
        foreach(var chunk in paths.Chunk(review.Book.Policy.Batch))
        {
            files=true;
            await Inspect(chunk);
        }
        if(!files)await Inspect([]);
        ct.ThrowIfCancellationRequested();
        return review.Complete();
    });

    sealed class Preflight(RuleBook book)
    {
        public string Batch {get;}=AutomationRule.NewId();
        public RuleBook Book=>book;
        readonly HashSet<(string,RuleStep)> completed=[];
        readonly HashSet<string> messages=[];
        bool required,taken;

        public RulePlan Prepare(RulePlan plan,bool unavailable)
        {
            if(plan.Rule.Actions.Any(s=>s.Action==AutoAction.Snapshot))
            {
                bool unknown=unavailable || plan.Decisions.Any(d=>d.Result==Decision.Unknown);
                bool requested=plan.Actions.Any(a=>a.Step.Action==AutoAction.Snapshot);
                required|=unknown || requested;
                if(unknown && !requested && plan.Block=="")plan=plan with {Block="missingFact"};
            }
            return plan with { Actions=Array.ConvertAll(plan.Actions,step=>
                (step.Step.Action==AutoAction.Snapshot?taken:completed.Contains((plan.Rule.Id,step.Step)))?
                    step with {Problem="coveredInBatch"}:step) };
        }

        public void Record(AutomationRun run)
        {
            foreach(var action in run.Actions.Where(a=>a.State==RuleState.Completed))
            {
                completed.Add((run.Rule,action.Step));
                if(action.Step.Action==AutoAction.Snapshot)taken=true;
                if(action.Step.Action==AutoAction.Notify)messages.Add(action.Result);
            }
            // A failed attempt cannot be converted into an implicit retry by a later chunk.
            if(run.Actions.Any(a=>a.Step.Action==AutoAction.Snapshot &&
                a.State is RuleState.Failed or RuleState.Cancelled or RuleState.Timeout or RuleState.Interrupted))
                throw new EngineeringException("preflightFailed");
        }

        public string[] Complete()
        {
            Guard.Require(!required || taken,"preflightFailed");
            return [..messages];
        }
    }
}
