using Atlas.Core;
using Atlas.Engineering;
using Atlas.Infrastructure;
using static Atlas.Engineering.AutomationEvent;
using static Atlas.Tests.AutomationTests;
using static Atlas.Tests.EngineeringBuildTests;

namespace Atlas.Tests;

public sealed class AutomationMonitorTests
{
    static CancellationToken Ct=>TestContext.Current.CancellationToken;
    static AutomationRule Active(AutomationEvent action)=>Rule(when:action) with {Enabled=true};
    static RuleBook Book(params AutomationEvent[] kinds)=>new(new(DebounceMs:100),
        kinds.Select(k=>new ScheduledRule(Active(k))).ToArray());
    static AutomationMonitor Monitor(Lab l)=>new(l.Store,new(l.Store),l.Import,new(l.Store));

    [Fact]
    public async Task FileSystemReportsCreateRenameDeleteAndManifestChangesButSuppressesAtlasOutputs()
    {
        using var lab=new Lab();
        var rules=Book(FileAdded,FileRemoved,FileChanged,PackagesChanged,SettingsChanged);
        using var watch=new AutomationWatch(lab.Project,rules);
        Assert.True(watch.Watching);
        const string first="Assets/東京.txt",second="Assets/桜.txt",skip="Assets/fromAtlas.txt";
        watch.Suppress([skip],Units.Now+TimeSpan.TicksPerMinute);
        lab.F.Put("Library/import.txt","generated");
        lab.F.Put("Assets/東京.txt.meta","source metadata");
        lab.F.Put(skip,"owned");
        var file=lab.F.Put(first,"Hello");
        lab.F.Put("Packages/manifest.json","{}");
        lab.F.Put("ProjectSettings/ProjectVersion.txt","new");
        async Task<AutomationSignal[]> Await(params AutomationEvent[] kinds)
        {
            List<AutomationSignal> results=[];
            for(int i=0;i<150;i++)
            {
                var read=watch.Poll(rules.Policy,Units.Now,Ct,true);
                Assert.Empty(read.Issues);
                results.AddRange(read.Signals);
                if(kinds.All(k=>results.Any(x=>x.Event==k)))return [..results];
                await Task.Delay(30,Ct);
            }
            throw new TimeoutException(Exchange.Pack(results));
        }
        var added=await Await(FileAdded,PackagesChanged,SettingsChanged);
        Assert.Equal(first,Assert.Single(Assert.Single(added,x=>x.Event==FileAdded).Items).Path);
        Assert.DoesNotContain(added.SelectMany(x=>x.Items),f=>f.Path==skip);
        lab.F.Put(first,"changed");
        Assert.Contains(await Await(FileChanged),s=>s.Event==FileChanged && s.Items[0].Path==first);
        string target=SafeFileSystem.Child(lab.Project.Root,second);
        File.Move(file,target);
        var renamed=await Await(FileAdded,FileRemoved);
        Assert.Contains(renamed,s=>s.Event==FileRemoved && s.Items[0].Path==first);
        Assert.Contains(renamed,s=>s.Event==FileAdded && s.Items[0].Path==second);
        File.Delete(target);
        Assert.Contains(await Await(FileRemoved),s=>s.Items[0].Path==second);
    }

    [Fact]
    public void EditorLockAndAtomicBatchRequireExactProjectVersionAndSafeRelativePaths()
    {
        using var lab=new Lab();
        var file=lab.F.Put("Temp/UnityLockfile","");
        var rules=Book(Imported,EditorClosed);
        using var handle=File.Open(file,FileMode.Open,FileAccess.Read,FileShare.None);
        using var watch=new AutomationWatch(lab.Project,rules);
        var record=new ImportBatch("atlas.imports",1,lab.Project.Name,lab.Project.Info.Version,Units.Now,
            ["Assets/Wave.cs","Assets/Wave.cs","Assets/Wave.cs.meta"],false);
        string Put(int i,ImportBatch batch)=>lab.F.Put($"Library/SyncollapseAtlas/imports/batch-{i:D2}.json",Exchange.Pack(batch));
        Put(0,record);
        Put(1,record with {Project="unknown"});
        Put(2,record with {Paths=["Assets/Wave.cs","../broken"]});
        Put(3,record with {Unity="2021.3.1f1"});
        lab.F.Put("Library/SyncollapseAtlas/imports/batch-04.json","{");
        handle.Dispose();
        var one=watch.Poll(rules.Policy,Units.Now,Ct,true);
        Assert.Contains("invalidSignal",one.Issues);
        var events=watch.Poll(rules.Policy,Units.Now+TimeSpan.TicksPerSecond,Ct,true);
        Assert.Equal(2,events.Signals.Length);
        Assert.Equal("Assets/Wave.cs",Assert.Single(Assert.Single(events.Signals,x=>x.Event==Imported).Items).Path);
        Assert.Single(events.Signals,x=>x.Event==EditorClosed);
        Assert.Empty(watch.Poll(rules.Policy,Units.Now+TimeSpan.TicksPerMinute,Ct,true).Signals);
    }

