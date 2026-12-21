using Atlas.Core;
using Atlas.Engineering;
using static Atlas.Tests.AssetIntelligenceTests;
using static Atlas.Tests.EngineeringBuildTests;
using static Atlas.Tests.PerformanceTests;

namespace Atlas.Tests;

public class FrameResourceTests
{
    static CancellationToken Ct=>TestContext.Current.CancellationToken;

    [Fact]
    public async Task VisitKeepsRepeatedScenesAndConfirmedInferredAndHistoricalEvidenceDistinct()
    {
        using var lab=new Lab();
        var a=Asset(lab,"A.unity",1,Yaml(2));
        var b=Asset(lab,"B.unity",9);
        var prefab=Asset(lab,"Boat.prefab",2,Yaml(3));
        var model=Asset(lab,"Boat.obj",3,ModelSurveyTests.Quad);
        var indirect=Asset(lab,"Resources/Glow.mat",4);
        var later=Asset(lab,"Water.png",5);
        var old=Asset(lab,"Sign.png",6);
        var header=Header;
        File.SetLastWriteTimeUtc(Path.Combine(lab.F.Project,old),DateTime.UtcNow.AddHours(1));
        var session=Json(header,Packet(0,100,_=>24000),
            new PerformanceEvent("event",0,PerformanceEventType.Scene,"A","A",a),
            new PerformanceEvent("event",7,PerformanceEventType.Asset,"Glow","A"),
            new PerformanceEvent("event",9,PerformanceEventType.Resident,"Sign","A",old),
            new PerformanceEvent("event",10,PerformanceEventType.Scene,"B","B",b),
            new PerformanceEvent("event",70,PerformanceEventType.Scene,"A","A",a),
            new PerformanceEvent("event",77,PerformanceEventType.Asset,"Water","A",later));
        var reader=new PerformanceSessions(lab.Store);
        var capture=await reader.ImportAsync(lab.Project,lab.F.Put("capture.json",session),Ct);
        var time=await reader.LoadAsync(capture,Ct);
        var pick=FrameVisit.At(time,8);
        Assert.Equal((8,9L,"A",0,10),(pick.Index,pick.Number,pick.Scene,pick.Start,pick.End));
        Assert.Equal(capture.Digest,pick.Resolve(lab.Store,lab.Project.Id).Digest);
        Assert.True(pick.End>capture.Count);
        Assert.Throws<EngineeringException>(()=>(pick with {End=time.Count+1}).Resolve(lab.Store,lab.Project.Id));
        Assert.Throws<EngineeringException>(()=>pick.Resolve(lab.Store,lab.Project.Id+1));
        Assert.Throws<EngineeringException>(()=>(pick with {Digest="stale"}).Resolve(lab.Store,lab.Project.Id));
        var empty=await Analyze(lab,new(SessionCount:0));
        Assert.Empty(empty.Observations);
        var graph=await new AssetIntelligence(lab.Catalog,lab.Store)
            .AnalyzeAsync(lab.Project,new(SessionCount:0),Ct,includePerformance:capture.Id);
        var first=FrameResources.Find(graph,pick,Ct);
        Assert.False(first.Limited);
        Assert.DoesNotContain(first.Assets,x=>x.Asset.Path==later || x.Asset.Path==b);
        Assert.Equal(Confidence.Confirmed,Assert.Single(first.Assets,x=>x.Asset.Path==a).Confidence);
        Assert.Equal(Confidence.Inferred,Assert.Single(first.Assets,x=>x.Asset.Path==indirect).Confidence);
        Assert.Equal(Confidence.Uncertain,Assert.Single(first.Assets,x=>x.Asset.Path==old).Confidence);
        var linked=Assert.Single(first.Assets,x=>x.Asset.Path==model);
        Assert.False(linked.Direct);
        Assert.Equal(2,linked.Depth);
        Assert.Equal(prefab,linked.Via!.Source.Path);
        Assert.Equal(Confidence.Inferred,linked.Confidence);
        var last=FrameResources.Find(graph,FrameVisit.At(time,70),Ct);
        Assert.Contains(last.Assets,x=>x.Asset.Path==later && x.Witness.Index>last.Visit.Index);
        Assert.DoesNotContain(last.Assets,x=>x.Asset.Path==indirect || x.Asset.Path==old);
        Assert.Throws<OperationCanceledException>(()=>FrameResources.Find(graph,pick,new(true)));
    }
}
