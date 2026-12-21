using System.Text.RegularExpressions;
using Atlas.Desktop;
using Atlas.Engineering;
using Atlas.Infrastructure;
using Atlas.Storage;
using Atlas.Unity;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.Tests;

public class BuildWatchTests
{
    [Fact]
    public async Task NewUnityReportFeedsOneCombinedAutomationReportAcrossRestart()
    {
        var ct=TestContext.Current.CancellationToken;
        using var f=new Fixture();
        var sample=SampleTests.Sample;
        var lab=Environment.GetEnvironmentVariable("ATLAS_BUILD_WITNESS");
        string name=lab??"Engineering120";
        string build=Path.Combine(sample,"Atlas Reports","Harbor.build.json");
        string frames=Path.Combine(sample,"Atlas Reports","DevelopmentPlayer.performance.json");
        if(lab!=null)
        {
            Assert.Matches(new Regex(@"\AAtlas130[A-Za-z0-9_-]{1,36}\z"),lab);
            var root=SafeFileSystem.Child(SampleTests.Root,"artifacts/UnityLab/"+lab);
            Assert.True(File.Exists(SafeFileSystem.Child(root,".atlas-lab-only")));
            build=Assert.Single(Directory.GetFiles(SafeFileSystem.Child(root,"Library/SyncollapseAtlas"),"build-*.json"));
            frames=SafeFileSystem.Child(root,"player-performance.json");
        }
        // Publish unmodified reports into a fresh copy. A re-run never touches the original laboratory.
        string copy=Directory.CreateDirectory(Path.Combine(f.Home,name)).FullName;
        foreach(var file in SafeFileSystem.Walk(sample,ct))
        {
            string path=SafeFileSystem.Child(copy,file.Relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.Copy(SafeFileSystem.Child(sample,file.Relative),path);
        }
        using var app=App.BuildServices(new LocalState(f.State),new TestInteraction());
        var db=app.GetRequiredService<AtlasDatabase>();
        var project=db.Register(new ProjectProbe().Inspect(copy));
        var store=app.GetRequiredService<EngineeringStore>();
        var sessions=app.GetRequiredService<PerformanceSessions>();
        var sampleId=await sessions.ImportAsync(project,frames,ct);
        var timeline=await sessions.LoadAsync(sampleId,ct);
        Assert.True(timeline.Count>50);
        var rule=new AutomationRule(AutomationRule.NewId(),"Build receipts",AutomationEvent.BuildFinished,
            RuleTest.Always,[new(AutoAction.Report,"Summary")],Enabled:true);
        store.Rules(project.Id,true);
        store.SaveAutomationPolicy(project,new(f.Destination));
        store.SaveRules(project.Id,[rule],true,ct);
        var target=new AutomationTarget(project,new(),Selections:new(Performance:sampleId.Id));
        var monitor=app.GetRequiredService<AutomationMonitor>();
        await monitor.RefreshAsync([project],true,ct);
        Assert.Empty(await monitor.PollAsync(ct,force:true));
        var folder=Directory.CreateDirectory(Path.Combine(copy,"Library","SyncollapseAtlas")).FullName;
        var incoming=Path.Combine(folder,"build-new.json");
        await Streams.CopyNewAsync(SafeFileSystem.ExistingFile(build),incoming+".part",ct);
        File.Move(incoming+".part",incoming);
        var tick=Assert.Single(await monitor.PollAsync(ct,force:true));
        Assert.Empty(tick.Issues);
        Assert.Equal(incoming,Assert.Single(tick.Builds));
        var signal=Assert.Single(await monitor.BuildAsync(target,incoming,null,ct));
        Assert.Equal(AutomationEvent.BuildFinished,signal.Event);
        var observed=Assert.Single(store.History(project.Id,EvidenceKind.Build));
        Assert.Equal(observed.Id,signal.Capture);
        Assert.Equal("Succeeded",observed.Header.Result);
        Assert.False(observed.Header.Synthetic);
        var run=Assert.Single(await app.GetRequiredService<AutomationEngine>().DispatchAsync(target,signal,ct));
        Assert.True(run.State==RuleState.Completed,Exchange.Pack(run));
        string output=Assert.Single(run.Actions).Output;
        var html=await File.ReadAllTextAsync(output,ct);
        Assert.Contains("Mean FPS",html);
        Assert.Contains("Storage by category",html);
        Assert.Contains("P95 (ms)",html);
        Assert.Contains(timeline.Count.ToString(),html);
        Assert.Contains("Performance is a separate project recording",html);
        Assert.DoesNotContain(name,html);
        Assert.DoesNotContain("Harbor",html);
        Assert.DoesNotContain(f.Home,html);
        Assert.True(db.Get(project.Id)!.FileCount>80);
        Assert.Empty(await monitor.PollAsync(ct,force:true));
        Assert.Empty(await monitor.BuildAsync(target,null,observed,ct));
        using var resumed=new AutomationMonitor(store,new(store),new(store),new(store));
        await resumed.RefreshAsync([project],true,ct);
        Assert.Empty(await resumed.BuildAsync(target,incoming,null,ct));
        Assert.Single(store.History(project.Id,EvidenceKind.Build));
        if(Environment.GetEnvironmentVariable("ATLAS_CAPTURE") is {} capture)
        {
            string path=SafeFileSystem.Child(SafeFileSystem.Root(capture),"post-build-"+Guid.NewGuid().ToString("N")[..8]+".html");
            await Streams.CopyNewAsync(output,path,ct);
        }
    }
}