    [Fact]
    public async Task ATemporaryLockAndConcurrentReadersDoNotLoseOrDuplicateBuilds()
    {
        using var l=new Lab();
        var p=l.Project;
        l.Store.Rules(p.Id,true);
        l.Store.SaveRules(p.Id,[Active(BuildFinished)],true,Ct);
        using var first=Monitor(l);
        using var second=Monitor(l);
        await first.RefreshAsync([p],true,Ct);
        await second.RefreshAsync([p],true,Ct);
        var target=new AutomationTarget(p,new());
        var h=new CaptureHeader("atlas.build",1,"header",Units.Now,"StandaloneWindows64","Unity",p.Info.Version,"Player",
            "Development","DetailedBuildReport",123,DurationMs:200,Detailed:true,Result:"Succeeded",Project:p.Name,
            BuildId:Guid.NewGuid().ToString("N"));
        var file=l.F.Put("Library/SyncollapseAtlas/build-retry.json",Json(h,new BuildPart("file","Player.exe",123)));
        var other=l.F.Put("Library/SyncollapseAtlas/build-next.json",Json(h with {BuildId=Guid.NewGuid().ToString("N")},
            new BuildPart("file","Player.exe",123)));
        using(var handle=File.Open(file,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
        {
            var available=Assert.Single(await first.PollAsync(Ct,force:true));
            Assert.Equal(other,Assert.Single(available.Builds));
            Assert.NotEmpty(available.Issues);
            Assert.Empty(await first.PollAsync(Ct,force:true));
        }
        Assert.Equal(file,Assert.Single(Assert.Single(await first.PollAsync(Ct,force:true)).Builds));
        var capture=await l.Import.ImportAsync(p,file,Ct);
        var all=await Task.WhenAll(Enumerable.Range(0,6).Select(i=>(i%2==0?first:second).BuildAsync(target,null,capture,Ct)));
        Assert.Single(all.SelectMany(x=>x));
        Assert.Single(await first.BuildAsync(target,other,null,Ct));
        Assert.Empty(await first.PollAsync(Ct,force:true));
    }

    [Fact]
    public async Task ObservedBuildAndBudgetUseProjectBoundEvidenceAndCannotFireTwice()
    {
        using var l=new Lab();
        var p=l.Project;
        l.Store.Rules(p.Id,true);
        l.Store.SaveRules(p.Id,[Active(BuildFinished),Active(BudgetExceeded),Active(Regression)],true,Ct);
        var target=new AutomationTarget(p,new(),BuildBudget:new(500,GrowthPercent:50));
        string Emit(string name,string project,long bytes)
        {
            var h=new CaptureHeader("atlas.build",1,"header",Units.Now,"StandaloneWindows64","Unity",p.Info.Version,"Player",
                "Development","DetailedBuildReport",bytes,DurationMs:200,Detailed:true,Result:"Succeeded",Project:project,
                BuildId:Guid.NewGuid().ToString("N"));
            return l.F.Put("Library/SyncollapseAtlas/build-"+name+".json",Json(h,new BuildPart("file","Player.exe",bytes)));
        }
        Emit("before",p.Name,256);
        using var observer=Monitor(l);
        await observer.RefreshAsync([p],true,Ct);
        await l.Import.ImportAsync(p,Emit("reference",p.Name,300),Ct);
        string file=Emit("final",p.Name,1024);
        var tick=Assert.Single(await observer.PollAsync(Ct,force:true));
        Assert.Contains(file,tick.Builds);
        var messages=await observer.BuildAsync(target,file,null,Ct);
        Assert.Equal([BuildFinished,BudgetExceeded,Regression],messages.Select(x=>x.Event));
        Assert.All(messages,m=>Assert.True(m.Items[0].OverBudget));
        var saved=l.Store.History(p.Id,EvidenceKind.Build).First();
        Assert.Empty(await observer.BuildAsync(target,null,saved,Ct));
        var failed=await Assert.ThrowsAsync<EngineeringException>(()=>observer.BuildAsync(target,Emit("wrong","other",9999),null,Ct));
        Assert.Equal("projectMismatch",failed.Code);
        Assert.Equal(2,l.Store.History(p.Id,EvidenceKind.Build).Count);
        using var restart=Monitor(l);
        await restart.RefreshAsync([p],true,Ct);
        Assert.Empty(await restart.BuildAsync(target,file,null,Ct));
    }
}
