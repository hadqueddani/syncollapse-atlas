using Atlas.Analytics;
using Atlas.Core;
using Atlas.Engineering;
using Atlas.Optimizer.Geometry;
using Atlas.Unity;
using static Atlas.Tests.EngineeringBuildTests;
using static Atlas.Tests.EngineeringSignalHarborTests;

namespace Atlas.Tests;

public sealed class AdvancedSignalHarborTests
{
    static CancellationToken Ct=>TestContext.Current.CancellationToken;
    static string Example=>SampleTests.Sample;
    const string Harbor="Assets/Harbor/";
    const string Model=Harbor+"Markers/Breakwater.obj",Other=Harbor+"Markers/Nearshore.obj";
    const string Run=Harbor+"Scenes/Marker Run.unity",Scene=Harbor+"Scenes/Signal Harbor.unity";
    const string Script=Harbor+"Scripts/MarkerRun.cs",Markers=Harbor+"Resources/Signal/Marker.prefab";
    const string Route=Harbor+"Resources/Signal/Route0.json",Unused=Harbor+"Reference/Retired route.json";
    const string Paint=Harbor+"Markers/Cobalt.mat";

    [Fact]
    public async Task GraphResolvesCodePrefabImporterRemapsAndTwoRealDynamicLoadRecords()
    {
        using var lab=new Lab();
        var p=lab.Catalog.Register(new ProjectProbe().Inspect(Example));
        var scan=await new Scanner(lab.Catalog,new(),new()).ScanAsync(p,Ct);
        Assert.True(scan.Count>100);
        Assert.Equal(0,scan.Issues);
        var api=new AssetIntelligence(lab.Catalog,lab.Store);
        var graph=await api.AnalyzeAsync(p,new(),Ct);
        UsageNode Node(string path)=>Assert.IsType<UsageNode>(graph.Find(path));
        Assert.True(Node(Run).EntryPoint);
        Assert.Contains(Node(Run).Outgoing,x=>x.Target.Path==Script && x.Enabled);
        Assert.Contains(Node(Script).Outgoing,x=>x.Target.Path==Markers && x.Evidence.Signal==UsageSignal.Load);
        Assert.Contains(Node(Script).Evidence,e=>e.Signal==UsageSignal.Dynamic);
        Assert.Contains(Node(Script).Outgoing,x=>x.Target.Path==Scene && x.Enabled);
        Assert.Contains(Node(Markers).Outgoing,x=>x.Target.Path==Model && x.Evidence.FileId!=null);
        Assert.Contains(Node(Markers).Outgoing,x=>x.Target.Path==Other);
        Assert.All(new[]{Model,Other},key=>Assert.Contains(Node(key).Outgoing,
            x=>x.Target.Path==Paint && x.Evidence.FileId==2100000));
        Assert.Contains(Node(Paint).Outgoing,x=>x.Target.Path==Harbor+"Markers/Waterline.png");
        Assert.Equal(UsageState.PotentiallyUnused,Node(Unused).State);
        Assert.True(Node(Route).EntryPoint);
        Assert.False(Node(Route).Observed);

        var sessions=new PerformanceSessions(lab.Store);
        foreach (var (name,count) in new[]{("Editor",1685),("DevelopmentPlayer",1725)})
        {
            var recording=await sessions.ImportAsync(p,Demo("MarkerRun."+name+".performance"),Ct);
            Assert.False(recording.Header.Synthetic);
            Assert.Equal(name,recording.Header.Origin);
            var device=Assert.IsType<PerformanceDevice>(recording.Header.Device);
            Assert.Equal("",device.Cpu+device.Gpu+device.System);
            Assert.Null(device.RamMiB);
            Assert.Null(device.GpuMiB);
            var data=await sessions.LoadAsync(recording,Ct);
            Assert.Equal(count,data.Count);
            Assert.Equal(["Marker Run","Signal Harbor"],data.Events.Where(e=>e.Type==PerformanceEventType.Scene).Select(e=>e.Scene));
            Assert.Equal([Markers,Route],data.Events.Where(e=>e.Type==PerformanceEventType.Asset).Select(e=>e.Path));
            Assert.True(data.Events.Count(e=>e.Type==PerformanceEventType.Resident)>100);
        }
        graph=await api.AnalyzeAsync(p,new(),Ct);
        Assert.True(graph.CacheHits>5);
        Assert.Equal(2,graph.Observations.Count(o=>o.Scene=="Marker Run" && o.Asset.Path==Route));
        Assert.All(graph.Observations.Where(o=>o.Asset.Path==Route),o=>Assert.Contains(o.Asset.Evidence,
            e=>e.Session==o.Capture.Id && e.Signal==(o.Historical?UsageSignal.Historical:UsageSignal.Observed)));
        Assert.Contains(graph.Observations,o=>o.Asset.Path==Model && o.FileId!=null);
        var unobserved=Node(Harbor+"Resources/Signal/Route1.json");
        Assert.False(unobserved.Observed);
        Assert.True(unobserved.Reachable);
        Assert.NotEqual(UsageState.PotentiallyUnused,unobserved.State);
    }

