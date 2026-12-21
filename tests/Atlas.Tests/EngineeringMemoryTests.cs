using Atlas.Analytics;
using Atlas.Core;
using Atlas.Engineering;
using Atlas.Optimizer;
using static Atlas.Tests.EngineeringBuildTests;

namespace Atlas.Tests;

public class EngineeringMemoryTests
{
    static CancellationToken Ct=>TestContext.Current.CancellationToken;
    static CaptureHeader H=>new("atlas.session",1,"header",Units.Now,"Windows","Editor","6000.3.8f1",Synthetic:true);
    static SamplePoint Point(int i,long usage,bool inventory=true) =>
        new("sample",i,i*1000L,i*60,"Harbor",usage,100000,2500,12000,128,i/4,inventory);

    [Fact]
    public async Task MeasurementsHaveIndependentCountersAndObjectDiffs()
    {
        using var lab=new Lab();
        var api=new MemoryImporter(lab.Store);
        string raw=Json(H,Point(0,100),new ObjectObservation("object",0,"a","Ambient","AudioClip",200),
            new ObjectObservation("object",0,"b","Rock","Mesh",500),
            Point(1,10000,false),Point(2,200),new ObjectObservation("object",2,"a","Ambient","AudioClip",800),
            new ObjectObservation("object",2,"c","Buoy","Texture2D",412,SharedBytes:32,Method:"fixture"));
        var capture=await api.ImportAsync(lab.Project,lab.F.Put("session.json",raw),EvidenceKind.Session,Ct);
        var session=await api.LoadAsync(capture,Ct);
        Assert.Equal(10000,session.Used.Peak);
        Assert.Equal(10300d/3,session.Used.Average);
        Assert.Equal(12000,session.Graphics.Peak);
        Assert.False(session.SustainedGrowth);
        Assert.False(session.Between(0,1).Comparable);
        var diff=session.Between(0,2);
        Assert.Equal("c",Assert.Single(diff.Loaded).Id);
        Assert.Equal(32,Assert.Single(diff.Loaded).SharedBytes);
        Assert.Equal("b",Assert.Single(diff.Unloaded).Id);
        Assert.Equal(600,Assert.Single(diff.Changed).Delta);
        var other=await api.ImportAsync(lab.Project,lab.F.Put("second.json",Json(H with {Origin="DevelopmentPlayer"},
            Point(0,500))),EvidenceKind.Session,Ct);
        var difference=(await api.LoadAsync(other,Ct)).Compare(session);
        Assert.Equal(-9500,difference.PeakDelta);
        Assert.Contains("originMismatch",difference.Warnings);
        Assert.Contains("synthetic",difference.Warnings);
    }

    [Fact]
    public async Task RequireRepeatedGrowthWithCollectionsAndStableScene()
    {
        using var lab=new Lab();
        var api=new MemoryImporter(lab.Store);
        var entries=Enumerable.Range(0,12).Select(i=>Point(i,i*Units.MiB,false)).ToArray();
        async Task<SessionView> With(params SamplePoint[] rows) =>
            await api.LoadAsync(await api.ImportAsync(lab.Project,lab.F.Put("timeline.json",Json(H,rows)),EvidenceKind.Session,Ct),Ct);
        Assert.True((await With(entries)).SustainedGrowth);
        Assert.False((await With(entries.Select(p=>p with { Collections=0 }).ToArray())).SustainedGrowth);
        Assert.False((await With(entries.Select(p=>p.Index==9?p with { Scene="Other" }:p).ToArray())).SustainedGrowth);
        await Assert.ThrowsAsync<EngineeringException>(()=>With(Point(0,100),Point(2,200)));
        await Assert.ThrowsAsync<EngineeringException>(()=>With(Point(0,100),Point(1,-1)));
        Assert.Equal(3,lab.Store.History(lab.Project.Id,EvidenceKind.Session).Count);
    }

