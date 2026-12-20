using Atlas.Core;
using Atlas.Infrastructure;
using Atlas.Optimizer;

namespace Atlas.Tests;

public sealed class OptimizerQueueTests
{
    static CancellationToken Ct=>MediaLab.Token;
    internal sealed class Observer(Action<MediaEvent> action):IProgress<MediaEvent>
    {
        public void Report(MediaEvent value)=>action(value);
    }
    internal static (OutputPlanner Planner,MediaTransaction Tx,MediaQueue Queue) Services(MediaLab lab,Func<string,long>? space=null)
    {
        var planner=new OutputPlanner(lab.State,space);
        var writer=new MediaTransaction(lab.State,lab.Db,planner,new(lab.Runner,lab.Probe,new(lab.Runner)));
        return (planner,writer,new(writer,lab.Db));
    }
    static async Task<MediaJob[]> Queue(MediaLab lab,params string[] paths)
    {
        var result=await lab.Catalog.AnalyzeAsync(paths,Capabilities.Native(),new(),Ct);
        Assert.Empty(result.Problems);
        var jobs=result.Files.Select(x=>MediaJob.New(x,Presets.Default(x))).ToArray();
        lab.Db.SaveJobs(jobs);
        return jobs;
    }
    static MediaPlan Review(MediaLab lab,OutputPlanner planner,OutputMode mode=OutputMode.External,int workers=2)
        =>planner.Prepare(lab.Db.Pending(),mode,new(Workers:workers,Destination:lab.Fixture.Destination),
            Capabilities.Native(),Ct);

    [Fact]
    public async Task ReplaceBindsConsentToOnePlanAndRecoversExactOriginal()
    {
        using var lab=new MediaLab();
        var (planner,tx,queue)=Services(lab);
        string src=lab.Png("Assets/a.png");
        var meta=lab.Fixture.Put("Assets/a.png.meta","guid: aaaa1111aaaa1111aaaa1111aaaa1111\nTextureImporter:\n  textureType: 0");
        var identity=await Streams.HashAsync(meta,Ct);
        var job=Assert.Single(await Queue(lab,src));
        var plan=Review(lab,planner,OutputMode.Replace);
        Assert.Null(plan.Jobs.Single().Error);
        Assert.Equal("consent",(await Assert.ThrowsAsync<MediaException>(()=>queue.RunAsync(plan,null,Ct))).Code);
        Assert.Equal("consent",(await Assert.ThrowsAsync<MediaException>(()=>queue.RunAsync(plan,null,Ct,"wrong"))).Code);
        Assert.Equal(job.Source.Sha256,await Streams.HashAsync(src,Ct));
        var summary=await queue.RunAsync(plan,null,Ct,plan.Batch);
        var saved=Assert.Single(lab.Db.History());
        Assert.True(saved.Verified,saved.Error);
        Assert.Equal(1,summary.Processed);
        Assert.Equal(saved.Backup,saved.Original);
        Assert.Equal(job.Source.Sha256,await Streams.HashAsync(saved.Backup!,Ct));
        Assert.Equal(saved.Result!.Sha256,await Streams.HashAsync(src,Ct));
        Assert.NotEqual(job.Source.Sha256,saved.Result.Sha256);
        Assert.Equal(identity,await Streams.HashAsync(meta,Ct));
        Assert.Equal("expired",(await Assert.ThrowsAsync<MediaException>(()=>queue.RunAsync(plan,null,Ct,plan.Batch))).Code);
        string restored=await tx.RecoverCopyAsync(saved.Id,lab.Fixture.Destination,Ct);
        string copy=await tx.RecoverCopyAsync(saved.Id,lab.Fixture.Destination,Ct);
        Assert.NotEqual(restored,copy);
        Assert.Equal(job.Source.Sha256,await Streams.HashAsync(restored,Ct));
        Assert.Equal(job.Source.Sha256,await Streams.HashAsync(copy,Ct));
        File.AppendAllText(saved.Backup!,"damage");
        Assert.Equal("backup",(await Assert.ThrowsAsync<MediaException>(()=>tx.RecoverCopyAsync(saved.Id,lab.Fixture.Destination,Ct))).Code);
        Assert.Equal(2,Directory.GetFiles(lab.Fixture.Destination).Length);
    }

