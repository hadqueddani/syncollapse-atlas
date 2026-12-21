using Atlas.Analytics;
using Atlas.Core;
using Atlas.Engineering;
using Atlas.Unity;
using static Atlas.Tests.EngineeringBuildTests;
using static Atlas.Tests.PerformanceTests;

namespace Atlas.Tests;

public class AssetIntelligenceTests
{
    static CancellationToken Ct=>TestContext.Current.CancellationToken;
    internal static string Asset(Lab lab,string name,int guid,string data="",string meta="")
    {
        var path="Assets/"+name;
        lab.F.Put(path,data);
        lab.F.Put(path+".meta",$"fileFormatVersion: 2\nguid: {guid:x32}\n"+meta);
        return path;
    }
    internal static string Yaml(params int[] guids)=>"%YAML 1.1\n--- !u!1 &1\nGameObject:\n"+
        string.Join("\n",guids.Select(x=>$"  obj: {{fileID: 4200000, guid: {x:x32}, type: 3}}"))+"\n";

    internal static async Task<UsageGraph> Analyze(Lab lab,UsageOptions? options=null)
    {
        await new Scanner(lab.Catalog,new(),new()).ScanAsync(lab.Project,Ct);
        return await new AssetIntelligence(lab.Catalog,lab.Store).AnalyzeAsync(lab.Project,options??new(),Ct);
    }
    [Fact]
    public async Task EnabledScenesTransitiveChainsExclusiveSharedSubAssetsAndCycles()
    {
        using var lab=new Lab();
        var start=Asset(lab,"Start.unity",1,Yaml(4,8));
        var side=Asset(lab,"Side.unity",2,Yaml(5));
        var off=Asset(lab,"Off.unity",3,Yaml(9));
        var ship=Asset(lab,"Ship.prefab",4,Yaml(5));
        var mat=Asset(lab,"Glow.mat",5,Yaml(6,7));
        var tex=Asset(lab,"Light.png",6);
        var loop=Asset(lab,"Ripple.asset",7,Yaml(5));
        var only=Asset(lab,"Only.png",8);
        var offAsset=Asset(lab,"Off.png",9);
        var unused=Asset(lab,"Maybe.png",10);
        lab.F.Put("ProjectSettings/EditorBuildSettings.asset", """
            %YAML 1.1
            EditorBuildSettings:
              m_Scenes:
              - enabled: 1
                path: Assets/Start.unity
                guid: 00000000000000000000000000000001
              - enabled: 1
                path: Assets/Side.unity
                guid: 00000000000000000000000000000002
              - enabled: 0
                path: Assets/Off.unity
                guid: 00000000000000000000000000000003
            """);
        var graph=await Analyze(lab);
        UsageNode N(string path)=>graph.Find(path)!;
        Assert.True(N(start).EntryPoint);
        Assert.True(N(side).Reachable);
        Assert.False(N(off).Reachable);
        Assert.False(N(offAsset).Reachable);
        Assert.Equal(UsageState.Referenced,N(offAsset).State);
        Assert.Equal(UsageState.PotentiallyUnused,N(unused).State);
        Assert.True(N(only).Exclusive);
        Assert.True(N(tex).Shared);
        Assert.Equal(1,graph.Components);
        Assert.Equal(N(loop).Cycle,N(mat).Cycle);Assert.True(N(mat).Cycle>0);
        Assert.Equal([start,ship,mat,tex],graph.Chain(N(start),N(tex),Ct).Select(x=>x.Path));
        Assert.Equal([side,mat,tex],graph.Chain(N(tex)).Select(x=>x.Path));
        Assert.Contains(N(tex).Evidence,x=>x is {Signal:UsageSignal.SubAsset,FileId:4200000,Line:4});
        Assert.Equal(5,graph.Traverse(N(start),false,Ct).Count());
        Assert.Contains(graph.Traverse(N(tex),true,Ct),x=>x.Node==N(start));
        var rerun=await Analyze(lab);
        Assert.True(rerun.CacheHits>=10);
        lab.F.Put(ship,Yaml(6,10));
        Assert.True((await Analyze(lab)).Find(unused)!.Reachable);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>new AssetIntelligence(lab.Catalog,lab.Store)
            .AnalyzeAsync(lab.Project,new(),new(true)));
    }

    [Fact]
    public async Task CodeConfigurationBundlesAddressesAssemblyConstraintsAndMissingKeys()
    {
        using var lab=new Lab();
        var a=Asset(lab,"Resources/Sfx/Signal.wav",1);
        var b=Asset(lab,"Wave.png",2);
        var c=Asset(lab,"Ship.obj",3,"v 0 1 0","assetBundleName: vessels\n");
        var d=Asset(lab,"StreamingAssets/chart.xml",4,"<root><path>Assets/Poster.png</path></root>");
        var e=Asset(lab,"Poster.png",5);
        var p=Asset(lab,"Extras/Config.json",6,"""{"asset":"Assets/Ship.obj"}""");
        var skip=Asset(lab,"Extras/Test.dat",7);
        var address=Asset(lab,"AddressableAssetsData/Group.asset",8,Yaml()+"""
              - m_GUID: 00000000000000000000000000000002
                m_Address: sea
            """);
        Asset(lab,"Game/Keys.cs",9,"class Keys { public const string Wave = \"sea\"; }");
        Asset(lab,"Game/Runtime.asmdef",10,"""{"name":"Runtime","references":["Shared"],"defineConstraints":["USE_WAVE"]}""");
        var shared=Asset(lab,"Shared/Shared.asmdef",11,"""{"name":"Shared"}""");
        var editor=Asset(lab,"Editor/Dock.cs",12,"class Dock {}");
        var loader=Asset(lab,"Game/Loader.cs",13,"""
            class Loader {
                void Go(string key){
                    Resources.Load("Sfx/" + "Signal");
                    Addressables.LoadAssetAsync<Texture>(Keys.Wave);
                    bundle.LoadAsset<GameObject>("Ship");
                    File.ReadAllText(Path.Combine(Application.streamingAssetsPath, "chart.xml"));
                    Resources.Load(key);
                    Custom.Fetch("Poster");
                    File.ReadAllBytes("registered/external.bin");
                }
            }
            """);
        var missing=Asset(lab,"Missing.prefab",14,Yaml(123));
        var options=new UsageOptions(["Assets/Extras/*.json"],["Assets/*Test.dat"],[new("Custom.Fetch","Assets/{key}.png")],
            ["USE_WAVE"],["registered/external.bin"]);
        var graph=await Analyze(lab,options);
        UsageNode N(string path)=>graph.Find(path)!;
        foreach(var key in new[]{a,b,c,d,e,"registered/external.bin"})
            Assert.Contains(N(loader).Outgoing,x=>x.Target.Path==key && x.Enabled);
        Assert.Contains(N(b).Incoming,x=>x.Source.Path==address);
        Assert.Contains(N(e).Incoming,x=>x.Source.Path==d);
        Assert.Contains(N(c).Evidence,x=>x is {Signal:UsageSignal.Bundle,Detail:"vessels"});
        Assert.Contains(N(c).Incoming,x=>x.Source.Path==p);
        Assert.True(N(p).EntryPoint);
        Assert.Equal(UsageState.Excluded,N(skip).State);
        Assert.Equal(UsageState.EditorOnly,N(editor).State);
        Assert.Equal(UsageState.MissingReference,N(missing).State);
        Assert.Equal(UsageState.DynamicallyReferenced,N(b).State);
        Assert.Equal("Runtime",N(loader).Assembly);
        Assert.Contains(graph.Traverse(N(loader),false,Ct),x=>x.Node==N(shared));
        Assert.Contains(N(loader).Evidence,x=>x.Signal==UsageSignal.Dynamic);
        var inactive=await Analyze(lab,options with { Symbols=[] });
        Assert.True(inactive.Find(loader)!.Conditional);
        Assert.All(inactive.Find(loader)!.Outgoing,x=>Assert.False(x.Enabled));
    }

    [Fact]
    public async Task DuplicateGuidsMalformedXmlAndPartialDataAreNeverCleanEvidence()
    {
        using var lab=new Lab();
        var a=Asset(lab,"First.png",2);
        var b=Asset(lab,"Second.png",2);
        var yaml=Asset(lab,"Ref.mat",3,Yaml(2));
        var bad=Asset(lab,"Config.xml",4,"<!DOCTYPE root [<!ENTITY txt SYSTEM 'file:///missing'>]><root>&txt;</root>");
        var other=Asset(lab,"Unknown.png",5);
        var graph=await Analyze(lab);
        Assert.True(graph.Find(a)!.Ambiguous && graph.Find(b)!.Ambiguous);
        Assert.All(graph.Find(yaml)!.Outgoing,x=>Assert.False(x.Enabled));
        Assert.True(graph.Find(bad)!.Gap);
        Assert.True(graph.ReadGaps>0);
        Assert.Equal(UsageState.UnresolvedUsage,graph.Find(other)!.State);
    }

    [Fact]
    public async Task ObservationsBelongToSessionAndSceneAndCannotCertifyANewerAsset()
    {
        using var lab=new Lab();
        var a=Asset(lab,"Tower.png",1);
        var b=Asset(lab,"Sky.png",2);
        var c=Asset(lab,"Boat.png",3);
        var d=Asset(lab,"OnlyInBuild.png",4);
        var header=Header;
        var session=Json(header,Packet(0,6,_=>16000),
            new PerformanceEvent("event",1,PerformanceEventType.Asset,"tower","Dock",a,FileId:21),
            new PerformanceEvent("event",2,PerformanceEventType.Resident,"sky","Dock",b),
            new PerformanceEvent("event",3,PerformanceEventType.Asset,"sky","Bay",b),
            new PerformanceEvent("event",4,PerformanceEventType.Asset,"boat","Bay",c));
        await new PerformanceSessions(lab.Store).ImportAsync(lab.Project,lab.F.Put("Play.json",session),Ct);
        await lab.Load(Json(new("atlas.build",1,"header",Units.Now,"Windows","Unity",Detailed:true),
            new BuildPart("file","Output.bin",40),new BuildPart("asset",d,10)));
        File.SetLastWriteTimeUtc(Path.Combine(lab.Project.Root,c),new DateTime(header.Utc,DateTimeKind.Utc).AddDays(1));
        var graph=await Analyze(lab);
        Assert.Equal(UsageState.RuntimeObserved,graph.Find(a)!.State);
        Assert.Equal(UsageState.IncludedInBuild,graph.Find(d)!.State);
        Assert.Equal(UsageState.UnresolvedUsage,graph.Find(c)!.State);
        Assert.Equal(2,graph.Scopes.Count);
        var diff=graph.Compare(graph.Scopes[0],graph.Scopes[1],Ct).ToArray();
        Assert.Equal(b,Assert.Single(diff,x=>x.Left && x.Right).Asset.Path);
        Assert.Contains(graph.Observations,x=>x.Asset.Path==a && x.FileId==21);
        Assert.Contains(graph.Observations,x=>x.Asset.Path==c && x.Historical);
    }
}
