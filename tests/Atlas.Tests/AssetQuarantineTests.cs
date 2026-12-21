using Atlas.Core;
using Atlas.Engineering;
using Atlas.Infrastructure;
using static Atlas.Tests.EngineeringBuildTests;
using static Atlas.Tests.AssetIntelligenceTests;

namespace Atlas.Tests;

public class AssetQuarantineTests
{
    static CancellationToken Ct=>TestContext.Current.CancellationToken;
    static OptimizationExecutor Executor(Lab lab)=>new(lab.Store,lab.Catalog,lab.Home,EngineeringRuleTests.Analysis(lab),new(lab.Catalog,new(),new()));
    sealed class Observer(Action<WorkProgress> report):IProgress<WorkProgress>{public void Report(WorkProgress p)=>report(p);}

    [Fact]
    public async Task ExplicitReviewBackupQuarantineAndPairedRestoreByEitherPath()
    {
        using var lab=new Lab();
        var file=Asset(lab,"Café/Verde.png",17,"original");
        var second=Asset(lab,"Café/Blue.png",18,"other");
        string full=Path.Combine(lab.Project.Root,file);
        string originalMeta=File.ReadAllText(full+".meta");
        var executor=Executor(lab);
        var graph=await Analyze(lab);
        var job=await executor.PrepareAssetsAsync(lab.Project,graph,[file,second],null,Ct);
        string id=job.Plan.Id;
        Assert.Equal(4,job.Plan.Steps.Length);
        Assert.True(job.BackedUp>0);
        Assert.True(File.Exists(full));
        var p=lab.Catalog.Get(lab.Project.Id)!;
        await Assert.ThrowsAsync<EngineeringException>(()=>executor.ApplyLocalAsync(p,id,"no",null,Ct));
        Assert.Equal(ActionState.Applied,(await executor.ApplyLocalAsync(p,id,id,null,Ct)).State);
        Assert.False(File.Exists(full));
        Assert.False(File.Exists(full+".meta"));
        await Assert.ThrowsAsync<EngineeringException>(()=>executor.ApplyLocalAsync(p,id,id,null,Ct));
        await Assert.ThrowsAsync<EngineeringException>(()=>executor.RestoreAsync(p,id,false,Ct));
        var partial=await executor.RestoreAsync(p,id,true,Ct,file+".meta");
        Assert.Equal(ActionState.PartlyRestored,partial.State);
        Assert.Equal(originalMeta,File.ReadAllText(full+".meta"));
        Assert.Equal("original",File.ReadAllText(full));
        Assert.False(File.Exists(Path.Combine(p.Root,second)));
        var restored=await executor.RestoreAsync(p,id,true,Ct);
        Assert.Equal(ActionState.Restored,restored.State);
        Assert.Equal("other",File.ReadAllText(Path.Combine(p.Root,second)));
    }

    [Fact]
    public async Task HiddenNewReferenceAndTamperedVaultBlockMutation()
    {
        using var lab=new Lab();
        var file=Asset(lab,"Idle.png",19,"original");
        var loader=Asset(lab,"Config.json",20,"{\"path\":\"Assets/Fake.png\"}");
        var graph=await Analyze(lab);
        var service=Executor(lab);
        var record=await service.PrepareAssetsAsync(lab.Project,graph,[file],null,Ct);
        var p=lab.Catalog.Get(lab.Project.Id)!;
        string path=Path.Combine(p.Root,loader);
        var time=File.GetLastWriteTimeUtc(path);
        File.WriteAllText(path,"{\"path\":\"Assets/Idle.png\"}");
        File.SetLastWriteTimeUtc(path,time);
        string id=record.Plan.Id;
        var ex=await Assert.ThrowsAsync<EngineeringException>(()=>service.ApplyLocalAsync(p,id,id,null,Ct));
        Assert.Equal("assetRisk",ex.Code);
        Assert.True(File.Exists(Path.Combine(p.Root,file)));
        await Assert.ThrowsAsync<EngineeringException>(()=>service.PrepareAssetsAsync(p,graph,[file],null,Ct));
        File.WriteAllText(path,"{}");
        record=await service.PrepareAssetsAsync(p,await Analyze(lab),[file],null,Ct);
        id=record.Plan.Id;
        File.WriteAllText(Path.Combine(service.RecoveryFolder(id),"00001.source.bin"),"bad");
        var err=await Assert.ThrowsAsync<EngineeringException>(()=>service.ApplyLocalAsync(lab.Catalog.Get(p.Id)!,id,id,null,Ct));
        Assert.Equal("verification",err.Code);
        Assert.True(File.Exists(Path.Combine(p.Root,file+".meta")));
    }

    [Fact]
    public async Task InterruptionBetweenFileAndSidecarRollsBackWithoutDiscardingProof()
    {
        using var lab=new Lab();
        var key=Asset(lab,"Signal.png",21,"original");
        var executor=Executor(lab);
        var job=await executor.PrepareAssetsAsync(lab.Project,await Analyze(lab),[key],null,Ct);
        var p=lab.Catalog.Get(lab.Project.Id)!;
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var progress=new Observer(work=>{if(work is {Stage:"quarantine",Done:1})stop.Cancel();});
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>executor.ApplyLocalAsync(p,job.Plan.Id,job.Plan.Id,null,stop.Token,progress));
        Assert.Equal("original",File.ReadAllText(Path.Combine(p.Root,key)));
        Assert.Equal(ActionState.Restored,lab.Store.Action(p.Id,job.Plan.Id).State);
        Assert.Contains("00000000000000000000000000000015",File.ReadAllText(Path.Combine(p.Root,key+".meta")));
    }

    [Fact]
    public async Task MissingAcknowledgementNeverMutatesAndGuidCollisionBlocksRecovery()
    {
        using var lab=new Lab();
        var file=Asset(lab,"Original.png",37,"original");
        var executor=Executor(lab);
        var record=await executor.PrepareAssetsAsync(lab.Project,await Analyze(lab),[file],null,Ct);
        string id=record.Plan.Id;
        var p=lab.Catalog.Get(lab.Project.Id)!;
        using(var locked=File.Open(lab.F.Put("Temp/UnityLockfile",""),FileMode.Open,FileAccess.ReadWrite,FileShare.None))
        {
            using var stop=CancellationTokenSource.CreateLinkedTokenSource(Ct);
            stop.CancelAfter(TimeSpan.FromSeconds(10));
            bool waiting=false;
            await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>executor.ApplyLocalAsync(p,id,id,null,stop.Token,
                new Observer(x=>{if(x.Stage=="editLease"){waiting=true;stop.Cancel();}})));
            Assert.True(waiting);
            Assert.True(File.Exists(Path.Combine(p.Root,file)));
        }
        record=await executor.PrepareAssetsAsync(p,await Analyze(lab),[file],null,Ct);
        id=record.Plan.Id;
        await executor.ApplyLocalAsync(lab.Catalog.Get(p.Id)!,id,id,null,Ct);
        Asset(lab,"Other.png",37,"other");
        Assert.Equal("ambiguousGuid",(await Assert.ThrowsAsync<EngineeringException>(()=>executor.RestoreAsync(p,id,true,Ct))).Code);
        Assert.False(File.Exists(Path.Combine(p.Root,file)));
    }
}
