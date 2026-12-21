using Atlas.Analytics;
using Atlas.Core;
using Atlas.Engineering;
using Atlas.Infrastructure;
using static Atlas.Tests.EngineeringBuildTests;
using static Atlas.Tests.EngineeringRuleTests;

namespace Atlas.Tests;

public class EngineeringExecutionTests
{
    static CancellationToken Ct=>TestContext.Current.CancellationToken;
    sealed class Synchronous(Action<WorkProgress> report) : IProgress<WorkProgress>
    {
        public void Report(WorkProgress value)=>report(value);
    }

    static OptimizationExecutor Executor(Lab lab)=>new(lab.Store,lab.Catalog,lab.Home,Analysis(lab),new(lab.Catalog,new(),new()));

    static async Task<(Project Project,OptimizationPlan Plan)> Plan(Lab lab)
    {
        lab.F.Put("Temp/uno.bin","original");
        lab.F.Put("Logs/dos.txt","report");
        lab.F.Put("Temp/UnityLockfile","");
        lab.F.Put("Temp/ignore.meta","unchanged");
        lab.F.Put("Temp/.git/HEAD","ignored");
        var project=await Scan(lab);
        var input=new AnalysisRequest(OptimizationProfile.Defaults[9],PlatformProfile.Defaults[0],new());
        var report=await Analysis(lab).RunAsync(project,new(),input,Ct);
        Assert.Equal(2,report.Items.Length);
        var plan=OptimizationPlanner.Make(report,report.Items.Select(x=>x.Id),Ct);
        Assert.True(plan.Ready);
        Assert.Equal(14,plan.AuthorizedScope.Local);
        return(project,plan);
    }

    [Fact]
    public async Task AllBackupsPrecedeConfirmationAndUndoIsIndividualAndIdempotent()
    {
        using var lab=new Lab();
        var (p,plan)=await Plan(lab);
        var service=Executor(lab);
        var reviewed=await service.PrepareAsync(p,plan,null,Ct);
        Assert.Equal(14,reviewed.BackedUp);
        Assert.Equal(2,Directory.GetFiles(service.RecoveryFolder(plan.Id),"*.bin").Length);
        Assert.Equal(ActionState.Prepared,reviewed.State);
        await Assert.ThrowsAsync<EngineeringException>(()=>service.ApplyLocalAsync(p,plan.Id,"",null,Ct));
        Assert.All(plan.Steps,s=>Assert.True(File.Exists(Path.Combine(p.Root,s.Path))));
        var applied=await service.ApplyLocalAsync(p,plan.Id,plan.Id,null,Ct);
        Assert.Equal(ActionState.Applied,applied.State);
        Assert.Equal(14,applied.ActualLocal);
        Assert.All(plan.Steps,s=>Assert.False(File.Exists(Path.Combine(p.Root,s.Path))));
        Assert.True(File.Exists(Path.Combine(p.Root,"Temp/ignore.meta")));
        Assert.True(File.Exists(Path.Combine(p.Root,"Temp/UnityLockfile")));
        Assert.True(File.Exists(Path.Combine(p.Root,"Temp/.git/HEAD")));
        await Assert.ThrowsAsync<EngineeringException>(()=>service.ApplyLocalAsync(p,plan.Id,plan.Id,null,Ct));
        var partial=await service.RestoreAsync(p,plan.Id,true,Ct,"Temp/uno.bin");
        Assert.Equal(ActionState.PartlyRestored,partial.State);
        Assert.Equal(6,partial.ActualLocal);
        Assert.Equal("original",File.ReadAllText(Path.Combine(p.Root,"Temp/uno.bin")));
        var restored=await service.RestoreAsync(p,plan.Id,true,Ct);
        Assert.Equal(0,restored.ActualLocal);
        Assert.Equal(ActionState.Restored,restored.State);
        Assert.Equal("report",File.ReadAllText(Path.Combine(p.Root,"Logs/dos.txt")));
        Assert.Equal(14,restored.AppliedResults!.Sum(x=>x.ActualLocal));
        Assert.Contains(restored.Events!,s=>s.State==ActionState.Applying);
        Assert.Contains(restored.Events!,s=>s.State==ActionState.PartlyRestored);
        Assert.Single(lab.Store.HistoryOfActions(p.Id));
        Assert.NotNull(lab.Catalog.FileAt(p.Id,"Logs/dos.txt"));
    }

    [Fact]
    public async Task SameLengthSameTimestampChangeBlocksPlanBeforeDeletion()
    {
        using var lab=new Lab();
        var (p,plan)=await Plan(lab);
        var service=Executor(lab);
        await service.PrepareAsync(p,plan,null,Ct);
        string path=Path.Combine(p.Root,"Temp/uno.bin");
        DateTime time=File.GetLastWriteTimeUtc(path);
        File.WriteAllText(path,"modified");
        File.SetLastWriteTimeUtc(path,time);
        var failure=await Assert.ThrowsAsync<EngineeringException>(()=>service.ApplyLocalAsync(p,plan.Id,plan.Id,null,Ct));
        Assert.Equal("changed",failure.Code);
        Assert.Equal("modified",File.ReadAllText(path));
        Assert.True(File.Exists(Path.Combine(p.Root,"Logs/dos.txt")));
        Assert.Equal(ActionState.Failed,lab.Store.Action(p.Id,plan.Id).State);
    }

