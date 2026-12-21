using Atlas.Core;
using Atlas.Engineering;
using static Atlas.Tests.EngineeringBuildTests;
using static Atlas.Tests.AutomationTests;

namespace Atlas.Tests;

public sealed class AutomationEngineTests
{
    static CancellationToken Ct=>TestContext.Current.CancellationToken;
    sealed class Host:IAutomationEffects
    {
        public int Executed,Failures,Active,Peak;
        public int Wait=10;
        public TaskCompletionSource Started=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<AutomationSignal> InspectAsync(AutomationTarget target,AutomationSignal input,AutomationRule[] rules,
            CancellationToken ct,IProgress<WorkProgress>? progress)=>Task.FromResult(input);
        public async Task<StepReceipt> ExecuteAsync(ExecutionContextInfo context,ActionPlan action,CancellationToken ct)
        {
            var active=Interlocked.Increment(ref Active);
            try
            {
                Started.TrySetResult();
                Peak=Math.Max(Peak,active);
                int index=Interlocked.Increment(ref Executed);
                await Task.Delay(Wait,ct);
                if(index<=Failures)throw new IOException("temporary");
                if(action.Step.Action==AutoAction.Scan)return new(Events:[AutomationSignal.For(context.Target.Project.Id,AutomationEvent.Scanned)]);
                return new("done");
            }
            finally{Interlocked.Decrement(ref Active);}
        }
    }
    static AutomationEngine Engine(Lab lab,Host host,params AutomationRule[] rules)
    {
        var id=lab.Project.Id;
        lab.Store.Rules(id,true);
        lab.Store.SaveRules(id,rules,true,Ct);
        return new(lab.Store,lab.Home,host);
    }
    static AutomationTarget Target(Lab lab)=>new(lab.Project,new());
    static AutomationSignal Manual(Lab lab)=>AutomationSignal.For(lab.Project.Id,AutomationEvent.Manual);

    [Fact]
    public async Task DryRunNeverInvokesEffectsAndRealRunRetriesReadOnlyWorkWithAuditTrail()
    {
        using var lab=new Lab();var host=new Host{Failures=1};
        var scan=Rule(action:AutoAction.Scan) with {Enabled=true,Retries=2};
        var mark=Rule(when:AutomationEvent.Scanned,action:AutoAction.Log) with {Enabled=true};
        var service=Engine(lab,host,scan,mark);
        var dry=await service.DispatchAsync(Target(lab),Manual(lab),Ct,simulate:true);
        Assert.Equal(RuleState.Simulated,Assert.Single(dry).State);
        Assert.Equal(0,host.Executed);
        Assert.Empty(lab.Store.Runs(lab.Project.Id,Ct));
        var runs=await service.DispatchAsync(Target(lab),Manual(lab),Ct);
        Assert.Equal(2,runs.Length);
        Assert.Equal(3,host.Executed);
        Assert.Equal(scan.Id,Assert.Single(runs[1].Lineage));
        Assert.Equal(runs[0].Batch,runs[1].Batch);
        var stored=lab.Store.RunDetail(lab.Project.Id,runs[0].Id);
        Assert.Equal(2,Assert.Single(stored.Actions).Attempts);
        Assert.Equal(RuleState.Completed,stored.State);
        Assert.Equal("cooldown",Assert.Single(await service.DispatchAsync(Target(lab),Manual(lab),Ct)).Reason);
        Assert.Equal(3,host.Executed);
    }

    [Fact]
    public async Task RequestsAreBoundedAndCoalescedWithOnlyOneWorkerPerProject()
    {
        using var lab=new Lab();var host=new Host{Wait=15};
        var rules=Rule(action:AutoAction.Review) with {Enabled=true,CooldownSeconds=0};
        var service=Engine(lab,host,rules);
        var config=new AutomationPolicy(History:10,PerMinute:11);
        lab.Store.SaveAutomationPolicy(lab.Project,config);
        var all=await Task.WhenAll(Enumerable.Range(0,14).Select(_=>service.DispatchAsync(Target(lab),Manual(lab),Ct)));
        Assert.Equal(1,host.Peak);
        Assert.Equal(11,host.Executed);
        Assert.Equal(3,all.Count(list=>Assert.Single(list).Reason=="rateLimit"));
        Assert.Equal(10,lab.Store.Runs(lab.Project.Id,Ct).Length);
        var plan=new ActionPlan(new(AutoAction.Review),["Assets/Wave.cs"]);
        int Request()=>lab.Store.RequestReview(lab.Project.Id,all[0][0].Id,plan,config,Ct);
        Assert.Equal(1,Request());
        Assert.Equal(0,Request());
        var item=Assert.Single(lab.Store.Requests(lab.Project.Id,Ct));
        lab.Store.Acknowledge(item);
        Assert.Empty(lab.Store.Requests(lab.Project.Id,Ct));
    }

