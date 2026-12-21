using Atlas.Analytics;
using Atlas.Core;
using Atlas.Engineering;
using Atlas.Infrastructure;
using static Atlas.Tests.EngineeringBuildTests;
using static Atlas.Tests.EngineeringRuleTests;

namespace Atlas.Tests;

public class EngineeringRegressionTests
{
    static CancellationToken Ct=>TestContext.Current.CancellationToken;
    static readonly CaptureHeader Header=new("atlas.build",1,"header",Units.Now,"Windows","Unity",
        "6000.3.8f1","Test","Development","",600,Detailed:true,Result:"Succeeded",Synthetic:true);

    [Fact]
    public async Task TestEvidenceIsIdentifiedInExportsAndBlocksEvenRealLocalSteps()
    {
        using var lab=new Lab();
        var path=lab.F.Put("Logs/issue.txt","kept");
        var p=await Scan(lab);
        var file=new BuildPart("file","Test.exe",600);
        var capture=await lab.Load(Json(Header,file));
        var current=await lab.Load(Json(Header with {Synthetic=false},file));
        var input=new AnalysisRequest(OptimizationProfile.Defaults[0],PlatformProfile.Defaults[0],new(),Build:current,Previous:capture);
        var service=Analysis(lab);
        var batch=await service.RunAsync(p,new(),input,Ct);
        Assert.True(batch.Synthetic);
        var plan=OptimizationPlanner.Make(batch,batch.Items.Where(x=>x.Applicable).Select(x=>x.Id),Ct);
        Assert.Single(plan.Steps);
        Assert.Contains("syntheticPlan",plan.Conflicts);
        Assert.False(plan.Ready);
        var executor=new OptimizationExecutor(lab.Store,lab.Catalog,lab.Home,service,new(lab.Catalog,new(),new()));
        await Assert.ThrowsAsync<EngineeringException>(()=>executor.PrepareAsync(p,plan,null,Ct));
        Assert.Equal("kept",await File.ReadAllTextAsync(path,Ct));
        var reports=new EngineeringReports(lab.Store,new(lab.Home));
        var a=await reports.WriteAsync(lab.F.Destination,EngineeringFormat.Html,()=>EngineeringBook.Recommendations(new(),batch),Ct);
        var b=await reports.WriteAsync(lab.F.Destination,EngineeringFormat.Html,()=>EngineeringBook.Plan(new(true),plan),Ct);
        Assert.Contains("Synthetic inputs",await File.ReadAllTextAsync(a,Ct));
        Assert.Contains("solo lectura",await File.ReadAllTextAsync(b,Ct));
        var local=await service.RunAsync(p,new(),input with {Profile=OptimizationProfile.Defaults[9]},Ct);
        Assert.False(local.Synthetic);
        Assert.Null(local.BuildId);
    }

    [Fact]
    public async Task ScannerReusesFullYamlHashesButNeverAPartialRead()
    {
        using var lab=new Lab();
        string yaml="%YAML 1.1\n--- !u!21 &2100\nMaterial:\n  m_Name: ñ-"+new string('a',100000);
        string file=lab.F.Put("Assets/A.mat",yaml);
        string peer=lab.F.Put("Assets/B.mat",yaml);
        lab.F.Put("Assets/Unsupported.mat",new string('x',32000));
        lab.F.Put("Assets/Raw.asset","a\0"+new string('g',10000));
        var p=await Scan(lab);
        var db=lab.Catalog;
        var hash=await Streams.HashAsync(file,Ct);
        Assert.Equal(hash,db.FileAt(p.Id,"Assets/A.mat")!.Hash);
        Assert.Equal(hash,db.FileAt(p.Id,"Assets/B.mat")!.Hash);
        Assert.Null(db.FileAt(p.Id,"Assets/Unsupported.mat")!.Hash);
        Assert.Null(db.FileAt(p.Id,"Assets/Raw.asset")!.Hash);
        Assert.DoesNotContain(db.HashCandidates(p.Id,Ct,true),x=>x.Path is "Assets/A.mat" or "Assets/B.mat");
        var service=Analysis(lab);
        var input=new AnalysisRequest(OptimizationProfile.Defaults[0],PlatformProfile.Defaults[0],new());
        var result=await service.RunAsync(p,new(),input,Ct);
        var d=Assert.Single(result.Items,x=>x.Rule==Rule.Duplicate);
        Assert.Equal(new FileInfo(file).Length,d.Savings.Source);
        Assert.Equal(db.IndexedAssets(p.Id,Ct).Sum(x=>x.File.Bytes),result.Before!.Source);
        Assert.Equal(p.TotalBytes,result.Before.Local);
        await File.AppendAllTextAsync(peer,"\nextra",Ct);
        var next=await Scan(lab);
        Assert.DoesNotContain((await service.RunAsync(next,new(),input,Ct)).Items,x=>x.Rule==Rule.Duplicate);
        Assert.Equal(await Streams.HashAsync(peer,Ct),db.FileAt(p.Id,"Assets/B.mat")!.Hash);
    }

