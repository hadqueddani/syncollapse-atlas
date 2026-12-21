using Atlas.Engineering;
using static Atlas.Tests.EngineeringBuildTests;
using static Atlas.Tests.PerformanceTests;
using static Atlas.Tests.ProjectDiffTests;

namespace Atlas.Tests;

public sealed class DiffEvidenceTests
{
    static CancellationToken Ct=>TestContext.Current.CancellationToken;
    [Fact]
    public async Task ExplicitLinksDistinguishRegressionHardwareAndMissingData()
    {
        using var lab=new Lab();
        var frames=new PerformanceSessions(lab.Store);
        async Task<VersionEvidence> Link(int ms,string gpu="GPU")
        {
            var label=Header with { Device=Device with { Gpu=gpu } };
            var path=lab.F.Put("profile.json",Json(label,Packet(0,180,_=>ms*1000L)));
            var session=await frames.ImportAsync(lab.Project,path,Ct);
            var build=await lab.Load(Json(new CaptureHeader("atlas.build",1,"header",Atlas.Core.Units.Now,
                "Windows","Unity","6000.3.8f1","Sample","Development",OutputBytes:ms*200,Result:"Succeeded"),
                new BuildPart("file","Harbor.exe",ms*200)));
            return new(build.Id,Performance:session.Id);
        }
        var v=Versions(lab);
        var a=await v.CaptureAsync(lab.Project,"A",new(),null,Ct,evidence:await Link(10));
        var b=await v.CaptureAsync(lab.Project,"B",new(),null,Ct,evidence:await Link(12));
        var comparison=await new ProjectDiff(v).CompareAsync(lab.Project,a.Source,b.Source,null,Ct);
        var api=new DiffEvidence(lab.Store,frames,new(lab.Store));
        var rows=await api.CompareAsync(comparison,null,null,Ct);
        Assert.Contains(rows,d=>d.Measure==ImpactMeasure.FrameMs && d.Change==2 && d.Regression);
        Assert.Contains(rows,d=>d.Measure==ImpactMeasure.Output && d.Change==400);
        Assert.DoesNotContain(rows,r=>r.Measure==ImpactMeasure.Allocation);
        var hardware=await api.CompareAsync(comparison,null,await Link(12,"Second GPU"),Ct);
        Assert.DoesNotContain(hardware,x=>x.Regression);
        Assert.Contains(hardware,d=>d.Warnings.Contains("hardware"));
        var missing=await api.CompareAsync(comparison,new(),null,Ct);
        Assert.All(missing,d=>Assert.True(!d.Comparable && d.Change==null));
    }

    [Fact]
    public async Task SelectedStructureAndIdentifiersAreProtectedInAllThreeFormats()
    {
        using var lab=new Lab();
        using var other=new Fixture().Unity();
        const string path="Assets/Sensitive.json";
        lab.F.Put(path,"""{"code":"privateValue"}""");
        other.Put(path,"""{"code":"otherValue"}""");
        var pair=await new ProjectDiff(Versions(lab)).CompareAsync(lab.Project,new(),new(VersionOrigin.Directory,other.Project),null,Ct);
        var row=Assert.Single(pair.Changes);
        var service=new DiffDetails(Versions(lab),new(new()),new(new()),lab.Home,new(lab.Home),new(lab.Home));
        var result=await service.CodeAsync(pair,row,false,Ct);
        Assert.True(result.Structure.Available);
        Assert.NotEmpty(result.Structure.Properties);
        var api=new EngineeringReports(lab.Store,new(lab.Home));
        foreach(var format in Enum.GetValues<EngineeringFormat>())
        {
            var file=await api.WriteAsync(lab.F.Destination,format,()=>EngineeringBook.Diff(pair,new(true),[],row,result.Structure),Ct);
            var data=await File.ReadAllTextAsync(file,Ct);
            Assert.DoesNotContain("privateValue",data);
            Assert.DoesNotContain("otherValue",data);
            Assert.DoesNotContain("Sensitive",data);
            Assert.DoesNotContain(row.From!.Hash,data);
            Assert.Contains(format==EngineeringFormat.Csv?",properties,,":"Propiedades examinadas",data);
        }
    }
}
