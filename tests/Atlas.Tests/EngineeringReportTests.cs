using System.Text.Json;
using Atlas.Core;
using Atlas.Engineering;
using Atlas.Optimizer;
using static Atlas.Tests.EngineeringBuildTests;
using static Atlas.Tests.EngineeringRuleTests;
using static Atlas.Tests.EngineeringSignalHarborTests;

namespace Atlas.Tests;

public class EngineeringReportTests
{
    static CancellationToken Ct=>TestContext.Current.CancellationToken;
    static EngineeringReports Publisher(Lab lab)=>new(lab.Store,new(lab.Home));

    [Theory]
    [InlineData(EvidenceKind.Build,"Station.build")]
    [InlineData(EvidenceKind.Build,"Harbor.bundles")]
    [InlineData(EvidenceKind.Session,"Editor.session")]
    [InlineData(EvidenceKind.Inventory,"Windows.inventory")]
    public async Task PortableCaptureRoundTripsExactlyAndNeverOverwrites(EvidenceKind family,string filename)
    {
        using var lab=new Lab();
        var reader=new MemoryImporter(lab.Store);
        Task<Capture> Import(string file)=>family==EvidenceKind.Build?lab.Import.ImportAsync(lab.Project,file,Ct):reader.ImportAsync(lab.Project,file,family,Ct);
        var source=await Import(Demo(filename));
        var output=await Publisher(lab).CopyCaptureAsync(source,lab.F.Destination,Ct);
        var copy=await Import(output);
        Assert.Equal(source.Id,copy.Id);
        Assert.Equal(source.Digest,copy.Digest);
        Assert.NotEqual(output,await Publisher(lab).CopyCaptureAsync(source,lab.F.Destination,Ct));
        await Assert.ThrowsAsync<MediaException>(()=>Publisher(lab).CopyCaptureAsync(source,lab.Project.Root,Ct));
    }

