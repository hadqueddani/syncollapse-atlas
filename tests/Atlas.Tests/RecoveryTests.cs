using Atlas.Analytics;
using Atlas.Infrastructure;

namespace Atlas.Tests;

public sealed class RecoveryTests
{
    [Fact]
    public async Task CleanupIsExplicitExactRecoverableAndNeverDeletesFolders()
    {
        using var fx = new Fixture().Unity();
        var temp = fx.Put("Temp/work/scene.tmp", "generated");
        var meta = fx.Put("Temp/work/scene.tmp.meta", "protected");
        var source = fx.Put("Assets/Temp/work/scene.tmp", "source");
        var (db,p,scanner) = ScanTests.Setup(fx);
        var ct = TestContext.Current.CancellationToken;
        await scanner.ScanAsync(p, ct);
        var recovery = new RecoveryService(db,new LocalState(fx.State));
        p = db.Get(p.Id)!;
        await Assert.ThrowsAsync<InvalidDataException>(() => recovery.PrepareAsync(p,"Assets",ct));
        var plan = await recovery.PrepareAsync(p,"Temp",ct);
        Assert.Equal(9,plan.Bytes);
        Assert.Single(plan.Files);
        await Assert.ThrowsAsync<InvalidOperationException>(() => recovery.QuarantineAsync(p,plan,false,ct));
        Assert.True(File.Exists(temp));
        var log = await recovery.QuarantineAsync(p,plan,true,ct);
        Assert.True(Directory.Exists(Path.GetDirectoryName(temp)));
        Assert.False(File.Exists(temp));
        Assert.True(File.Exists(meta));
        Assert.True(File.Exists(source));
        var review = recovery.Review(p.Id,log.Key);
        File.WriteAllText(temp,"newer");
        await Assert.ThrowsAsync<IOException>(() => recovery.ApplyAsync(p,review,false,true,ct));
        Assert.Equal("newer",File.ReadAllText(temp));
        File.Delete(temp);
        await recovery.ApplyAsync(p,review,false,true,ct);
        Assert.Equal("generated",File.ReadAllText(temp));
        await Assert.ThrowsAsync<InvalidOperationException>(() => recovery.ApplyAsync(p,review,true,false,ct));
        await recovery.ApplyAsync(p,review,true,true,ct);
        Assert.Empty(recovery.Review(p.Id,log.Key).Payloads);
        Assert.Equal("generated",File.ReadAllText(temp));
        Assert.Equal("purged",db.Operation(plan.Key)?.Status);
    }

    [Fact]
    public async Task ChangesAfterReviewAndTamperedPathsCannotBeRemoved()
    {
        using var fx = new Fixture().Unity();
        var log = fx.Put("Logs/test.log","text");
        var (db,p,scan) = ScanTests.Setup(fx);
        var ct = TestContext.Current.CancellationToken;
        await scan.ScanAsync(p,ct);
        p = db.Get(p.Id)!;
        var recovery = new RecoveryService(db,new LocalState(fx.State));
        var plan = await recovery.PrepareAsync(p, "Logs",ct);
        var evil = plan with {Files = [plan.Files[0] with { Path = "Logs/../Assets/Wave.cs" }]};
        await Assert.ThrowsAsync<InvalidDataException>(() => recovery.QuarantineAsync(p,evil,true,ct));
        var modified = File.GetLastWriteTimeUtc(log);
        File.WriteAllText(log,"diff");
        File.SetLastWriteTimeUtc(log,modified);
        await Assert.ThrowsAsync<IOException>(() => recovery.QuarantineAsync(p,plan,true,ct));
        Assert.Equal("diff",File.ReadAllText(log));
        Assert.Equal("failed",db.Operation(plan.Key)?.Status);
    }
}
