using Atlas.Analytics;
using Atlas.Core;
using Atlas.Engineering;
using Atlas.Optimizer;
using static Atlas.Tests.EngineeringBuildTests;

namespace Atlas.Tests;

public class EngineeringRuleTests
{
    static CancellationToken Ct=>TestContext.Current.CancellationToken;
    internal static OptimizationAnalysis Analysis(Lab lab)
    {
        var reader=new MemoryImporter(lab.Store);
        return new(lab.Catalog,lab.Store,new(lab.Catalog,lab.Store,reader,new(new ToolProcess()),new(lab.Home)),reader,
            new(lab.Catalog,new()),new(lab.Store));
    }

    internal static async Task<Project> Scan(Lab lab)
    {
        await new Scanner(lab.Catalog,new(),new()).ScanAsync(lab.Project,Ct);
        return lab.Catalog.Get(lab.Project.Id)!;
    }

    static readonly PlatformProfile Device=PlatformProfile.Defaults[0];
    static readonly OptimizationProfile Policy=new("Lab",TextureLimit:2048,TextureFormat:"BC3");
    internal static readonly ResourceSpec Sprite=new("resource","Assets/Large.png","12345678123456781234567812345678","tex",500,100,110,
        "Sprite","TextureImporter",Texture:new(4096,4096,"RGBA32",true,true),Platform:"Windows",
        MetaHash:new string('a',64),SourceHash:new string('b',64));

    [Fact]
    public void SettingsAreMergedByObjectBeforeComputingSavings()
    {
        var estimate=MemoryEstimator.Estimate(Sprite,Device);
        var engine=new OptimizationRules(Policy,Device);
        engine.Inspect(estimate);
        var items=engine.Results().Select(a=>a with {Signature=new(500,100,Sprite.SourceHash)}).ToArray();
        Assert.Equal(4,items.Length);
        Assert.Equal(3,items.Count(a=>a.Execution==Execution.EditorReview));
        Assert.False(items.Single(x=>x.Rule==Rule.TextureReadable).Applicable);
        var memory=new MemoryResult(1,1,Device,[estimate],MemoryTotals.Of([estimate]),0,0,0,null,null);
        AnalysisBatch batch=new(1,1,Units.Now,Policy,Device,items,memory,new("none"),false,null,null,"");
        var plan=OptimizationPlanner.Make(batch,items.Select(x=>x.Id),Ct);
        Assert.True(plan.Ready);
        var step=Assert.Single(plan.Steps);
        Assert.Equal([ChangeAction.TextureLimit,ChangeAction.TextureEncoding,ChangeAction.DisableMips],step.Changes.Select(c=>c.Action));
        Assert.Equal(estimate.Gpu-4*Units.MiB,plan.AuthorizedScope.Gpu);
        Assert.Equal(estimate.Cpu-4*Units.MiB,plan.AuthorizedScope.Cpu);
        Assert.Equal(estimate.Cpu,plan.Potential.Cpu);
        Assert.Null(plan.AuthorizedScope.Build);
        var conflict=items.Single(x=>x.Rule==Rule.TextureSize) with {Id="other",Suggestion=new(ChangeAction.TextureLimit,"1024")};
        var blocked=OptimizationPlanner.Make(batch with {Items=[..items,conflict]},items.Select(x=>x.Id).Append(conflict.Id),Ct);
        Assert.False(blocked.Ready);
        Assert.Contains("conflictingValues",blocked.Conflicts);
        Assert.Throws<EngineeringException>(()=>OptimizationPlanner.Make(batch,["wrong"],Ct));
    }

