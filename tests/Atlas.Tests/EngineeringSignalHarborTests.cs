using Atlas.Analytics;
using Atlas.Core;
using Atlas.Engineering;
using Atlas.Optimizer;
using Atlas.Unity;
using static Atlas.Tests.EngineeringBuildTests;

namespace Atlas.Tests;

public class EngineeringSignalHarborTests
{
    static CancellationToken Ct=>TestContext.Current.CancellationToken;
    internal static string Demo(string file)=>Path.Combine(SampleTests.Sample,"Atlas Reports",file+".json");
    const string Chart="Assets/Harbor/Station/Tidal chart.png";

    [Fact]
    public async Task CachedAndFullReleaseReportsRetainCoverageAndShowReversibility()
    {
        using var lab=new Lab();
        var api=new BuildAnalysis(lab.Store);
        async Task<BuildView> Read(string variant)
        {
            var path=Path.Combine(SampleTests.Root,"validation","engineering","reports",variant+".build.json");
            var capture=await lab.Import.ImportAsync(lab.Project,path,Ct);
            var data=await api.LoadAsync(capture,Ct);
            Assert.True(data.Header.Detailed);
            Assert.False(data.Header.Synthetic);
            Assert.Equal("Release",data.Header.Configuration);
            Assert.Equal(146,data.Files.Length);
            Assert.Equal(data.Header.OutputBytes,data.Files.Sum(f=>f.Bytes));
            Assert.Equal(2,data.Scenes.Length);
            return data;
        }
        var cached=await Read("incremental");
        var before=await Read("release");
        var after=await Read("optimized");
        var restored=await Read("restored");
        Assert.True(cached.MissingPacked);
        Assert.Equal(BuildScope.Partial,cached.Scope);
        Assert.Equal(before.Header.OutputBytes,cached.Header.OutputBytes);
        var partial=BuildComparison.Compare(cached,before,BuildMetric.Packed,Ct);
        Assert.Contains("missingMetric",partial.Warnings);
        Assert.Empty(partial.Changes);
        Assert.All(new[]{before,after,restored},data=>
        {
            Assert.Equal(BuildScope.Detailed,data.Scope);
            Assert.Equal(26,data.Packed.Length);
        });
        var diff=BuildComparison.Compare(before,after,BuildMetric.Packed,Ct);
        Assert.Equal(-10644304,diff.OutputDelta);
        Assert.Equal(-10485676,Assert.Single(diff.Changes,c=>c.Path==Chart).Delta);
        Assert.Equal(-158136,Assert.Single(diff.Changes,c=>c.Path.EndsWith("Sounding grid.obj")).Delta);
        Assert.Equal(-480,Assert.Single(diff.Changes,c=>c.Path.EndsWith("Depth bell.wav")).Delta);
        Assert.Equal(-10644292,diff.Categories.Values.Sum()); // 12 bytes outside the packed contributions
        Assert.Empty(diff.Links);
        Assert.Equal(0,BuildComparison.Compare(before,restored,BuildMetric.Output,Ct).OutputDelta);
        Assert.Equal(before.Packed.Sum(f=>f.Bytes),restored.Packed.Sum(f=>f.Bytes));
    }

