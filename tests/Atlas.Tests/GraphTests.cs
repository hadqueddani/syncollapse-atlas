using System.Text.Json;
using Atlas.Core;
using Atlas.Infrastructure;
using Atlas.Unity;

namespace Atlas.Tests;

public sealed class GraphTests
{
    const string Id = "aaaa1111aaaa1111aaaa1111aaaa1111";
    const string Ref = "bbbb2222bbbb2222bbbb2222bbbb2222";

    static string Snapshot(Project p, string target, long? utc = null)
    {
        var header = JsonSerializer.Serialize(new {kind="header",version=1,root=p.Root,utc=utc ?? Units.Now,editor=p.Info.Version,
            pipeline="Built-in",importing=false,packages=new[]{"com.syncollapse.atlas@1.0.0"},diagnostics=Array.Empty<string>()});
        var asset = JsonSerializer.Serialize(new {kind="asset",path="Assets/Scene.unity",guid=Ref,type="SceneAsset",importer="Importer",
            detail="enabled",dependencies=new[]{target,"Packages/com.example/Shader.shader"}});
        return header + "\n" + asset + "\n" + """{"kind":"complete","count":1,"failed":0}""" + "\n";
    }

    [Fact]
    public async Task TraversesBothWaysAndPrioritizesValidEditorEvidence()
    {
        using var fx = new Fixture().Unity();
        fx.Put("Assets/Scene.unity", "%YAML 1.1\n  script: {fileID: 5, guid: " + Id + ", type: 3}\n  link: {guid: cccc3333cccc3333cccc3333cccc3333}");
        fx.Put("Assets/Scene.unity.meta","guid: "+Ref);
        var (db,p,scan) = ScanTests.Setup(fx);
        var token = TestContext.Current.CancellationToken;
        await scan.ScanAsync(p,token);
        var info = db.Graph(p.Id,"Assets/Scene.unity",token);
        Assert.Equal(2,info.TotalOut);
        Assert.Contains(info.Dependencies, edge => edge.Target == "Assets/Wave.cs" && edge.Confidence == Confidence.Inferred);
        Assert.Contains(info.Dependencies, edge => edge.Target == null && edge.Confidence == Confidence.Uncertain);
        var back = db.Graph(p.Id,"Assets/Wave.cs",token);
        Assert.Equal(info.Path,Assert.Single(back.Referencers).Path);
        var filtered = db.Graph(p.Id,info.Path,token,AssetKind.Script);
        Assert.Single(filtered.Dependencies);
        var reader = new CompanionReader();
        fx.Put(CompanionReader.Location,Snapshot(p,"Assets/Wave.cs"));
        var report = db.ImportSnapshot(p.Id,reader.Read(p,token),token);
        Assert.Equal(2,report.Edges);
        Assert.Equal(1,db.Export(p.Id)?.Assets);
        var merged = db.Graph(p.Id,info.Path,token);
        Assert.Equal(3,merged.TotalOut);
        Assert.Equal(2,merged.Dependencies.Count(d => d.Confidence == Confidence.Confirmed));
        Assert.Equal("AssetDatabase",Assert.Single(db.Graph(p.Id,"Assets/Wave.cs",token).Referencers).Source);
        Assert.Equal(2,db.Graph(p.Id,info.Path,token,useEditor:false).TotalOut);
        Assert.Equal("SceneAsset",db.EditorInfo(p.Id,info.Path)?.Type);
        fx.Put(CompanionReader.Location,Snapshot(p,"Assets/Wave.cs",DateTime.UtcNow.AddDays(-1).Ticks));
        db.ImportSnapshot(p.Id,reader.Read(p,token),token);
        Assert.Contains(db.Graph(p.Id,info.Path,token).Dependencies,x => x.Source == "stale");
    }

    [Fact]
    public void RejectsUntrustedPathsAndIncompleteExportsWithoutLosingLastImport()
    {
        using var fx = new Fixture().Unity();
        var (db,p,_) = ScanTests.Setup(fx);
        var token = TestContext.Current.CancellationToken;
        var reader = new CompanionReader();
        fx.Put(CompanionReader.Location,Snapshot(p,"Assets/Wave.cs"));
        var report = db.ImportSnapshot(p.Id,reader.Read(p,token),token);
        foreach (string wrong in new[] { Snapshot(p,"Assets/../secret"),Snapshot(p,"D:/outside"),
            Snapshot(p,"Assets/Wave.cs").Split('\n')[0],Snapshot(p,"Assets/Wave.cs")+"{}\n",
            Snapshot(p with { Info = p.Info with { Root = fx.Destination } },"Assets/Wave.cs") })
        {
            fx.Put(CompanionReader.Location,wrong);
            Assert.Throws<InvalidDataException>(() => db.ImportSnapshot(p.Id,reader.Read(p,token),token));
            Assert.Equal(report.Utc,db.Export(p.Id)!.Utc);
        }
    }

    [Fact]
    public async Task DuplicateOwnersAreAmbiguous()
    {
        using var fx = new Fixture().Unity();
        fx.Put("Assets/Other.cs","class Other {}");
        fx.Put("Assets/Other.cs.meta","guid: " + Id);
        fx.Put("Assets/a.asset","%YAML 1.1\n  a: {guid: " + Id + "}");
        var (db,p,scanner) = ScanTests.Setup(fx);
        var ct = TestContext.Current.CancellationToken;
        await scanner.ScanAsync(p,ct);
        var matches = db.Graph(p.Id,"Assets/a.asset",ct).Dependencies;
        Assert.Equal(2,matches.Count);
        Assert.All(matches,r => Assert.Equal("ambiguous",r.Source));
    }
}