    [Fact]
    public async Task FirstAndSecondProjectVersionsContainScriptAndRealSerializedLightChanges()
    {
        using var lab=new Lab();
        string folder=Path.Combine(SampleTests.Root,"samples","Signal Harbor 1.2");
        var p=lab.Catalog.Register(new ProjectProbe().Inspect(Example));
        var v=ProjectDiffTests.Versions(lab);
        var pair=await new ProjectDiff(v).CompareAsync(p,new(VersionOrigin.Directory,folder),new(),null,Ct,
            settings:new(VerifyAll:true));
        Assert.Equal(0,pair.DuplicateGuids);
        Assert.False(pair.UnityChanged);
        Assert.Contains(pair.Changes,c=>c.Path==Run && c.Flags.HasFlag(FileDelta.Added));
        Assert.Contains(pair.Changes,c=>c.Path=="ProjectSettings/EditorBuildSettings.asset" && c.Settings);
        var light=Assert.Single(pair.Changes,c=>c.Path==Scene);
        Assert.Equal(IdentityMatch.Guid,light.Match);
        var a=await v.TextAsync(pair.A,light.From,Ct);
        var b=await v.TextAsync(pair.B,light.To,Ct);
        var changes=UnitySemanticDiff.Compare(Scene,a.Text!,b.Text!,Ct);
        Assert.Contains(changes.Properties,x=>x.Kind==PropertyKind.Light && x.Before=="0.84" && x.After=="0.88");
        var script=Assert.Single(pair.Changes,c=>c.Path==Harbor+"Scripts/HarborBeacon.cs");
        Assert.DoesNotContain("chimeVolume",(await v.TextAsync(pair.A,script.From,Ct)).Text);
        Assert.Contains("chimeVolume",(await v.TextAsync(pair.B,script.To,Ct)).Text);
    }

    [Theory]
    [InlineData("Harbor.en")]
    [InlineData("Puerto.es")]
    public async Task ImportedSampleRulesAreDisabledAndOnlyReviewDetailedMarker(string filename)
    {
        var rules=AutomationDocument.Import(Path.Combine(Example,"Atlas Rules",filename+".json"),Ct);
        Assert.Equal(4,rules.Length);
        Assert.All(rules,r=>Assert.True(!r.Enabled && r.Origin==RuleOrigin.Imported));
        var watch=Assert.Single(rules,r=>r.When==AutomationEvent.Imported);
        var build=Assert.Single(rules,r=>r.When==AutomationEvent.BuildFinished);
        Assert.Equal(["Storage","Performance"],build.Then.Where(r=>r.Action==AutoAction.Report).Select(x=>x.Parameter));
        Assert.Empty(RulePlanner.Cycles(rules.Select(x=>x with {Enabled=true})));
        var book=new RuleBook(new(),rules.Select(r=>new ScheduledRule(r)).ToArray());
        var engine=new GeometryEngine();
        async Task<AutomationFacts> Facts(string path)
        {
            var data=await engine.ImportAsync(Path.Combine(Example,path),Ct);
            return new(path,AssetKind.Model,Triangles:data.TriangleCount);
        }
        var signal=AutomationSignal.For(1,AutomationEvent.Imported,await Facts(Model),await Facts(Other));
        Assert.Empty(RulePlanner.Plan(book,signal,Units.Now,false,Ct));
        var plan=Assert.Single(RulePlanner.Plan(book,signal with {Target=watch.Id},Units.Now,true,Ct));
        Assert.Equal([Decision.Matched,Decision.NotMatched],plan.Decisions.Select(x=>x.Result));
        Assert.Equal(Model,Assert.Single(Assert.Single(plan.Actions,x=>x.Step.Action==AutoAction.Review).Paths));
    }
}