    [Fact]
    public async Task FailedMutationsNeverRepeatAndInterruptedRunsAreNotReplayed()
    {
        using var lab=new Lab();var host=new Host{Failures=5};
        var active=Rule(action:AutoAction.Snapshot) with {Enabled=true,Retries=5};
        var service=Engine(lab,host,active);
        var run=Assert.Single(await service.DispatchAsync(Target(lab),Manual(lab),Ct));
        Assert.Equal(RuleState.Failed,run.State);
        Assert.Equal(1,host.Executed);
        var interrupted=run with {Id=AutomationRule.NewId(),State=RuleState.Running};
        lab.Store.StartRun(interrupted,active);
        Assert.Equal(1,new EngineeringStore(lab.Home).RecoverAutomations());
        Assert.Equal(RuleState.Interrupted,lab.Store.RunDetail(lab.Project.Id,interrupted.Id).State);
        Assert.Equal(0,lab.Store.RecoverAutomations());
        Assert.Equal(1,host.Executed);
    }

    [Fact]
    public async Task CancellationAndTimeoutAreSeparateAndReleaseTheLock()
    {
        using var lab=new Lab();var host=new Host{Wait=5000};
        var active=Rule() with {Enabled=true,TimeoutSeconds=1,CooldownSeconds=0};
        var service=Engine(lab,host,active);
        using var cancel=CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var running=service.DispatchAsync(Target(lab),Manual(lab),cancel.Token);
        await host.Started.Task.WaitAsync(Ct);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>running);
        Assert.Equal(RuleState.Cancelled,Assert.Single(lab.Store.Runs(lab.Project.Id,Ct)).State);
        var timed=Assert.Single(await service.DispatchAsync(Target(lab),Manual(lab),Ct));
        Assert.Equal(RuleState.Timeout,timed.State);
        Assert.Equal("timeout",timed.Reason);
        Assert.Equal(0,host.Active);
    }

    [Fact]
    public void ScheduleClaimsEachSlotOnceAndRearmsAfterInput()
    {
        using var lab=new Lab();
        var id=lab.Project.Id;
        var clock=new AutomationSchedule(lab.Store);
        var utc=Units.Now;
        AutomationRule Scheduled(Cadence cadence)=>Rule(when:AutomationEvent.Schedule) with
            {Schedule=new(cadence,IntervalMinutes:2,IdleMinutes:5),Enabled=true};
        var startup=Scheduled(Cadence.Startup);
        var idle=Scheduled(Cadence.Idle);
        var interval=Scheduled(Cadence.Interval);
        lab.Store.Rules(id,true);
        lab.Store.SaveRules(id,[startup,idle,interval],true,Ct,utc);
        var old=lab.Store.Rules(id);
        string? One(long minutes,int idleMinutes)=>Assert.Single(clock.Due(id,old,utc+minutes*TimeSpan.TicksPerMinute,
            TimeSpan.FromMinutes(idleMinutes),true,Ct)).Target;
        Assert.Equal(startup.Id,One(0,0));
        Assert.Equal(interval.Id,One(2,0));
        Assert.Equal(idle.Id,One(2,7));
        Assert.Empty(clock.Due(id,old,utc+2*TimeSpan.TicksPerMinute,TimeSpan.FromMinutes(10),true,Ct));
        Assert.Empty(clock.Due(id,old,utc+2*TimeSpan.TicksPerMinute,TimeSpan.Zero,true,Ct));
        Assert.Equal(idle.Id,One(2,10));
        Assert.Equal(utc+4*TimeSpan.TicksPerMinute,lab.Store.Rules(id).Entries.Single(s=>s.Rule.Id==interval.Id).Due);
    }

    [Fact]
    public void TenThousandEventsDebounceSuppressAndGroupByProject()
    {
        var input=new AutomationInbox();var now=Units.Now;
        input.Suppress(["Assets/Output.png"],now+TimeSpan.TicksPerMinute);
        input.Add(AutomationEvent.FileAdded,new("Assets/Output.png"),now);
        for(int i=0;i<10000;i++)
        {
            var facts=new AutomationFacts($"Assets/Imported/{i%2000}.png");
            input.Add(i<2000?AutomationEvent.FileAdded:AutomationEvent.FileChanged,facts,now+i);
        }
        Assert.Equal(2000,input.Count);
        Assert.Empty(input.Take(1,now,new()));
        var batches=input.Take(1,now+TimeSpan.TicksPerMinute,new(),100);
        Assert.Equal(32,batches.Length);
        Assert.Equal(2000,batches.Sum(x=>x.Items.Length));
        Assert.All(batches,x=>Assert.Equal(AutomationEvent.FileAdded,x.Event));
        Assert.Equal(0,input.Count);
    }
}
