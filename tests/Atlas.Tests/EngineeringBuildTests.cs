using Atlas.Core;
using Atlas.Engineering;
using Atlas.Infrastructure;
using Atlas.Storage;
using Atlas.Unity;
using Microsoft.Data.Sqlite;

namespace Atlas.Tests;

public class EngineeringBuildTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;
    internal static string Json(CaptureHeader header, params object[] entries) =>
        "["+Exchange.Pack(header)+",\n"+string.Join(",\n", entries.Select(x=>Exchange.Pack(x)))+
        ",\n"+Exchange.Pack(new EndRecord("complete",entries.Length))+"]";

    static CaptureHeader Build => new("atlas.build",1,"header",Units.Now,"Windows","Unity","6000.3.8f1","Sample","Development",
        "DetailedBuildReport",1000,null,null,2430,true,"Succeeded",true);
    static readonly BuildPart[] Records = [
        new("file","Demo_Data/level0",800), new("file","UnityPlayer.dll",200),
        new("scene","Assets/Harbor.unity"), new("scene","Assets/Storm.unity"),
        new("asset","Assets/Bay.png",200,"12345678123456781234567812345678","1","shared.assets",SourceBytes:120,RawBytes:450),
        new("asset","Assets/Bay.png",25,"12345678123456781234567812345678","2","shared.assets",SourceBytes:120,RawBytes:50),
        new("asset","Assets/Lamp.prefab",50), new("asset","Assets/Harbor.unity",12),
        new("edge","Assets/Harbor.unity",Target:"Assets/Lamp.prefab"),
        new("edge","Assets/Harbor.unity",Target:"Assets/A.mat"), new("edge","Assets/A.mat",Target:"Assets/Bay.png"),
        new("edge","Assets/Lamp.prefab",Target:"Assets/Bay.png"), new("edge","Assets/Lamp.prefab",Target:"Assets/Harbor.unity"),
        new("edge","Assets/Storm.unity",Target:"Assets/Bay.png"), new("step","Serialize",DurationMs:128)
    ];

    internal sealed class Lab : IDisposable
    {
        public readonly Fixture F = new Fixture().Unity();
        public readonly Project Project;
        public readonly AtlasDatabase Catalog;
        public readonly EngineeringStore Store;
        public readonly BuildImporter Import;
        public readonly LocalState Home;
        public Lab()
        {
            Home=new(F.State);
            Catalog=new(Home);
            Project=Catalog.Register(new ProjectProbe().Inspect(F.Project));
            Store=new(Home);
            Import=new(Store);
        }
        public Task<Capture> Load(string json) =>
            Import.ImportAsync(Project,F.Put("Report.json",json),Ct);
        public void Dispose() => F.Dispose();
    }

    [Fact]
    public async Task OneAtomicHistoryAndNoDoubleCountThroughDiamondOrCycle()
    {
        using var lab = new Lab();
        string report=Json(Build,Records);
        var saved=await lab.Load(report);
        Assert.Equal(saved.Id,(await lab.Load(report)).Id);
        Assert.Single(lab.Store.History(lab.Project.Id,EvidenceKind.Build));
        var view=await new BuildAnalysis(lab.Store).LoadAsync(saved,Ct);
        Assert.Equal(BuildScope.Detailed,view.Scope);
        Assert.Equal(1000,view.Files.Sum(x=>x.Bytes));
        Assert.Equal(287,view.Packed.Sum(x=>x.Bytes));
        Assert.Null(view.Header.InstalledBytes);
        Assert.Null(view.Header.DownloadBytes);
        var texture=Assert.Single(view.Packed,x=>x.Category==BuildCategory.Texture);
        Assert.Equal(120,texture.SourceBytes);
        Assert.Equal(500/225d,texture.Compression);
        var scene=view.Scenes.Single(x=>x.Scene.EndsWith("Harbor.unity"));
        Assert.Equal(2,scene.Direct);
        Assert.Equal(1,scene.Indirect);
        Assert.Equal(1,scene.Shared);
        Assert.Equal(62,scene.ExclusiveBytes);
        Assert.Equal(287,scene.InclusiveBytes);
        Assert.Equal(1,scene.Unattributed);
        Assert.Equal(3,scene.Chain(texture.Path).Length);
        Assert.Equal(100d,view.Distribution(BuildMetric.Packed).Sum(x=>x.Share),6);
        Assert.Empty(view.Overruns(new()));
        Assert.Equal(3,view.Overruns(new(999,700,Categories:new(){{BuildCategory.Texture,210}})).Count());
        Assert.Equal(128,Assert.Single(view.Steps).DurationMs);
        using var missing = new CancellationTokenSource();
        missing.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>new BuildAnalysis(lab.Store).LoadAsync(saved,missing.Token));
    }

    [Fact]
    public async Task EngineTypeTotalsDoNotInventAssetChurnWhenUnityRenumbersContainers()
    {
        using var lab=new Lab();
        var a=new BuildPart("asset","__Engine/Texture2D/2-0-0",800,Role:"Texture2D");
        var b=a with {Path="__Engine/Texture2D/3-0-0",Bytes=600};
        var c=b with {Path="__Engine/Texture2D/4-0-0",Bytes=200};
        var service=new BuildAnalysis(lab.Store);
        var before=await service.LoadAsync(await lab.Load(Json(Build,a)),Ct);
        var after=await service.LoadAsync(await lab.Load(Json(Build,b,c)),Ct);
        Assert.Equal("__Engine/Texture2D",Assert.Single(after.Packed).Path);
        Assert.Equal(800,Assert.Single(after.Packed).Bytes);
        Assert.Empty(BuildComparison.Compare(before,after,BuildMetric.Packed,Ct).Changes);
        var changed=await service.LoadAsync(await lab.Load(Json(Build,b)),Ct);
        var item=Assert.Single(BuildComparison.Compare(before,changed,BuildMetric.Packed,Ct).Changes);
        Assert.Equal(ChangeKind.Modified,item.Kind);
        Assert.Equal(-200,item.Delta);
    }

    [Fact]
    public async Task InvalidReportsNeverReplaceGoodHistory()
    {
        using var lab=new Lab();
        var header=Build;
        var ok=await lab.Load(Json(header,Records));
        var file=new BuildPart("file","_Data/first",115);
        foreach (var raw in new[]
        {
            "", "{}", "[]", "[null]", Json(header,file)[..^1], Json(header,file).Replace("\"count\":1","\"count\":0"),
            Json(header,file,file), Json(header,file with { Path="../Data" }), Json(header,file with { Bytes=-4 }),
            Json(header with { Version=32 },file), Json(header with { Schema="atlas.session" },file),
            Json(header,file).Replace("\"path\":","\"path\":\"p\",\"path\":"),
            Json(header,new BuildPart("member","Assets/N.png",Container:"absent")),
            Json(header,new BuildPart("asset","Assets/X.png",4,"abc")), Json(header,new {kind="bad"}),
            Json(header,file).Replace("\"role\":\"\"","\"role\":null"),Json(header,file with {Path="C:/bad"}),
            Json(header,file with {Path=new string('a',2_100_000)})
        })
            await Assert.ThrowsAsync<EngineeringException>(()=>lab.Load(raw));
        Assert.Equal(ok,Assert.Single(lab.Store.History(lab.Project.Id,EvidenceKind.Build)));
        using var stop=new CancellationTokenSource();
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>lab.Import.ImportAsync(lab.Project,"",stop.Token));
    }

    [Fact]
    public async Task OutputFolderHasNoMadeUpAssetOrBuildInfo()
    {
        using var lab=new Lab();
        File.WriteAllBytes(Path.Combine(lab.F.Destination,"UnityPlayer.dll"),[1,2]);
        Directory.CreateDirectory(Path.Combine(lab.F.Destination,"Demo_Data","StreamingAssets","aa"));
        File.WriteAllBytes(Path.Combine(lab.F.Destination,"Demo_Data","StreamingAssets","aa","Árbol.bundle"),[1,3,5]);
        var snapshot=await lab.Import.RegisterFolderAsync(lab.Project,lab.F.Destination,Ct,hashFiles:true);
        var view=await new BuildAnalysis(lab.Store).LoadAsync(snapshot,Ct);
        Assert.Equal(BuildScope.FolderOnly,view.Scope);
        Assert.Equal(5,view.Header.OutputBytes);
        Assert.Null(view.Header.DurationMs);
        Assert.Empty(view.Packed);
        Assert.Equal("Windows",snapshot.Header.Platform);
        Assert.Contains(view.Files,f=>f.Category==BuildCategory.Addressables);
        Assert.All(view.Files,f=>Assert.Equal(64,f.Fingerprint.Length));
    }

    [Fact]
    public async Task MovingAResourceAndReusingItsOldNameCannotStealItsIdentityOrInventLinkChurn()
    {
        using var lab=new Lab();
        var chart=new BuildPart("asset","Assets/Chart.png",120,"11111111111111111111111111111111");
        var matte=new BuildPart("asset","Assets/Water.mat",20,"22222222222222222222222222222222");
        var link=new BuildPart("edge",matte.Path,Target:chart.Path);
        var renamed=chart with {Path="Assets/Charts/Chart.png"};
        var reuse=chart with {Guid="",Bytes=30};
        var owner=matte with {Path="Assets/Water2.mat"};
        var moved=link with {Path=owner.Path,Target=renamed.Path};
        var analysis=new BuildAnalysis(lab.Store);
        async Task<BuildView> View(params BuildPart[] items)=>await analysis.LoadAsync(await lab.Load(Json(Build,items)),Ct);
        var a=await View(chart,matte,link);
        foreach(var b in new[]{await View(reuse,renamed,owner,moved),await View(renamed,owner,moved,reuse)})
        {
            var result=BuildComparison.Compare(a,b,BuildMetric.Packed,Ct);
            Assert.Equal(3,result.Changes.Length);
            Assert.Equal(30,Assert.Single(result.Changes,x=>x.Kind==ChangeKind.Added).Delta);
            Assert.Equal(2,result.Changes.Count(x=>x.Kind==ChangeKind.Moved));
            Assert.Empty(result.Links);
        }
        var replacement=await View(chart with {Guid="33333333333333333333333333333333"},matte,link);
        var changes=BuildComparison.Compare(a,replacement,BuildMetric.Packed,Ct).Changes;
        Assert.Single(changes,x=>x.Kind==ChangeKind.Added);
        Assert.Single(changes,x=>x.Kind==ChangeKind.Removed);
        var anonymous=await View(reuse,matte,link);
        Assert.Equal(ChangeKind.Modified,Assert.Single(BuildComparison.Compare(a,anonymous,BuildMetric.Packed,Ct).Changes).Kind);
        var changed=await View(renamed,owner,moved with {Target="Assets/Blue.png"});
        Assert.Equal(2,BuildComparison.Compare(a,changed,BuildMetric.Packed,Ct).Links.Length);
    }

    [Fact]
    public async Task MultiComparisonTracksMovesChangesRegressionAndCoverage()
    {
        using var lab=new Lab();
        var h=Build;
        var first=await lab.Load(Json(h,Records));
        var parts=Records.Where(x=>x.Path!="Assets/Lamp.prefab" || x.Kind!="asset")
            .Select(x=>x.Path=="Assets/Bay.png" ? x with {Path="Assets/Bay2.png",Bytes=x.Bytes+40}:x).ToList();
        parts.Add(new("asset","Assets/Tide.wav",67));
        parts.Add(new("edge","Assets/A.mat",Target:"Assets/Tide.wav"));
        var second=await lab.Load(Json(h with {OutputBytes=1200,Platform="Android",Configuration="Release",DurationMs=2610},parts.ToArray()));
        var engine=new BuildAnalysis(lab.Store);
        var a=await engine.LoadAsync(first,Ct);
        var b=await engine.LoadAsync(second,Ct);
        var deltas=BuildComparison.Compare(a,[a,b],BuildMetric.Packed,Ct).ToArray();
        Assert.Empty(deltas[0].Changes);
        var d=deltas[1];
        Assert.Equal(200,d.OutputDelta);
        Assert.Equal(20d,d.Percent);
        Assert.Equal(180,d.DurationDelta);
        Assert.Equal(3,d.Changes.Length);
        Assert.Equal(80,d.Categories[BuildCategory.Texture]);
        Assert.Single(d.Links);
        Assert.Contains("platformMismatch",d.Warnings);
        Assert.Contains("configurationMismatch",d.Warnings);
        Assert.Equal("Assets/Bay2.png",Assert.Single(d.Changes,x=>x.Kind==ChangeKind.Modified).Path);
        Assert.Single(b.Overruns(new(GrowthPercent:15),a));
    }

    [Fact]
    public async Task BundleGroupsCannotInflateInstalledBytes()
    {
        using var lab=new Lab();
        var capture=await lab.Load(Json(Build with {Origin="Addressables",OutputBytes=null},
            new BuildPart("bundle","local.bundle",200,Role:"Addressables",Group:"Local",Location:Placement.Local,Fingerprint:"hash"),
            new BuildPart("bundle","sea.bundle",200,Role:"Addressables",Group:"Ocean",Location:Placement.Remote,Fingerprint:"hash"),
            new BuildPart("member","Assets/A.mat",Container:"sea.bundle"),
            new BuildPart("member","Assets/A.mat",Container:"local.bundle"),
            new BuildPart("requires","local.bundle",Target:"shared.bundle")));
        var view=await new BuildAnalysis(lab.Store).LoadAsync(capture,Ct);
        Assert.Null(view.Header.InstalledBytes);
        Assert.Equal(200,view.Layout.KnownRemoteBytes);
        Assert.Equal(2,view.Layout.Groups.Length);
        Assert.All(view.Layout.Groups,g=>Assert.Equal(50,g.Share));
        Assert.Equal(200,view.Layout.KnownLocalBytes);
        Assert.Single(view.Layout.Redundant);
        Assert.Single(view.Layout.SameContents);
        Assert.Equal(2,view.Layout.SharedMembers["Assets/A.mat"].Length);
        Assert.Equal("shared.bundle",Assert.Single(view.Layout.External));
        Assert.Equal(2,view.Overruns(new(Bundle:190)).Count());
    }

    [Fact]
    public async Task EngineeringMigrationRetainsCatalogAndEvidenceAndRejectsFutureSchema()
    {
        using var lab=new Lab();
        lab.Catalog.Save(new(Language:"es"));
        var saved=await lab.Load(Json(Build,Records));
        lab.Store.SavePreference(lab.Project.Id,"budgets",new BuildBudget(66));
        void SetVersion(int version)
        {
            using var db=new SqliteConnection($"Data Source={lab.Store.Database};Pooling=false");
            db.Open();
            using var sql=db.CreateCommand();
            sql.CommandText=version==1 ? "DROP TABLE actions; DROP TABLE metadata; DROP INDEX row_types; PRAGMA user_version=1" : "PRAGMA user_version=999";
            sql.ExecuteNonQuery();
        }
        SetVersion(1);
        var updated=new EngineeringStore(lab.Home);
        Assert.Equal(saved,Assert.Single(updated.History(lab.Project.Id,EvidenceKind.Build)));
        Assert.Equal(66,updated.Preference(lab.Project.Id,"budgets",new BuildBudget()).Output);
        Assert.Equal("es",new AtlasDatabase(lab.Home).Load().Language);
        SetVersion(999);
        Assert.Throws<EngineeringException>(()=>new EngineeringStore(lab.Home));
    }
}