    [Fact]
    public async Task DamagedRecoveryFileBeforePublicationPreventsReplacement()
    {
        using var lab=new MediaLab();
        var (planner,_,queue)=Services(lab);
        var src=lab.Png("Assets/race.png");
        var meta=lab.Fixture.Put("Assets/race.png.meta","guid: aaaa1111aaaa1111aaaa1111aaaa1111\n");
        var job=Assert.Single(await Queue(lab,src));
        var plan=Review(lab,planner,OutputMode.Replace);
        bool changed=false;
        var result=await queue.RunAsync(plan,new Observer(e=>
        {
            if(e.Stage!="publishing")return;
            var backup=planner.BackupPath(job);
            var bytes=File.ReadAllBytes(backup);
            bytes[^1]^=1; // Keep the exact length.
            File.WriteAllBytes(backup,bytes);
            changed=true;
        }),Ct,plan.Batch);
        Assert.True(changed);
        Assert.Equal(1,result.Failed);
        var record=Assert.Single(lab.Db.History());
        Assert.Equal("backup",record.Error);
        Assert.False(record.Verified);
        Assert.Equal(job.Source.Sha256,await Streams.HashAsync(src,Ct));
        Assert.Equal(job.Source.Unity.MetaHash,await Streams.HashAsync(meta,Ct));
        Assert.False(File.Exists(plan.Jobs[0].Temp));
    }