    [Fact]
    public async Task LatestUnityDetailedReportsMatchPlayerOutputsAndActualDependencyPaths()
    {
        using var lab=new Lab();
        var api=new BuildAnalysis(lab.Store);
        var a=await api.LoadAsync(await lab.Import.ImportAsync(lab.Project,Demo("Harbor.build"),Ct),Ct);
        var b=await api.LoadAsync(await lab.Import.ImportAsync(lab.Project,Demo("Station.build"),Ct),Ct);
        Assert.Equal(BuildScope.Detailed,a.Scope);
        Assert.Equal(BuildScope.Detailed,b.Scope);
        Assert.Equal(a.Header.OutputBytes,a.Files.Sum(f=>f.Bytes));
        Assert.Equal(b.Header.OutputBytes,b.Files.Sum(f=>f.Bytes));
        Assert.Single(a.Scenes);
        Assert.Equal(2,b.Scenes.Length);
        Assert.All(b.Scenes,s=>Assert.True(s.Shared>0));
        var added=Assert.Single(b.Scenes,s=>s.Scene.EndsWith("Tidal Station.unity"));
        Assert.Contains(Chart,added.Reported);
        Assert.Contains("Assets/Harbor/Station/Sounding grid.mat",added.Chain(Chart));
        var delta=BuildComparison.Compare(a,b,BuildMetric.Packed,Ct);
        Assert.Equal(11716068,delta.OutputDelta);
        Assert.Equal(11184952,Assert.Single(delta.Changes,c=>c.Path==Chart).Delta);
        Assert.Equal(61740,Assert.Single(b.Packed,p=>p.Path==Chart).SourceBytes);
        Assert.Contains(delta.Links,link=>link.Target==Chart && link.Added);
        Assert.True(a.Header.Utc<b.Header.Utc);
    }

    [Fact]
    public async Task ReviewedImporterChangesHaveASeparateRebuildWithTheSameScenes()
    {
        using var lab=new Lab();
        var engine=new BuildAnalysis(lab.Store);
        var old=await engine.LoadAsync(await lab.Import.ImportAsync(lab.Project,Demo("Station.build"),Ct),Ct);
        var current=await engine.LoadAsync(await lab.Import.ImportAsync(lab.Project,Demo("Station-optimized.build"),Ct),Ct);
        var comparison=BuildComparison.Compare(old,current,BuildMetric.Packed,Ct);
        Assert.Empty(comparison.Settings);
        Assert.Empty(comparison.Warnings);
        Assert.Empty(comparison.Links);
        Assert.Equal(-10644304,comparison.OutputDelta);
        var chart=Assert.Single(comparison.Changes,x=>x.Path==Chart);
        Assert.Equal(-10485676,chart.Delta);
        Assert.Equal(chart.Before!.Guid,chart.After!.Guid);
        Assert.Equal(chart.Before.SourceBytes,chart.After.SourceBytes);
        Assert.Equal(146192636,current.Files.Sum(r=>r.Bytes));
    }

    [Theory]
    [InlineData("Editor",13,276)]
    [InlineData("Harbor",15,58)]
    [InlineData("Station",15,58)]
    public async Task RealPlayAndDevelopmentSessionsAreSeparate(string id,int samples,int objects)
    {
        using var lab=new Lab();
        var api=new MemoryImporter(lab.Store);
        var capture=await api.ImportAsync(lab.Project,Demo(id+".session"),EvidenceKind.Session,Ct);
        var session=await api.LoadAsync(capture,Ct);
        Assert.Equal(samples,session.Samples.Length);
        Assert.Equal(objects,session.Objects.Values.Sum(x=>x.Length));
        Assert.True(session.Used.Peak>0);
        Assert.True(session.Between(0,samples-1).Comparable);
        if(id=="Editor") Assert.Equal("Editor",capture.Header.Origin);
        else
        {
            var build=await lab.Import.ImportAsync(lab.Project,Demo(id+".build"),Ct);
            Assert.Equal("DevelopmentPlayer",capture.Header.Origin);
            Assert.Equal(build.Header.BuildId,capture.Header.BuildId);
            Assert.True(build.Header.Utc<capture.Header.Utc);
        }
    }

