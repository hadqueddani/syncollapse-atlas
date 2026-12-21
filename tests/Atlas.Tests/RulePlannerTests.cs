using Atlas.Core;
using Atlas.Engineering;
using static Atlas.Tests.AutomationTests;
using static Atlas.Tests.EngineeringBuildTests;

namespace Atlas.Tests;

public sealed class RulePlannerTests
{
    static CancellationToken Ct=>TestContext.Current.CancellationToken;
    static AutomationRule Active(AutomationEvent when,AutoAction action,int priority=50)=>
        Rule(when:when,action:action) with {Enabled=true,Priority=priority};
    static RuleBook Book(params AutomationRule[] rules)=>new(new(),rules.Select(x=>new ScheduledRule(x)).ToArray());

    [Fact]
    public void ConflictsHaveDeterministicPriorityAndLineageBlocksCycles()
    {
        var first=Active(AutomationEvent.Manual,AutoAction.Snapshot,75);
        var second=Active(AutomationEvent.Manual,AutoAction.Snapshot);
        var book=Book(second,first);
        var signal=AutomationSignal.For(11,AutomationEvent.Manual);
        var plans=RulePlanner.Plan(book,signal,Units.Now,true,Ct);
        Assert.Equal(first.Id,plans[0].Rule.Id);
        Assert.False(plans[0].Conflict);
        Assert.True(plans[1].Conflict);
        Assert.Equal("recursion",RulePlanner.Plan(book,signal with {Lineage=[first.Id]},Units.Now,false,Ct)[0].Block);
        var cyclic=Book(Active(AutomationEvent.Scanned,AutoAction.Backup),
            Active(AutomationEvent.BackupFinished,AutoAction.Scan),first);
        Assert.Equal(2,RulePlanner.Cycles(cyclic.Entries.Select(s=>s.Rule)).Count);
        var direct=Active(AutomationEvent.Converted,AutoAction.ConvertCopy) with {Then=[new(AutoAction.ConvertCopy,"Game Textures")]};
        Assert.Contains(direct.Id,RulePlanner.Cycles([direct]));
        Assert.ThrowsAny<OperationCanceledException>(()=>RulePlanner.Plan(book,signal,Units.Now,true,new(true)));
    }

    [Fact]
    public void SimulationShowsDisabledDraftFilesAndAccessButNeverEnablesIt()
    {
        var draft=Rule(when:AutomationEvent.FileAdded,action:AutoAction.ConvertCopy,parameter:"Game Textures");
        var signal=AutomationSignal.For(30,AutomationEvent.FileAdded,new AutomationFacts("Assets/A.png"),
            new AutomationFacts("Assets/B.wav"));
        var book=Book(draft) with {Policy=new(Output:"D:/target")};
        Assert.Empty(RulePlanner.Plan(book,signal,Units.Now,false,Ct));
        var direct=signal with { Target=draft.Id };
        var blocked=Assert.Single(RulePlanner.Plan(book,direct,Units.Now,false,Ct));
        Assert.Equal("disabled",blocked.Block);
        var preview=Assert.Single(RulePlanner.Plan(book,direct,Units.Now,true,Ct));
        Assert.False(preview.Rule.Enabled);
        Assert.Contains(AccessScope.OutputFiles,preview.Permissions);
        Assert.Equal("Assets/A.png",Assert.Single(Assert.Single(preview.Actions,x=>x.Problem=="").Paths));
        Assert.Equal("Assets/B.wav",Assert.Single(Assert.Single(preview.Actions,x=>x.Problem=="unsupported").Paths));
        Assert.Throws<EngineeringException>(()=>RulePlanner.Plan(book,signal with {Items=[new("Library/Data.png")]},Units.Now,true,Ct));
    }

    [Fact]
    public void RuleBookSeedsOnceRequiresReviewAndRejectsCircularChangesAtomically()
    {
        using var lab=new Lab();var store=lab.Store;long id=lab.Project.Id;
        var preset=store.Rules(id,true).Entries;
        Assert.Equal(10,preset.Length);
        Assert.All(preset,s=>Assert.False(s.Rule.Enabled));
        var daily=preset.Single(x=>x.Rule.When==AutomationEvent.Schedule).Rule;
        var active=daily with {Enabled=true};
        Assert.Throws<EngineeringException>(()=>store.SaveRules(id,[active],false,Ct));
        store.SaveRules(id,[active],true,Ct);
        Assert.True(store.Rules(id,true).Entries.Single(x=>x.Rule.Id==daily.Id).Due>0);
        Assert.Throws<EngineeringException>(()=>store.SaveRules(id,[Active(AutomationEvent.Scanned,AutoAction.Backup),
            Active(AutomationEvent.BackupFinished,AutoAction.Scan)],true,Ct));
        Assert.Equal(10,store.Rules(id).Entries.Length);
        var imported=Rule() with {Origin=RuleOrigin.Imported,Enabled=true};
        Assert.Throws<EngineeringException>(()=>store.SaveRules(id,[imported],true,Ct));
        store.SaveRules(id,[imported with {Enabled=false}],false,Ct);
        store.SaveRules(id,[imported],true,Ct);
        Assert.Throws<EngineeringException>(()=>store.DeleteRule(id,imported,false));
        store.DeleteRule(id,imported,true);
        Assert.Equal(10,store.Rules(id,true).Entries.Length);
        Assert.ThrowsAny<InvalidDataException>(()=>store.SaveAutomationPolicy(lab.Project,new(Output:lab.Project.Root)));
        store.SaveAutomationPolicy(lab.Project,new(lab.F.Destination));
        Assert.Equal(lab.F.Destination,store.Rules(id).Policy.Output);
    }

    [Fact]
    public async Task MigratedCaptureAndSnapshotIdentifiersCannotBeReusedAfterPruning()
    {
        using var lab=new Lab();
        var c=new PerformanceSessions(lab.Store);
        var first=await c.ImportAsync(lab.Project,lab.F.Put("Frame.json",Json(PerformanceTests.Header,
            PerformanceTests.Packet(0,100,_=>16000))),Ct);
        var snapshot=await ProjectDiffTests.Versions(lab).CaptureAsync(lab.Project,"Initial",new(),null,Ct,
            evidence:new(Performance:first.Id));
        using(var db=lab.Store.Open())db.Execute("""
            DROP TABLE identifiers;
            DROP TABLE rules;
            DROP TABLE automation;
            DROP TABLE requests;
            DROP TABLE runs;
            PRAGMA user_version=4;
            """);
        var migrated=new EngineeringStore(lab.Home);
        migrated.RemoveSessions(lab.Project.Id,[new(first.Id,0,first.Header.Utc,first.Digest)],Ct);
        var second=await new PerformanceSessions(migrated).ImportAsync(lab.Project,lab.F.Put("Second.json",
            Json(PerformanceTests.Header,PerformanceTests.Packet(0,100,_=>20000))),Ct);
        Assert.True(second.Id>first.Id);
        Assert.Null(migrated.FindCapture(lab.Project.Id,EvidenceKind.Performance,first.Id));
        await migrated.RemoveSnapshotsAsync(lab.Project.Id,[snapshot],true,Ct);
        var next=await ProjectDiffTests.Versions(lab).CaptureAsync(lab.Project,"Next",new(),null,Ct);
        Assert.True(next.Id>snapshot.Id);
    }
}
