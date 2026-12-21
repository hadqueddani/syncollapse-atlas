using System.Collections.Concurrent;
using System.Diagnostics;
using Atlas.Core;
using Atlas.Infrastructure;
using Atlas.Optimizer;
using Atlas.VersionControl;

namespace Atlas.Engineering;

public sealed record AutomationTarget(Project Project,Preferences Options,GitSession? Git=null,PlatformProfile? Platform=null,
    OptimizationProfile? Strategy=null,FrameBudget? Frames=null,BuildBudget? BuildBudget=null,SnapshotPolicy? Snapshots=null,
    UsageOptions? Usage=null,AnalysisBatch? Recommendations=null,MemoryResult? Estimates=null,VersionEvidence? Selections=null,
    bool IncludeGenerated=false);
public sealed record ExecutionContextInfo(AutomationTarget Target,AutomationPolicy Policy,AutomationSignal Signal,
    string Run,string Rule,IProgress<WorkProgress>? Progress);
public sealed record StepReceipt(string Result="",string Output="",AutomationSignal[]? Events=null,string Skip="");

public interface IAutomationEffects
{
    Task<AutomationSignal> InspectAsync(AutomationTarget target,AutomationSignal input,AutomationRule[] rules,
        CancellationToken ct,IProgress<WorkProgress>? progress);
    Task<StepReceipt> ExecuteAsync(ExecutionContextInfo context,ActionPlan action,CancellationToken ct);
}

public sealed partial class AutomationEngine(EngineeringStore store,LocalState home,IAutomationEffects effects,TimeProvider? time=null)
{
    readonly TimeProvider clock=time??TimeProvider.System;
    readonly SemaphoreSlim workers=new(2,2);
    readonly SemaphoreSlim[] locks=Enumerable.Range(0,37).Select(_=>new SemaphoreSlim(1,1)).ToArray();
    readonly ConcurrentDictionary<long,Queue<long>> rates=[];
    long Now=>clock.GetUtcNow().UtcTicks;

    // A bounded number of worker slots, serialized by project. The host holds the existing
    // per-installation session.lock. Automated work shares the desktop operation gate as well.
    public Task<AutomationRun[]> DispatchAsync(AutomationTarget target,AutomationSignal input,CancellationToken ct,
        IProgress<WorkProgress>? progress=null,bool simulate=false,AutomationRule? draft=null)=>
        Locked(input.Project,ct,()=>
        {
            input.Validate();
            Guard.Require(target.Project.Id==input.Project && (draft==null || simulate),"projectMismatch");
            return Process(target,input,ct,progress,simulate,draft);
        });

    Task<T> Locked<T>(long project,CancellationToken ct,Func<Task<T>> work)=>Task.Run(async()=>
    {
        Guard.Require(project>0,"invalidSignal");
        var mutex=locks[project%locks.Length];
        await mutex.WaitAsync(ct);
        try
        {
            await workers.WaitAsync(ct);
            try{return await work();}
            finally{workers.Release();}
        }
        finally{mutex.Release();}
    },ct);

    async Task<AutomationRun[]> Process(AutomationTarget target,AutomationSignal input,CancellationToken ct,
        IProgress<WorkProgress>? progress,bool simulate,AutomationRule? draft,Preflight? review=null)
    {
        var book=review?.Book??store.Rules(input.Project);
        if(draft!=null)
        {
            draft.Validate();
            book=book with { Entries=[..book.Entries.Where(x=>x.Rule.Id!=draft.Id),new(draft)] };
            input=input with {Target=draft.Id,Event=draft.When};
        }
        var queue=new Queue<AutomationSignal>();
        string group=review?.Batch??AutomationRule.NewId();
        queue.Enqueue(input with {Batch=group});
        List<AutomationRun> output=[];
        int submitted=1;
        try
        {
            while(queue.TryDequeue(out var signal))
            {
                ct.ThrowIfCancellationRequested();
                if(!simulate && output.Count>0)book=store.Rules(signal.Project);
                var rules=book.Entries.Select(x=>x.Rule).Where(r=>signal.Target==r.Id && (r.Enabled || simulate) ||
                    (signal.Target==null || simulate) && signal.Event==r.When && r.Enabled).ToArray();
                if(rules.Length==0)continue;
                if(!simulate && book.Policy.Paused)signal=signal with {Block="paused"};
                if(signal.Block==null)
                {
                    try{signal=await effects.InspectAsync(target,signal,rules,ct,progress);}
                    catch(Exception ex) when(ex is not OperationCanceledException)
                    {
                        home.Log("auto-input",ex);
                        signal=signal with {Block=Code(ex)};
                    }
                }
                var plans=RulePlanner.Plan(book,signal,Now,simulate,ct);
                foreach(var item in plans)
                {
                    ct.ThrowIfCancellationRequested();
                    var plan=review?.Prepare(item,signal.Block!=null)??item;
                    string block=plan.Block;
                    if(plan.Actions.Any(a=>a.Step.NeedsOutput && a.Problem==""))
                    {
                        try{book.Policy.ValidateOutput(target.Project,home.Home);}
                        catch(Exception e) when(SafeFileSystem.Recoverable(e)){block="automationOutput";}
                    }
                    if(!simulate && block=="" && plan.Actions.Any(a=>a.Problem=="") &&
                        !Permit(input.Project,book.Policy.PerMinute,ct))block="rateLimit";
                    var result=await Execute(target,book.Policy,signal,plan with {Block=block},progress,simulate,ct,
                        next=>
                        {
                            if(submitted>=128 || next.Project!=signal.Project)return false;
                            queue.Enqueue(next with {Batch=group,Lineage=[..signal.Lineage??[],plan.Rule.Id]});
                            submitted++;return true;
                        });
                    output.Add(result);
                    ct.ThrowIfCancellationRequested();
                    review?.Record(result);
                }
            }
        }
        finally{if(!simulate && output.Count>0)store.PruneRuns(input.Project,book.Policy);}
        return [..output];
    }