    [Fact]
    public async Task IndexedOfflineInputsUsePlatformOverridesAndInvalidateOnMetaEdit()
    {
        using var lab=new Lab();
        var img=Directory.EnumerateFiles(Path.Combine(SampleTests.Sample,"Assets","Harbor","Textures"),"*.png").First();
        var path=lab.F.Put("Assets/Shore.png","");
        File.Copy(img,path,true);
        var yaml="""
            fileFormatVersion: 2
            guid: a822023fe3b9369488966793e8125392
            TextureImporter:
              mipmaps:
                enableMipMap: 1
              isReadable: 1
              platformSettings:
              - serializedVersion: 4
                buildTarget: DefaultTexturePlatform
                maxTextureSize: 32
                textureFormat: 4
                overridden: 0
              - serializedVersion: 4
                buildTarget: Android
                maxTextureSize: 16
                textureFormat: 50
                overridden: 1
            """;
        lab.F.Put("Assets/Shore.png.meta",yaml);
        var scanner=new Scanner(lab.Catalog,new(),new());
        await scanner.ScanAsync(lab.Project,Ct);
        var project=lab.Catalog.Get(lab.Project.Id)!;
        var analysis=new MemoryAnalysis(lab.Catalog,lab.Store,new(lab.Store),new(new ToolProcess()),new(lab.Home));
        var windows=PlatformProfile.Defaults[0];
        var first=await analysis.AnalyzeAsync(project,windows,Ct);
        var measured=Assert.Single(first.Items);
        Assert.Equal("RGBA32",measured.Resource.Texture!.Format);
        Assert.True(measured.Cpu>0);
        Assert.Equal(measured.Gpu,measured.Cpu);
        Assert.Equal(1,(await analysis.AnalyzeAsync(project,windows,Ct)).Reused);
        var android=await analysis.AnalyzeAsync(project,PlatformProfile.Defaults[3],Ct);
        Assert.Equal("ASTC_6x6",Assert.Single(android.Items).Resource.Texture!.Format);
        lab.F.Put("Assets/Shore.png.meta",yaml.Replace("isReadable: 1","isReadable: 0")+"\n");
        var changed=await analysis.AnalyzeAsync(project,windows,Ct);
        Assert.Equal(1,changed.Unavailable);
        await scanner.ScanAsync(project,Ct);
        await Assert.ThrowsAsync<EngineeringException>(()=>analysis.AnalyzeAsync(project,windows,Ct));
        var current=await analysis.AnalyzeAsync(lab.Catalog.Get(project.Id)!,windows,Ct);
        Assert.Equal(0,Assert.Single(current.Items).Cpu);
        Assert.Equal(0,current.Reused);
    }

    [Fact]
    public async Task MissingObservationFieldsAreNotMeasurementsOfZero()
    {
        using var lab=new Lab();
        var api=new MemoryImporter(lab.Store);
        var sample=new SamplePoint("sample",0,0,0,"Shore",UsedBytes:10,Inventory:true);
        var withoutTime=new{kind="sample",index=0,frame=0,scene="Shore",usedBytes=0};
        var withoutBytes=new{kind="object",index=0,id="A",name="Geometry",type="Mesh"};
        foreach(var raw in new[]{Json(H,withoutTime),Json(H,sample,withoutBytes)})
        {
            var file=lab.F.Put("broken.json",raw);
            await Assert.ThrowsAsync<EngineeringException>(()=>api.ImportAsync(lab.Project,file,EvidenceKind.Session,Ct));
        }
        Assert.Empty(lab.Store.History(lab.Project.Id,EvidenceKind.Session,1));
        var ok=lab.F.Put("zero.json",Json(H,sample,new ObjectObservation("object",0,"A","Geometry","Mesh",0)));
        var capture=await api.ImportAsync(lab.Project,ok,EvidenceKind.Session,Ct);
        Assert.Equal(0,Assert.Single((await api.LoadAsync(capture,Ct)).Objects[0]).NativeBytes);
    }