    [Fact]
    public void TimingAndCpuSafetyAndStableIgnoreDecisions()
    {
        var engine=new OptimizationRules(Policy with {ProtectTiming=false},Device);
        var song=Sprite with {Path="Assets/Music/Main.wav",Texture=null,Importer="AudioImporter",Audio=new(96_000*120,96000,2,16,
            LoadPolicy.DecompressOnLoad,"PCM",Music:true)};
        engine.Inspect(MemoryEstimator.Estimate(song,Device));
        Assert.Contains(engine.Results(),a=>a.Rule==Rule.LongAudio);
        Assert.All(engine.Results(),a=>Assert.False(a.Applicable));
        var ignore=new OptimizationRules(Policy,Device,ignore:engine.Results().Select(x=>x.Id));
        ignore.Inspect(MemoryEstimator.Estimate(song,Device));
        Assert.Empty(ignore.Results());
        var exclude=new OptimizationRules(Policy,Device,[Sprite.Path]);
        exclude.Inspect(MemoryEstimator.Estimate(Sprite,Device));
        Assert.Empty(exclude.Results());
        var max=new OptimizationRules(OptimizationProfile.Defaults[1],Device);
        max.Inspect(MemoryEstimator.Estimate(Sprite,Device));
        Assert.DoesNotContain(max.Results(),a=>a.Applicable);
        var unverified=new OptimizationRules(Policy,Device);
        unverified.Inspect(MemoryEstimator.Estimate(Sprite with {Origin=DataOrigin.Sidecar},Device));
        Assert.DoesNotContain(unverified.Results(),a=>a.Applicable);
    }

    [Fact]
    public void ProfilesRoundTripHaveRealRulesAndAdjustableMetricWeights()
    {
        using var f=new Fixture();
        foreach (var p in OptimizationProfile.Defaults)
            Assert.Equal(Exchange.Pack(p),Exchange.Pack(OptimizationProfile.Import(p.Export(f.Destination))));
        var rules=new OptimizationRules(Policy,Device);
        rules.Add(Rule.Duplicate,"Assets",["a"],"test",savings:new(Source:20*Units.MiB));
        rules.Add(Rule.BuildRegression,"Build",["b"],"test",savings:new(Build:20*Units.MiB));
        var items=rules.Results();
        Assert.Equal("a",Ranking.Sort(items,OrderMetric.Source).First().Path);
        Assert.Equal("b",Ranking.Sort(items,OrderMetric.Build).First().Path);
        Assert.Equal("a",items.MaxBy(x=>Ranking.Score(x,new(Source:100,Build:0)))!.Path);
        Assert.Equal("b",items.MaxBy(x=>Ranking.Score(x,new(Source:0,Build:100)))!.Path);
        Assert.Throws<EngineeringException>(()=>(Policy with {TextureLimit=599}).Validate());
        Assert.Throws<EngineeringException>(()=>OptimizationProfile.Import(f.Put("bad.json","{}")));
    }

    [Fact]
    public async Task IntegratedEvidenceHonorsDynamicLoadingAndNeverDeletesDuplicates()
    {
        using var lab=new Lab();
        lab.F.Put("Assets/Sun.mat","light");
        lab.F.Put("Assets/Twin.mat","light");
        lab.F.Put("Assets/Resources/Dynamic.mat","loaded by name");
        lab.F.Put("Assets/Sun.mat.meta","guid: 12345678123456781234567812345678");
        lab.F.Put("Assets/Resources/Dynamic.mat.meta","guid: 52345678123456781234567812345678");
        lab.F.Put("Library/ShaderCache/unity.cache","cached");
        lab.F.Put("Temp/UnityLockfile","lock");
        lab.F.Put("Temp/other.meta","sidecar");
        lab.F.Put("Logs/unity.log","diagnostic");
        var p=await Scan(lab);
        var result=await Analysis(lab).RunAsync(p,new(),new(Policy,Device,new()),Ct);
        var duplicate=Assert.Single(result.Items,a=>a.Rule==Rule.Duplicate);
        Assert.Equal(5,duplicate.Savings.Source);
        Assert.False(duplicate.Applicable);
        Assert.Contains(result.Items,a=>a.Rule==Rule.NoReferences && a.Path=="Assets/Sun.mat" && !a.Applicable && a.Savings.Source==null);
        Assert.DoesNotContain(result.Items,a=>a.Rule==Rule.NoReferences && a.Path.Contains("Dynamic"));
        var apply=result.Items.Where(x=>x.Applicable).ToArray();
        Assert.Equal(2,apply.Length);
        Assert.All(apply,a=>Assert.True(RecoveryRules.Eligible(a.Path)));
        var only=await Analysis(lab).RunAsync(p,new(),new(OptimizationProfile.Defaults[9],Device,new()),Ct);
        Assert.Equal(2,only.Items.Length);
        Assert.Equal("cached",File.ReadAllText(Path.Combine(lab.F.Project,"Library","ShaderCache","unity.cache")));
    }
}