    bool Permit(long project,int max,CancellationToken ct)
    {
        long now=Now,cutoff=now-TimeSpan.TicksPerMinute;
        var recent=rates.GetOrAdd(project,id=>new Queue<long>(store.Runs(id,ct,2000,cutoff).Reverse()
            .Where(x=>x.State is not (RuleState.Skipped or RuleState.Conflict or RuleState.Simulated)).Select(x=>x.Utc)));
        while(recent.TryPeek(out long first) && first<=cutoff)recent.Dequeue();
        if(recent.Count>=max)return false;
        recent.Enqueue(now);
        return true;
    }

    internal static string Code(Exception error)=>error switch
    {
        EngineeringException e=>e.Code,MediaException e=>e.Code,
        TimeoutException=>"timeout",UnauthorizedAccessException=>"access",
        FileNotFoundException or DirectoryNotFoundException=>"missing",
        InvalidDataException=>"unsafe",IOException=>"io",
        OperationCanceledException=>"cancelled",_=>"unexpected"
    };

    async Task<AutomationRun> Execute(AutomationTarget target,AutomationPolicy policy,AutomationSignal input,RulePlan plan,
        IProgress<WorkProgress>? progress,bool simulate,CancellationToken ct,Func<AutomationSignal,bool> publish)
    {
        var rule=plan.Rule;
        var elapsed=Stopwatch.StartNew();
        var id=AutomationRule.NewId();
        var work=new ExecutionContextInfo(target,policy,input,id,rule.Name,progress);
        string why=plan.Block;
        if(why=="" && plan.Actions.Length>0 && plan.Actions.All(x=>x.Problem!=""))why=plan.Actions[0].Problem;
        RuleState state=simulate?RuleState.Simulated:why==""?RuleState.Running:
            why is "ruleCycle" or "ruleConflict"?RuleState.Conflict:RuleState.Skipped;
        var steps=plan.Actions.Select(a=>new ActionLog(a.Step,a.Paths,
            a.Problem=="ruleConflict"?RuleState.Conflict:a.Problem!="" || why!=""?RuleState.Skipped:state,
            0,0,a.Problem!=""?a.Problem:why)).ToArray();
        var record=new AutomationRun(id,input.Project,rule.Id,rule.Name,input.Event,Now,input.Batch!,input.Lineage??[],
            state,plan.Decisions,plan.Permissions,steps,elapsed.ElapsedMilliseconds,why,rule.Enabled);
        if(simulate)return record;
        store.StartRun(record,rule);
        if(state!=RuleState.Running)return record;
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(rule.TimeoutSeconds),clock);
        using var linked=CancellationTokenSource.CreateLinkedTokenSource(ct,timeout.Token);
        var token=linked.Token;
        int next=0;
        try
        {
            for(;next<steps.Length;next++)
            {
                var action=plan.Actions[next];
                if(action.Problem!="")continue;
                var watch=Stopwatch.StartNew();
                for(int attempt=1;;attempt++)
                {
                    token.ThrowIfCancellationRequested();
                    steps[next]=steps[next] with {Attempts=attempt};
                    try
                    {
                        var result=await effects.ExecuteAsync(work,action,token);
                        bool limit=false;
                        foreach(var follow in result.Events??[])if(!publish(follow))limit=true;
                        steps[next]=steps[next] with {State=result.Skip==""?RuleState.Completed:RuleState.Skipped,
                            Reason=limit?"eventLimit":result.Skip,Result=result.Result,Output=result.Output,
                            ElapsedMs=watch.ElapsedMilliseconds};
                        break;
                    }
                    catch(Exception e) when(action.Step.RetrySafe && attempt<=rule.Retries && Transient(e))
                    {
                        home.Log("auto-retry",e);
                        await Task.Delay(TimeSpan.FromMilliseconds(250*(1<<(attempt-1))),clock,token);
                    }
                }
                if(next+1<steps.Length)store.UpdateRun(record with {ElapsedMs=elapsed.ElapsedMilliseconds});
            }
            state=steps.Any(x=>x.State==RuleState.Completed)?RuleState.Completed:RuleState.Skipped;
            why=steps.FirstOrDefault(x=>x.Reason!="")?.Reason??"";
        }
        catch(OperationCanceledException)
        {
            state=timeout.IsCancellationRequested && !ct.IsCancellationRequested?RuleState.Timeout:RuleState.Cancelled;
            why=state==RuleState.Timeout?"timeout":"cancelled";
        }
        catch(Exception ex)
        {
            home.Log("auto-action",ex);state=RuleState.Failed;why=Code(ex);
        }
        for(int i=next;i<steps.Length;i++)
            if(steps[i].State==RuleState.Running)steps[i]=steps[i] with {State=i==next?state:RuleState.Skipped,Reason=i==next?why:"previousFailure"};
        record=record with {ElapsedMs=elapsed.ElapsedMilliseconds,Reason=why,State=state};
        store.UpdateRun(record);
        return record;
    }

    static bool Transient(Exception exception)=>exception switch
    {
        EngineeringException e=>e.Code is "io" or "busy" or "changed",
        MediaException e=>e.Code is "io" or "busy" or "timeout",
        IOException or TimeoutException=>true,_=>false
    };
}
