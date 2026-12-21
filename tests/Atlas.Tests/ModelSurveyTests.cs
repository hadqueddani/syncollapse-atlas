using Atlas.Engineering;
using static Atlas.Tests.AssetIntelligenceTests;
using static Atlas.Tests.EngineeringBuildTests;

namespace Atlas.Tests;

public class ModelSurveyTests
{
    static CancellationToken Ct=>TestContext.Current.CancellationToken;
    internal const string Quad="v 0 0 0\nv 1 0 0\nv 1 1 0\nv 0 1 0\nf 1 2 3 4\n";

    [Fact]
    public async Task RanksSupportedSourcesUsesRealLayoutAndMasksNames()
    {
        using var lab=new Lab();
        var model=Asset(lab,"Secret.obj",6,Quad);
        Asset(lab,"Unsupported.blend",7,new string('a',100));
        Asset(lab,"Invalid.fbx",8,"bad");
        var graph=await Analyze(lab);
        var reader=new GeometryEvidence(new());
        var partial=await reader.SurveyAsync(lab.Store,graph,Ct,maximum:1);
        Assert.True(partial.Limited);
        Assert.Equal(2,partial.Available);
        Assert.Equal(1,partial.Measured);
        var top=Assert.Single(partial.Rows);
        Assert.Equal(model,top.Path);
        Assert.Equal(2,top.Shape?.Triangles);
        Assert.Equal(4,top.Shape?.Vertices);
        Assert.True(top.Shape?.BufferBytes>=60);
        var all=await reader.SurveyAsync(lab.Store,graph,Ct);
        Assert.False(all.Limited);
        Assert.Equal(1,all.Reused);
        Assert.Equal(1,all.Measured);
        Assert.NotNull(all.Rows[1].Error);
        var report=await new EngineeringReports(lab.Store,new(lab.Home)).WriteAsync(lab.F.Destination,EngineeringFormat.Json,
            ()=>EngineeringBook.Usage(graph,null,new(),all),Ct);
        var json=await File.ReadAllTextAsync(report,Ct);
        Assert.Contains("geometry",json);
        Assert.DoesNotContain("Secret",json);
        Assert.DoesNotContain("Invalid.fbx",json);
    }

    [Fact]
    public async Task CacheChecksExternalBufferHashEvenIfSizeAndTimeArePreserved()
    {
        using var lab=new Lab();
        var asset=MeshGltfTests.Triangle(lab.F);
        var side=Path.Combine(lab.F.Project,"Assets","harbor pier.bin");
        File.Copy(Path.Combine(lab.F.Project,"Models","harbor pier.bin"),side);
        Asset(lab,"艇.gltf",9,asset.ToJsonString());
        var graph=await Analyze(lab);
        var reader=new GeometryEvidence(new());
        Task<ModelSurvey> Survey()=>reader.SurveyAsync(lab.Store,graph,Ct);
        Assert.Equal(1,(await Survey()).Measured);
        Assert.Equal(1,(await Survey()).Reused);
        var original=File.GetLastWriteTimeUtc(side);
        var bytes=await File.ReadAllBytesAsync(side,Ct);
        bytes[48]=100;
        await File.WriteAllBytesAsync(side,bytes,Ct);
        File.SetLastWriteTimeUtc(side,original);
        var updated=await Survey();
        Assert.Equal(0,updated.Reused);
        Assert.Equal(0,updated.Measured);
        Assert.Equal("mesh-index",Assert.Single(updated.Rows).Error);
    }

    [Fact]
    public async Task ChangedOrCancelledSurveyCannotPublishStaleEvidence()
    {
        using var lab=new Lab();
        var model=Asset(lab,"Ship.obj",7,Quad);
        var graph=await Analyze(lab);
        var reader=new GeometryEvidence(new());
        Assert.Equal(1,(await reader.SurveyAsync(lab.Store,graph,Ct)).Measured);
        lab.F.Put(model,"");
        Assert.Equal(0,(await reader.SurveyAsync(lab.Store,graph,Ct)).Measured);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>reader.SurveyAsync(lab.Store,graph,new(true)));
    }
}
