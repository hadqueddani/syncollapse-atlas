using Atlas.Analytics;
using Atlas.Infrastructure;
using Atlas.Unity;

namespace Atlas.Tests;

public sealed class DiagnosticTests
{
    [Fact]
    public async Task CheckEvidenceAndCacheInvalidation()
    {
        using var fx = new Fixture().Unity();
        fx.Put("Assets/Thing.cs.meta","guid: aaaa1111aaaa1111aaaa1111aaaa1111\n");
        fx.Put("Assets/Thing.cs", "class Thing {}");
        fx.Put("Assets/Scene.unity", "%YAML 1.1\n  m_Texture: {fileID: 1, guid: ffffffffaaaaffffaaaaffffaaaaffff, type: 3}\n");
        fx.Put("Assets/.hidden.cs", "ignored");
        fx.Put("Packages/packages-lock.json", """{"dependencies":{"com.unity.render-pipelines.universal":{"version":"18.0.0"}}}""");
        fx.Put("Temp/x.tmp","temp");
        fx.Put(".git/config","");
        var huge = fx.Put("Assets/video.mp4","");
        using (var file = File.OpenWrite(huge)) file.SetLength(Units.MiB + 2);
        var (db,p,scanner) = ScanTests.Setup(fx);
        var ct = TestContext.Current.CancellationToken;
        await scanner.ScanAsync(p, ct);
        var service = new DiagnosticService(db,new());
        await service.CheckAsync(p, new(LargeFileMiB:1,GitLimitMiB:1), DiagnosticService.Problems, ct);
        var results = db.Findings(p.Id, DiagnosticService.Problems);
        Assert.Equal(2, results.Items.Count(x => x.Code == "duplicateGuid"));
        Assert.Contains(results.Items, x => x.Code == "missingMeta" && x.Path == "Assets/Scene.unity");
        Assert.DoesNotContain(results.Items, x => x.Path == "Assets/.hidden.cs");
        Assert.Contains(results.Items, x => x.Code == "packageMismatch");
        Assert.Contains(results.Items, x => x.Code == "gitIgnore");
        Assert.Contains(results.Items, x => x.Code == "gitLimit");
        Assert.Contains(results.Items, x => x.Code == "unresolved" && x.Confidence == Confidence.Uncertain);
        Assert.DoesNotContain(results.Items, x => x.Code == "unused");
        await service.CheckAsync(p,new(), DiagnosticService.Opportunities, ct);
        Assert.Contains(db.Findings(p.Id, DiagnosticService.Opportunities).Items, x => x.Code == "cache" && x.Recoverable == 4);
        await scanner.ScanAsync(p,ct);
        Assert.Equal(0, db.LastCheck(p.Id, DiagnosticService.Problems));
        Assert.Empty(db.Findings(p.Id,DiagnosticService.Problems).Items);
    }

    [Fact]
    public async Task DuplicatesRequireEqualContentAndDoNotIncludeCaches()
    {
        using var fx = new Fixture().Unity();
        fx.Put("Assets/a.txt","1234");
        fx.Put("Assets/b.txt","1234");
        fx.Put("Assets/c.txt","4321");
        fx.Put("Library/copy.txt","1234");
        fx.Put("Assets/another.meta","1234");
        var (db,p,scanner) = ScanTests.Setup(fx);
        var ct = TestContext.Current.CancellationToken;
        await scanner.ScanAsync(p,ct);
        var service = new DiagnosticService(db,new());
        Assert.Equal(1,await service.CheckAsync(p,new(), DiagnosticService.Duplicates,ct));
        var duplicate = Assert.Single(db.Findings(p.Id,DiagnosticService.Duplicates).Items);
        Assert.Equal(4, duplicate.Recoverable);
        Assert.Equal(64,duplicate.Detail.Length);
        var matches = db.Files(p.Id, new(Hash: duplicate.Detail),ct);
        Assert.Equal(2,matches.Total);
        Assert.Equal("Assets/a.txt", matches.Items[0].Path);
        using var file = File.Open(Path.Combine(fx.Project,"Assets/b.txt"),FileMode.Open,FileAccess.ReadWrite,FileShare.None);
        await service.CheckAsync(p,new(),DiagnosticService.Duplicates,ct);
        Assert.Equal("unreadable",Assert.Single(db.Findings(p.Id,DiagnosticService.Duplicates).Items).Code);
    }

    [Fact]
    public void UnexpectedPackageDataIsReportedAndNotFollowed()
    {
        using var fx = new Fixture().Unity();
        fx.Put("Packages/manifest.json","{");
        Assert.Equal("packageJson",Assert.Single(PackageInspection.Check(fx.Project)).Code);
        fx.Put("Packages/manifest.json","""{"dependencies":{"a":"file:../../../private","b":"file:missing"}}""");
        var findings = PackageInspection.Check(fx.Project);
        Assert.Contains(findings, x => x.Code == "externalPackage");
        Assert.Contains(findings, x => x.Code == "localPackage");
    }
}