    [Fact]
    public async Task RealEditorSceneTransitionExplainsGrowthAndObjectMembership()
    {
        using var lab=new Lab();
        var reader=new MemoryImporter(lab.Store);
        var session=await reader.LoadAsync(await reader.ImportAsync(lab.Project,Demo("Transition.session"),EvidenceKind.Session,Ct),Ct);
        Assert.False(session.Capture.Header.Synthetic);
        Assert.Equal("Editor",session.Capture.Header.Origin);
        Assert.Equal(14,session.Samples.Length);
        Assert.Equal(7,session.Scenes["Signal Harbor"].Count);
        Assert.Equal(7,session.Scenes["Tidal Station"].Count);
        Assert.Equal(106340738,session.Scenes["Tidal Station"].Peak);
        Assert.Equal(400,session.Objects.Values.Sum(x=>x.Length));
        Assert.False(session.SustainedGrowth);
        var diff=session.Between(6,13);
        Assert.True(diff.Comparable);
        Assert.Equal(13115913,diff.UsedChange);
        Assert.Contains(diff.Loaded,x=>x.Path==Chart);
    }

    [Fact]
    public async Task ActualBundleManifestAndSyntheticAddressablesProjectionImportSeparately()
    {
        using var lab=new Lab();
        var engine=new BuildAnalysis(lab.Store);
        var bundles=await engine.LoadAsync(await lab.Import.ImportAsync(lab.Project,Demo("Harbor.bundles"),Ct),Ct);
        Assert.False(bundles.Header.Synthetic);
        Assert.Equal(3,bundles.Layout.Bundles.Length);
        Assert.Equal(404059,bundles.Layout.UnclassifiedBytes);
        Assert.Equal(0,bundles.Layout.KnownLocalBytes);
        Assert.Equal("harbor-textures.bundle",Assert.Single(bundles.Layout.Dependencies["harbor-models.bundle"]));
        Assert.Contains(Chart,bundles.Layout.Members["harbor-textures.bundle"]);
        var fake=Path.Combine(SampleTests.Root,"tests","Fixtures","Engineering","Synthetic-Addressables.json");
        var layout=await engine.LoadAsync(await lab.Import.ImportAsync(lab.Project,fake,Ct),Ct);
        Assert.True(layout.Header.Synthetic);
        Assert.Equal(1300,layout.Layout.KnownLocalBytes);
        Assert.Equal(900,layout.Layout.KnownRemoteBytes);
        Assert.Null(layout.Header.InstalledBytes);
        Assert.Equal(2,layout.Layout.SharedMembers[Chart].Length);
        Assert.DoesNotContain("example.invalid",File.ReadAllText(fake));
    }

    [Fact]
    public async Task ShippedInventoryMatchesTheOriginalAssetsAndTheirSidecars()
    {
        using var lab=new Lab();
        var p=lab.Catalog.Register(new ProjectProbe().Inspect(SampleTests.Sample));
        var api=new MemoryImporter(lab.Store);
        var inventory=await api.ImportAsync(p,Demo("Windows.inventory"),EvidenceKind.Inventory,Ct);
        await new Scanner(lab.Catalog,new(),new()).ScanAsync(p,Ct);
        p=lab.Catalog.Get(p.Id)!;
        var b=await new BuildAnalysis(lab.Store).LoadAsync(await lab.Import.ImportAsync(p,Demo("Station.build"),Ct),Ct);
        var engine=new MemoryAnalysis(lab.Catalog,lab.Store,api,new(new ToolProcess()),new(lab.Home));
        var result=await engine.AnalyzeAsync(p,PlatformProfile.Defaults[0],Ct,inventory:inventory,build:b);
        Assert.Equal(10,inventory.Count);
        Assert.Equal(0,result.Stale);
        Assert.Equal(10,result.Items.Count(x=>x.Resource.Origin==DataOrigin.Editor));
        var chart=Assert.Single(result.Items,item=>item.Resource.Path==Chart);
        Assert.Equal(11184952,chart.Packed);
        Assert.Equal(4096,chart.Resource.Texture!.Width);
        Assert.Equal("RGBA32",chart.Resource.Texture.Format);
        Assert.True(chart.Gpu>8*Units.MiB);
        Assert.Equal(chart.Gpu,chart.Cpu);
        var sim=MemoryEstimator.Simulate(chart,result.Platform,new(Maximum:2048,Format:"BC7"));
        Assert.True(sim.GpuSaving>0);
    }
}