    [Theory]
    [InlineData(EngineeringFormat.Json)]
    [InlineData(EngineeringFormat.Csv)]
    [InlineData(EngineeringFormat.Html)]
    public async Task EveryReportIsStructuredLocalizedAndShareable(EngineeringFormat format)
    {
        using var lab=new Lab();
        var engine=new BuildAnalysis(lab.Store);
        var api=new MemoryImporter(lab.Store);
        async Task<BuildView> Read(string name)=>await engine.LoadAsync(await lab.Import.ImportAsync(lab.Project,Demo(name),Ct),Ct);
        async Task<SessionView> Session(string name)=>await api.LoadAsync(await api.ImportAsync(lab.Project,Demo(name+".session"),EvidenceKind.Session,Ct),Ct);
        var earlier=await Read("Harbor.build");
        var later=await Read("Station.build");
        var bundles=await Read("Harbor.bundles");
        var a=await Session("Station");
        var b=await Session("Editor");
        var diff=BuildComparison.Compare(earlier,later,BuildMetric.Packed,Ct);
        var device=PlatformProfile.Defaults[0];
        var inventory=await api.ImportAsync(lab.Project,Demo("Windows.inventory"),EvidenceKind.Inventory,Ct);
        var measured=api.Inventory(inventory,Ct).Select(r=>MemoryEstimator.Estimate(r,device)).ToArray();
        var memory=new MemoryResult(lab.Project.Id,Units.Now,device,measured,MemoryTotals.Of(measured),0,0,0,inventory,later.Capture);
        var sim=measured.Where(m=>m.Resource.Texture!=null).Select(m=>MemoryEstimator.Simulate(m,device,new(Format:"BC7"))).ToArray();
        var policy=new OptimizationProfile("Secret-cove",TextureFormat:"BC3");
        var rules=new OptimizationRules(policy,device);
        foreach(var m in measured)rules.Inspect(m);
        var advice=rules.Results().Select(r=>r with {Signature=new(22,33,new string('a',64))}).ToArray();
        var audit=new AnalysisBatch(lab.Project.Id,Units.Now,Units.Now,policy,device,advice,memory,new("clean"),false,null,null,"");
        var plan=OptimizationPlanner.Make(audit,advice.Select(r=>r.Id),Ct);
        var job=new ActionRecord(plan,"project",ActionState.EditorApplied,Units.Now,[new(plan.Steps.First().Path,"Secret-cove","PrivateMessage",0)]);
        ReportOptions o=new(true,true);
        Func<EngineeringBook>[] books=[
            ()=>EngineeringBook.Build(o,later,new(1,2,3),earlier,[earlier.Capture,later.Capture]),
            ()=>EngineeringBook.Build(o,bundles),
            ()=>EngineeringBook.Compare(o,[diff]),
            ()=>EngineeringBook.Session(o,a,b),
            ()=>EngineeringBook.Estimates(o,memory,sim),
            ()=>EngineeringBook.Recommendations(o,audit),
            ()=>EngineeringBook.Plan(o,plan),
            ()=>EngineeringBook.Results(o,job,diff)
        ];
        foreach(var build in books)
        {
            var file=await Publisher(lab).WriteAsync(lab.F.Destination,format,build,Ct);
            var text=await File.ReadAllTextAsync(file,Ct);
            foreach(var sensitive in new[]{"Tidal chart","Assets/","Harbor","Engineering120","Secret-cove","PrivateMessage","Station.exe",later.Header.BuildId,lab.F.Home,"harbor-models.bundle"})
                Assert.DoesNotContain(sensitive,text);
            Assert.DoesNotContain("Review the local log",text);
            Assert.DoesNotContain("Consulta los detalles",text);
            Assert.Contains("Atlas",Path.GetFileName(file));
            if(format==EngineeringFormat.Json)
            {
                using var doc=JsonDocument.Parse(text,new JsonDocumentOptions{AllowDuplicateProperties=false});
                var root=doc.RootElement;
                Assert.Equal("atlas.analysis",root.GetProperty("schema").GetString());
                Assert.True(root.GetProperty("masked").GetBoolean());
                Assert.Equal("es",root.GetProperty("language").GetString());
                Assert.True(root.GetProperty("tables").GetArrayLength()>0);
            }
            else if(format==EngineeringFormat.Html)
            {
                Assert.Contains("default-src 'none'",text);
                Assert.Contains("Alcance y límites",text.Replace("&#237;","í"));
                Assert.Contains("<table>",text);
                Assert.DoesNotContain("<script",text);
                Assert.Contains("<figure>",text);
            }
            else
            {
                Assert.StartsWith("atlas,createdUtc,topic,masked,section,detail,value",text);
                Assert.Contains("limitations",text);
            }
        }
        Assert.Equal(books.Length,Directory.GetFiles(lab.F.Destination).Length);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RepeatedExecutableNamesKeepDistinctReportKeys(bool masked)
    {
        using var lab=new Lab();
        var api=new BuildAnalysis(lab.Store);
        async Task<BuildView> Load(string name)
        {
            var file=Path.Combine(SampleTests.Root,"validation","engineering","reports",name+".build.json");
            return await api.LoadAsync(await lab.Import.ImportAsync(lab.Project,file,Ct),Ct);
        }
        var first=await Load("release");
        var second=await Load("optimized");
        var last=await Load("restored");
        var delta=BuildComparison.Compare(first,[second,last],BuildMetric.Packed,Ct).ToArray();
        var path=await Publisher(lab).WriteAsync(lab.F.Destination,EngineeringFormat.Json,
            ()=>EngineeringBook.Compare(new(Spanish:true,Private:masked),delta),Ct);
        var json=await File.ReadAllTextAsync(path,Ct);
        Assert.Equal(!masked,json.Contains("AtlasPlayer.exe"));
        using var document=JsonDocument.Parse(json);
        var tables=document.RootElement.GetProperty("tables").EnumerateArray().ToDictionary(
            t=>t.GetProperty("name").GetString()!,t=>t.GetProperty("rows"));
        string[] ids=tables["history"].EnumerateArray().Select(r=>r.GetProperty("capture").GetString()!).ToArray();
        Assert.Equal(3,ids.Distinct().Count());
        Assert.Equal(ids[0],tables["comparison"][0].GetProperty("baseline").GetString());
        Assert.Equal(ids[1],tables["comparison"][0].GetProperty("current").GetString());
        Assert.Equal(ids[2],tables["comparison"][1].GetProperty("current").GetString());
    }

    [Fact]
    public async Task PreventsSpreadsheetFormulasAndMarkupInjectionEvenForFullReports()
    {
        using var lab=new Lab();
        var header=new CaptureHeader("atlas.build",1,"header",Units.Now,"Windows","Unity",Label:"  =1+2");
        var capture=await lab.Load(Json(header,new BuildPart("file","@report.dll",12),new BuildPart("step","</td><script>oops</script>",DurationMs:1)));
        var view=await new BuildAnalysis(lab.Store).LoadAsync(capture,Ct);
        Task<string> Save(EngineeringFormat format,CancellationToken ct)=>Publisher(lab).WriteAsync(lab.F.Destination,format,()=>EngineeringBook.Build(new(false,false),view),ct);
        string html=File.ReadAllText(await Save(EngineeringFormat.Html,Ct));
        Assert.Contains("&lt;script&gt;",html);
        Assert.DoesNotContain("<script>",html);
        string csv=File.ReadAllText(await Save(EngineeringFormat.Csv,Ct));
        Assert.Contains("'  =1+2",csv);
        Assert.Contains("'@report.dll",csv);
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(Ct);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>Save(EngineeringFormat.Json,stop.Token));
        Assert.Equal(2,Directory.GetFiles(lab.F.Destination).Length);
    }

    [Fact]
    public void EveryRuleProvidesTechnicalAndLocalizedGuidance()
    {
        var en=new EngineeringLanguage(false);
        var es=new EngineeringLanguage(true);
        foreach(var rule in Enum.GetValues<Rule>())
        {
            var a=en.RuleText(rule);
            var b=es.RuleText(rule);
            Assert.NotEqual(a.Title,b.Title);
            Assert.NotEqual(a.Cause,b.Cause);
            Assert.NotEqual(a.Description,b.Description);
            Assert.NotEqual(a.Next,b.Next);
        }
    }
}