    [Fact]
    public async Task ARealInventoryCannotSilentlyAcceptASyntheticObject()
    {
        using var lab=new Lab();
        var api=new MemoryImporter(lab.Store);
        var h=H with {Schema="atlas.inventory",Origin="AssetDatabase",Synthetic=false};
        var row=new ResourceSpec("resource","Assets/W.png","","1",1000,0,0,Texture:new(256,256,"RGBA32"),Synthetic:true);
        var file=lab.F.Put("mixed.json",Json(h,row));
        var issue=await Assert.ThrowsAsync<EngineeringException>(()=>api.ImportAsync(lab.Project,file,EvidenceKind.Inventory,Ct));
        Assert.Equal("schema",issue.Code);
        Assert.Empty(lab.Store.History(lab.Project.Id,EvidenceKind.Inventory,5));
        var mock=await api.ImportAsync(lab.Project,lab.F.Put("marked.json",Json(h with {Synthetic=true},
            row with {Synthetic=false})),EvidenceKind.Inventory,Ct);
        Assert.True(Assert.Single(api.Inventory(mock,Ct)).Synthetic);
    }

    [Fact]
    public async Task EditorSubassetsCanShareOneSourceWithoutDuplicatingItsSize()
    {
        using var lab=new Lab();
        lab.F.Put("Assets/Test.fbx","body");
        lab.F.Put("Assets/Test.fbx.meta","guid: 12345678123456781234567812345678");
        var scanner=new Scanner(lab.Catalog,new(),new());
        await scanner.ScanAsync(lab.Project,Ct);
        var project=lab.Catalog.Get(lab.Project.Id)!;
        var source=lab.Catalog.IndexedAssets(project.Id,Ct).Single(x=>x.File.Path.EndsWith(".fbx"));
        var mesh=new ResourceSpec("resource",source.File.Path,source.Guid,"mesh1",4,source.File.ModifiedUtc,
            source.MetaModified,Mesh:new(3,3,16,[12],true),NativeBytes:7000,ImportedBytes:150);
        var api=new MemoryImporter(lab.Store);
        var inventory=await api.ImportAsync(project,lab.F.Put("Inventory.json",Json(H with
            {Schema="atlas.inventory",Origin="AssetDatabase",Synthetic=false},mesh,mesh with {ObjectId="mesh2"})),EvidenceKind.Inventory,Ct);
        var engine=new MemoryAnalysis(lab.Catalog,lab.Store,api,new(new ToolProcess()),new(lab.Home));
        var totals=(await engine.AnalyzeAsync(project,PlatformProfile.Defaults[0],Ct,inventory:inventory)).Totals;
        Assert.Equal(4,totals.Source);
        Assert.Equal(150,totals.Imported);
        Assert.Equal(84,totals.Gpu);
        Assert.Equal(84,totals.Cpu);
        Assert.Equal(1,totals.SourceCount);
    }

    [Fact]
    public void SimulationNeverMutatesOriginalOrAddsRamToGpu()
    {
        var p=PlatformProfile.Defaults[3];
        var original=new ResourceSpec("resource","Assets/W.png","","1",1000,0,0,Texture:new(4096,4096,"RGBA32",Readable:true));
        var a=MemoryEstimator.Estimate(original,p,200);
        var plan=MemoryEstimator.Simulate(a,p,new(2048,Readable:false));
        Assert.Equal(64*Units.MiB,plan.CpuSaving);
        Assert.Equal(48*Units.MiB,plan.GpuSaving);
        Assert.Equal(75,plan.GpuPercent);
        Assert.Contains("cpuAccess",plan.Risks);
        Assert.Contains("unified",plan.After.Limits);
        Assert.Null(plan.After.Packed);
        Assert.Equal(4096,original.Texture!.Width);
        Assert.True(original.Texture.Readable);
    }
}