    [Fact]
    public async Task OnlyLocallySelectedOutputsHaveLocationsAndChangesBlockReveal()
    {
        using var lab=new Lab();
        var root=lab.F.Destination;
        Directory.CreateDirectory(Path.Combine(root,"Assets"));
        var file=Path.Combine(root,"Assets","Generated.bin");
        await File.WriteAllTextAsync(file,"123",Ct);
        var capture=await lab.Import.RegisterFolderAsync(lab.Project,root,Ct,hashFiles:true);
        var views=new BuildAnalysis(lab.Store);
        var result=await views.LoadAsync(capture,Ct);
        Assert.True(result.LocalFolder);
        var output=Assert.Single(result.Files);
        Assert.Empty(result.Packed);
        Assert.Equal(root,await lab.Import.LocateOutputAsync(result,output,Ct));
        await File.WriteAllTextAsync(file,"321",Ct);
        Assert.Equal("changed",(await Assert.ThrowsAsync<EngineeringException>(()=>lab.Import.LocateOutputAsync(result,output,Ct))).Code);
        var h=capture.Header with {Label="Historical JSON"};
        var remote=await views.LoadAsync(await lab.Load(Json(h,new BuildPart("file","Assets/Generated.bin",3))),Ct);
        Assert.False(remote.LocalFolder);
        await Assert.ThrowsAsync<EngineeringException>(()=>lab.Import.LocateOutputAsync(remote,remote.Files[0],Ct));
        await Assert.ThrowsAsync<EngineeringException>(()=>lab.Load(Json(h,new BuildPart("asset","Assets/A.mat",3))));
    }

    [Fact]
    public async Task OutputPotentialNeedsLocalHashesAndStaysSeparateFromSourceAndDisk()
    {
        using var lab=new Lab();
        var p=await Scan(lab);
        foreach(var file in new[]{"A.data","B.data","C.data","D.data"})
            await File.WriteAllTextAsync(Path.Combine(lab.F.Destination,file),file=="D.data"?"XYZ":"abc",Ct);
        var unverified=await lab.Import.RegisterFolderAsync(p,lab.F.Destination,Ct);
        var verified=await lab.Import.RegisterFolderAsync(p,lab.F.Destination,Ct,hashFiles:true);
        var service=Analysis(lab);
        var options=new AnalysisRequest(OptimizationProfile.Defaults[7],PlatformProfile.Defaults[0],new(),Build:unverified);
        Assert.DoesNotContain((await service.RunAsync(p,new(),options,Ct)).Items,x=>x.Rule==Rule.DuplicateOutput);
        var batch=await service.RunAsync(p,new(),options with {Build=verified},Ct);
        var group=Assert.Single(batch.Items,x=>x.Rule==Rule.DuplicateOutput);
        Assert.True(group.OutputPath);
        Assert.Equal(3,group.Files.Length);
        Assert.Equal(new Savings(Build:6),group.Savings);
        var plan=OptimizationPlanner.Make(batch,[group.Id],Ct);
        Assert.Equal(group.Savings,plan.Potential);
        Assert.False(plan.Ready);
        Assert.Empty(plan.Steps);
        Assert.Null(plan.AuthorizedScope.Build);
    }

    [Fact]
    public async Task ReuseRequiresTheSameCaptureAndMissingGraphCannotProveDeletion()
    {
        using var lab=new Lab();
        var file=new BuildPart("file","Demo_Data/player.assets",600);
        var part=new BuildPart("asset","Assets/Chart.png",500);
        var a=await lab.Load(Json(Header,file,part,new BuildPart("edge","Assets/Bay.mat",Target:part.Path)));
        var b=await lab.Load(Json(Header with {Utc=Units.Now+1},file,part));
        var views=new BuildAnalysis(lab.Store);
        var first=await views.LoadAsync(a,Ct);
        Assert.Same(first,await views.LoadAsync(a with {},Ct));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>views.LoadAsync(a,new CancellationToken(true)));
        await Assert.ThrowsAsync<EngineeringException>(()=>views.LoadAsync(a with {Project=a.Project+1},Ct));
        var second=await views.LoadAsync(b,Ct);
        var comparison=BuildComparison.Compare(first,second,BuildMetric.Packed,Ct);
        Assert.Contains("missingGraph",comparison.Warnings);
        Assert.Empty(comparison.Links);
    }

    [Fact]
    public async Task LockedGeneratedFileIsNeverScoredAsRecoverable()
    {
        using var lab=new Lab();
        var file=lab.F.Put("Logs/recent.log","Debug");
        var p=await Scan(lab);
        using var held=new FileStream(file,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
        var settings=OptimizationProfile.Defaults[0];
        var result=await Analysis(lab).RunAsync(p,new(),new(settings,PlatformProfile.Defaults[0],new()),Ct);
        var item=Assert.Single(result.Items,x=>x.Path=="Logs/recent.log");
        Assert.False(item.Applicable);
        Assert.Equal(EvidenceQuality.Insufficient,item.Confidence);
        Assert.Null(item.Savings.Local);
        Assert.Equal(Ranking.Score(item,settings.Ranking),item.Priority);
        Assert.Equal(Ranking.Sort(result.Items,OrderMetric.Priority),result.Items);
    }
}