    [Fact]
    public async Task ChangedSidecarsLockedSourcesLowSpaceAndLateCollisionsAreSafe()
    {
        using var lab=new MediaLab();
        var (planner,_,queue)=Services(lab);
        var src=lab.Png("Assets/a.png");
        var meta=lab.Fixture.Put("Assets/a.png.meta","guid: 123456789abcdef0123456789abcdef0\n");
        var second=lab.Png("Assets/b.png");
        var third=lab.Png("Assets/b/B.png");
        var jobs=await Queue(lab,src,second,third);
        var low=Review(lab,Services(lab,_=>1024).Planner);
        Assert.All(low.Jobs,j=>Assert.Equal("space",j.Error));
        var sibling=Review(lab,planner,OutputMode.Sibling);
        Assert.EndsWith("a-atlas.png",sibling.Jobs[0].Output);
        var external=Review(lab,planner);
        Assert.Equal(3,external.Jobs.Select(j=>j.Output).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal("sidecar",Review(lab,planner,OutputMode.Replace).Jobs.Single(j=>j.Source.Path==second).Error);
        var conflict=external.Jobs.Single(j=>j.Source.Path==third).Output!;
        File.WriteAllText(conflict,"reserved");
        File.AppendAllText(meta,"TextureImporter:\n  sRGBTexture: 0\n");
        using(var locked=File.Open(second,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
        {
            var summary=await queue.RunAsync(external,null,Ct);
            Assert.Equal(3,summary.Failed);
        }
        Assert.Contains(lab.Db.History(),j=>j.Error=="changed");
        Assert.Equal("reserved",File.ReadAllText(conflict));
        Assert.Single(Directory.GetFiles(lab.Fixture.Destination));
        foreach(var job in jobs)Assert.Equal(job.Source.Sha256,await Streams.HashAsync(job.Source.Path,Ct));
        var retry=Assert.Single(await Queue(lab,second));
        var newPlan=Review(lab,planner,OutputMode.Sibling);
        Assert.Equal(1,(await queue.RunAsync(newPlan,null,Ct)).Processed);
        Assert.Equal(3,lab.Db.Statistics().Failed);
        Assert.Equal(1,lab.Db.Statistics().Completed);
        Assert.True(lab.Db.Get(retry.Id)!.Verified);
    }

    [Fact]
    public async Task RecoveryIgnoresImpostorAtFormerStagingPathAndRepositoryMetadata()
    {
        using var lab=new MediaLab();
        var (planner,tx,queue)=Services(lab);
        var src=lab.Png("Assets/keep.png");
        var job=Assert.Single(await Queue(lab,src));
        var hidden=Directory.CreateDirectory(Path.Combine(lab.Fixture.Destination,".GIT","objects")).FullName;
        var blocked=planner.Prepare([job],OutputMode.External,new(Destination:hidden),Capabilities.Native(),Ct);
        Assert.Equal("unsafe",blocked.Jobs.Single().Error);
        await Assert.ThrowsAsync<MediaException>(()=>new MediaExchange(lab.State).ReportAsync([job],hidden,false,Ct));
        var first=Review(lab,planner).Jobs.Single();
        using(var file=new StagingFile(first.Temp!))
        {
            first=first with {TempIdentity=file.Identity,Status=MediaStatus.Running};
            file.Writer.Write("partial"u8);
        }
        lab.Db.Save(first);
        File.Move(first.Temp!,first.Temp+".moved");
        File.WriteAllText(first.Temp!,"unrelated replacement");
        Assert.Equal(1,await tx.RecoverAsync(Ct));
        Assert.Equal("unrelated replacement",File.ReadAllText(first.Temp!));
        Assert.Equal("partial",File.ReadAllText(first.Temp+".moved"));
        Assert.Equal(first.Source.Sha256,await Streams.HashAsync(src,Ct));
        var second=Assert.Single(await Queue(lab,src));
        var plan=Review(lab,planner);
        var taken=plan.Jobs.Single().Temp!;
        var summary=await queue.RunAsync(plan,new Observer(x=>
        {
            if(x.Stage=="checking")File.WriteAllText(taken,"created after review");
        }),Ct);
        Assert.Equal(1,summary.Failed);
        Assert.False(lab.Db.Get(second.Id)!.Verified);
        Assert.Equal("created after review",File.ReadAllText(taken));
    }

    [Fact]
    public async Task RestartDoesNotRepublishOrReapplyUnfinishedWork()
    {
        using var lab=new MediaLab();
        var (planner,tx,_)=Services(lab);
        var source=lab.Png("Assets/p.png");
        var src2=lab.Png("Assets/q.png");
        await Queue(lab,source,src2);
        var plan=Review(lab,planner);
        var one=plan.Jobs[0];
        var two=plan.Jobs[1];
        using(var reserve=new StagingFile(one.Temp!))
        {
            reserve.Writer.Write("interrupted"u8);
            one=one with {TempIdentity=reserve.Identity};
        }
        File.WriteAllText(two.Output!,"already published");
        var result=new MediaResult(two.Output!,17,await Streams.HashAsync(two.Output!,Ct),two.Source.Info,31,"test");
        lab.Db.Save(one with {Status=MediaStatus.Running});
        lab.Db.Save(two with {Status=MediaStatus.Publishing,Result=result});
        Assert.Equal(2,await tx.RecoverAsync(Ct));
        Assert.Equal(0,await tx.RecoverAsync(Ct));
        Assert.False(File.Exists(one.Temp));
        Assert.False(File.Exists(one.Output));
        Assert.Equal("already published",File.ReadAllText(two.Output!));
        Assert.Equal("published-check",lab.Db.Get(two.Id)!.Error);
        Assert.Empty(lab.Db.Pending());
        Assert.Equal(0,lab.Db.Statistics().Completed);
        Assert.All(lab.Db.History(),j=>Assert.Equal(MediaStatus.Interrupted,j.Status));
    }

    [Fact]
    public async Task PriorityPauseCancellationAndResumptionPreserveUnstartedJobs()
    {
        using var lab=new MediaLab();
        var (planner,_,queue)=Services(lab);
        var jobs=await Queue(lab,Enumerable.Range(0,8).Select(n=>lab.Png($"Assets/{n}.png",seed:n)).ToArray());
        lab.Db.Save(jobs[^1] with {Priority=10});
        var plan=Review(lab,planner,workers:1);
        var paused=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cts=CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var observer=new Observer(e=>
        {
            if(e.Stage=="checking")queue.Pause(true);
            if(e.Stage=="done")paused.TrySetResult(e.Id);
        });
        var work=queue.RunAsync(plan,observer,cts.Token);
        Assert.Equal(jobs[^1].Id,await paused.Task.WaitAsync(TimeSpan.FromSeconds(8),Ct));
        Assert.True(queue.Paused);
        await cts.CancelAsync();
        var summary=await work;
        Assert.Equal(7,summary.Pending);
        Assert.Equal(1,summary.Processed);
        Assert.Equal(7,lab.Db.Pending().Count);
        Assert.False(queue.Running);
        var again=Review(lab,planner,workers:1);
        var rest=await queue.RunAsync(again,new Observer(e=>
        {
            if(e.Stage=="checking" && e.Id==again.Jobs[0].Id)queue.Cancel(e.Id);
            if(e.Stage=="checking" && e.Id==again.Jobs[1].Id){queue.Pause(true);queue.Pause(false);}
        }),Ct);
        Assert.Equal(1,rest.Cancelled);
        Assert.Equal(6,rest.Processed);
        Assert.Empty(lab.Db.Pending());
        Assert.Empty(Directory.GetFiles(lab.Fixture.Destination,"*.pending*"));
    }
}

