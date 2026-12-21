using Atlas.Core;
using Atlas.Engineering;
using Atlas.Infrastructure;
using static Atlas.Tests.EngineeringBuildTests;
using static Atlas.Tests.EngineeringRuleTests;
using static Atlas.Tests.AssetIntelligenceTests;
using static Atlas.Tests.PerformanceTests;

namespace Atlas.Tests;

public class SmartSignalTests
{
    static CancellationToken Ct=>TestContext.Current.CancellationToken;
    static readonly AnalysisRequest Baseline=new(new("Test",Vertices:3),PlatformProfile.Defaults[0],new());

    [Fact]
    public async Task SessionAndGeometryUseIndependentThresholdsAndRetainImportedMemoryAndWitnesses()
    {
        using var lab=new Lab();
        var scene=Asset(lab,"Secret.unity",1,Yaml(2));
        var model=Asset(lab,"Ship.obj",2,ModelSurveyTests.Quad);
        var path=Path.Combine(lab.F.Project,model);
        var p=await Scan(lab);
        var mesh=new ResourceSpec("resource",model,2.ToString("x32"),"vessel",new FileInfo(path).Length,0,0,"Mesh","ModelImporter",
            Mesh:new(4,6,16,[12],true),MetaHash:await Streams.HashAsync(path+".meta",Ct),
            SourceHash:await Streams.HashAsync(path,Ct),Platform:"Windows");
        var raw=Json(new("atlas.inventory",1,"header",Units.Now,"Windows","AssetDatabase",p.Info.Version),mesh);
        var inventory=await new MemoryImporter(lab.Store).ImportAsync(p,lab.F.Put("inventory.json",raw),EvidenceKind.Inventory,Ct);
        var frames=Json(Header,Packet(0,30,_=>23000,(i,d,k)=>d[k+(int)FrameMetric.DrawCalls]=i==7?88:2),
            new PerformanceEvent("event",0,PerformanceEventType.Scene,"Secret","Secret",scene));
        var session=await new PerformanceSessions(lab.Store).ImportAsync(p,lab.F.Put("run.json",frames),Ct);
        var request=Baseline with {Performance=session,Inventory=inventory,Frames=new(DrawCalls:75)};
        var analysis=Analysis(lab);
        var batch=await analysis.RunAsync(p,new(),request,Ct);
        Assert.Equal(session.Id,batch.Sources!.Performance);
        var signal=Assert.Single(batch.Items,x=>x.Frame?.Finding.Problem==PerformanceProblem.DrawVolume);
        Assert.False(signal.Applicable);
        Assert.Empty(signal.Files);
        Assert.Equal(new Savings(),signal.Savings);
        Assert.Equal(8L,signal.Frame!.Visit.Number);
        Assert.Equal(88,signal.Frame.Finding.Observed);
        Assert.Equal(1,signal.Frame.Recorded);
        Assert.True(signal.Frame.Inferred>0);
        var shape=Assert.Single(batch.Items,x=>x.Rule==Rule.GeometryReview);
        Assert.False(shape.Applicable);
        Assert.Equal(model,shape.Path);
        Assert.Equal(Confidence.Inferred,shape.Geometry!.Association);
        Assert.Equal(signal.Frame.Visit,shape.Geometry.Visit);
        Assert.Equal(2,shape.Geometry.Source.Triangles);
        Assert.Equal(4,shape.Geometry.Source.Vertices);
        Assert.Contains(scene,shape.Dependencies);
        Assert.Equal(60,shape.Geometry.EstimatedGpu);
        Assert.Equal(1,shape.Geometry.Objects);
        Assert.Equal(new Savings(),shape.Savings);
        var writer=new EngineeringReports(lab.Store,new(lab.Home));
        foreach(var type in Enum.GetValues<EngineeringFormat>())
        {
            string report=await writer.WriteAsync(lab.F.Destination,type,()=>EngineeringBook.Recommendations(new(true),batch),Ct);
            var body=await File.ReadAllTextAsync(report,Ct);
            Assert.DoesNotContain("Secret",body);
            Assert.DoesNotContain("Ship.obj",body);
            Assert.DoesNotContain(session.Digest,body);
            Assert.DoesNotContain(signal.Id,body);
            Assert.Contains("88",body);
            Assert.Contains("75",body);
        }
        var higher=await analysis.RunAsync(p,new(),request with {Frames=new(DrawCalls:100)},Ct);
        var same=Assert.Single(higher.Items,a=>a.Rule==Rule.GeometryReview);
        Assert.Null(same.Geometry!.Visit);
        Assert.Equal(shape.Priority,same.Priority);
        Assert.Equal(1,higher.Sources!.Models!.Reused);
        var best=await analysis.RunAsync(p,new(),request with {Profile=new("Wide",Vertices:300)},Ct);
        Assert.DoesNotContain(best.Items,a=>a.Rule==Rule.GeometryReview);
        Assert.Contains(best.Items,a=>a.Frame?.Finding.Problem==PerformanceProblem.DrawVolume);
        var clean=await analysis.RunAsync(p,new(),request with {Profile=OptimizationProfile.Defaults[9]},Ct);
        Assert.Null(clean.Sources);
    }

    [Fact]
    public async Task ExplicitRootsDynamicActionsAndObservedLoadsAreNotSuggestedForRemoval()
    {
        using var lab=new Lab();
        var custom=Asset(lab,"Custom.mat",4,Yaml());
        var code=Asset(lab,"Code.mat",5,Yaml());
        var observed=Asset(lab,"Tag.mat",6,Yaml());
        Asset(lab,"Load.cs",7,"class X { void Read(){ Load.Table(\"Code\"); } }");
        var other=Asset(lab,"Question.mat",8,"opaque");
        var p=await Scan(lab);
        var frames=Json(Header,Packet(0,30,_=>14000),new PerformanceEvent("event",8,PerformanceEventType.Asset,"Tag",Path:observed));
        var session=await new PerformanceSessions(lab.Store).ImportAsync(p,lab.F.Put("run.json",frames),Ct);
        var request=Baseline with {Performance=session,Usage=new([custom],Loaders:[new("Load.Table","Assets/{key}.mat")],SessionCount:0)};
        var batch=await Analysis(lab).RunAsync(p,new(),request,Ct);
        var missing=batch.Items.Where(x=>x.Rule==Rule.NoReferences).ToArray();
        Assert.DoesNotContain(missing,x=>x.Path==custom || x.Path==code || x.Path==observed);
        var item=Assert.Single(missing,x=>x.Path==other);
        Assert.False(item.Applicable);
        Assert.Equal(EvidenceQuality.Insufficient,item.Confidence);
        Assert.Equal("missingGraph",item.Context);
        Assert.DoesNotContain(batch.Items,x=>x.Frame!=null);
        await Assert.ThrowsAsync<EngineeringException>(()=>Analysis(lab).RunAsync(p,new(),
            request with {Performance=session with {Project=p.Id+1}},Ct));
    }
}