    [Fact]
    public async Task ChangedBackupBlocksApplyAndLocksBlockPreparation()
    {
        using var lab=new Lab();
        var (p,plan)=await Plan(lab);
        var service=Executor(lab);
        using(var locked=File.Open(Path.Combine(p.Root,"Temp/uno.bin"),FileMode.Open,FileAccess.Read,FileShare.None))
            await Assert.ThrowsAnyAsync<IOException>(()=>service.PrepareAsync(p,plan,null,Ct));
        plan=plan with {Id=Guid.NewGuid().ToString("N")};
        await service.PrepareAsync(p,plan,null,Ct);
        File.WriteAllText(Directory.GetFiles(service.RecoveryFolder(plan.Id),"*.bin").First(),"bad");
        await Assert.ThrowsAsync<EngineeringException>(()=>service.ApplyLocalAsync(p,plan.Id,plan.Id,null,Ct));
        Assert.All(plan.Steps,s=>Assert.True(File.Exists(Path.Combine(p.Root,s.Path))));
    }

    [Fact]
    public async Task CancellationAfterFirstMoveRollsTheWholeBatchBack()
    {
        using var lab=new Lab();
        var (p,plan)=await Plan(lab);
        var service=Executor(lab);
        await service.PrepareAsync(p,plan,null,Ct);
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var signal=new Synchronous(x=> {if (x.Stage=="quarantine" && x.Done==1) stop.Cancel();});
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>service.ApplyLocalAsync(p,plan.Id,plan.Id,null,stop.Token,signal));
        Assert.Equal(ActionState.Restored,lab.Store.Action(p.Id,plan.Id).State);
        foreach(var s in plan.Steps) Assert.Equal(s.Signature!.Hash,await Streams.HashAsync(Path.Combine(p.Root,s.Path),Ct));
    }

    [Fact]
    public async Task InterruptionSurvivesRestartAndRestoreRefusesNewerContent()
    {
        using var lab=new Lab();
        var (p,plan)=await Plan(lab);
        var job=await Executor(lab).PrepareAsync(p,plan,null,Ct);
        lab.Store.Record(job,ActionState.Applying);
        var first=plan.Steps[0];
        var partial=Path.Combine(p.Root,RelativePath.Parent(first.Path),".atlas-smart-"+plan.Id+"-0.pending");
        File.Move(Path.Combine(p.Root,first.Path),partial);
        var reopened=new EngineeringStore(lab.Home);
        Assert.Equal(1,reopened.MarkInterrupted());
        var interrupted=reopened.Action(p.Id,plan.Id);
        Assert.Equal(ActionState.Interrupted,interrupted.State);
        Assert.Equal(ActionState.Interrupted,interrupted.Events![^1].State);
        Assert.Equal(interrupted.Utc,interrupted.Events![^1].Utc);
        Assert.Equal(0,reopened.MarkInterrupted());
        var executor=Executor(lab);
        var result=await executor.RestoreAsync(p,plan.Id,true,Ct);
        Assert.Equal(ActionState.Restored,result.State);
        Assert.False(File.Exists(partial));
        var (updated,newPlan)=await Plan(lab);
        await executor.PrepareAsync(updated,newPlan,null,Ct);
        await executor.ApplyLocalAsync(updated,newPlan.Id,newPlan.Id,null,Ct);
        var newPath=lab.F.Put("Temp/uno.bin","belonging to the user");
        await Assert.ThrowsAsync<EngineeringException>(()=>executor.RestoreAsync(updated,newPlan.Id,true,Ct));
        Assert.Equal("belonging to the user",File.ReadAllText(newPath));
    }

    [Fact]
    public async Task RestartCancelsUnapprovedBatchAndPreservesOtherJournalEntries()
    {
        using var lab=new Lab();
        var (p,plan)=await Plan(lab);
        var job=await Executor(lab).PrepareAsync(p,plan,null,Ct);
        using(var db=lab.Store.Open())
            db.Execute("INSERT INTO actions VALUES($id,$p,0,'Restoring','{')",null,
                ("$id",Guid.NewGuid().ToString("N")),("$p",p.Id));
        var reopened=new EngineeringStore(lab.Home);
        Assert.Equal(1,reopened.MarkInterrupted());
        Assert.Equal(0,reopened.MarkInterrupted());
        var stopped=reopened.Action(p.Id,job.Plan.Id);
        Assert.Equal(ActionState.Cancelled,stopped.State);
        Assert.Equal(ActionState.Cancelled,stopped.Events![^1].State);
        Assert.Contains(reopened.HistoryOfActions(p.Id),h=>h.State==ActionState.NeedsReview);
        Assert.All(plan.Steps,s=>Assert.True(File.Exists(Path.Combine(p.Root,s.Path))));
    }

    [Fact]
    public async Task EscapeOrChangedIndexIsRejected()
    {
        using var lab=new Lab();
        var (p,plan)=await Plan(lab);
        var service=Executor(lab);
        var bad=plan with {Steps=[plan.Steps.First() with {Path="Assets/Wave.cs"}]};
        await Assert.ThrowsAsync<EngineeringException>(()=>service.PrepareAsync(p,bad,null,Ct));
        await Scan(lab);
        await Assert.ThrowsAsync<EngineeringException>(()=>service.PrepareAsync(p,plan,null,Ct));
        Assert.Equal("class Wave {}",File.ReadAllText(Path.Combine(p.Root,"Assets/Wave.cs")));
    }
}
