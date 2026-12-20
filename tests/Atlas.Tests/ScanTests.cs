using Atlas.Analytics;
using Atlas.Infrastructure;
using Atlas.Storage;
using Atlas.Unity;

namespace Atlas.Tests;

public sealed class SyncProgress(Action<WorkProgress> callback) : IProgress<WorkProgress>
{
    public void Report(WorkProgress value) => callback(value);
}

public sealed class ScanTests
{
    internal static (AtlasDatabase Db, Project Project, Scanner Scanner) Setup(Fixture fx)
    {
        var db = new AtlasDatabase(new LocalState(fx.State));
        var probe = new ProjectProbe();
        var project = db.Register(probe.Inspect(fx.Project));
        return (db, project, new(db, new(), probe));
    }

    [Fact]
    public async Task ReconcilesQueriesHistoryChangesAndDeletion()
    {
        using var fx = new Fixture().Unity();
        var path = fx.Put("Assets/Art/Tree.PNG", new string('x', 2048));
        fx.Put("Assets/Sub/Art/leaf.png", "23");
        fx.Put("Library/BuildCache/x", "12345");
        fx.Put("Temp/build/x", "123");
        fx.Put("readme", "hello");
        var (db, project, scan) = Setup(fx);
        var ct = TestContext.Current.CancellationToken;
        var first = await scan.ScanAsync(project, ct);
        Assert.Equal(9, first.Count);
        Assert.Equal(8, first.Generated);
        Assert.Equal(Directory.GetFiles(fx.Project, "*", SearchOption.AllDirectories).Sum(p => new FileInfo(p).Length), first.Bytes);
        Assert.Equal(first.Bytes, first.Categories.Sum(x => x.Bytes));
        Assert.Equal(first.Bytes, first.Folders.Sum(x => x.Bytes));
        Assert.Equal(0, first.Reused);
        Assert.Equal(4, db.Folders(project.Id).Single(x => x.Key == "Assets").Count);
        Assert.Contains(db.Folders(project.Id, null), x => x.Key == "Assets/Sub/Art");
        var files = db.Files(project.Id, new(Scope: Scope.Assets, Kind: AssetKind.Texture, Sort: FileOrder.Size, Descending: true, Limit: 1), ct);
        Assert.Equal(2, files.Total);
        Assert.True(files.More);
        Assert.Equal("Tree.PNG", files.Items[0].Name);
        Assert.Single(db.Files(project.Id, new(Folder:"Assets", Recurse:false, HideMetadata:true), ct).Items);
        Assert.Equal(2, db.Files(project.Id, new(Scope:Scope.Generated), ct).Total);
        Assert.Equal(1, db.Files(project.Id, new(Search:"leaf."), ct).Total);
        Assert.Equal(1, db.Files(project.Id, new(Folder:"", Recurse:false), ct).Total);
        Assert.Equal("aaaa1111aaaa1111aaaa1111aaaa1111", db.FileAt(project.Id, "Assets/Wave.cs.meta")?.Guid);
        File.Delete(path);
        fx.Put("Assets/Wave.cs.meta", "fileFormatVersion: 2\nguid: 1111bbbb1111bbbb1111bbbb1111bbbb\n\n");
        var second = await scan.ScanAsync(db.Get(project.Id)!, ct);
        Assert.Equal(7, second.Reused);
        Assert.Null(db.FileAt(project.Id, "Assets/Art/Tree.PNG"));
        Assert.Equal("1111bbbb1111bbbb1111bbbb1111bbbb", db.FileAt(project.Id, "Assets/Wave.cs.meta")?.Guid);
        Assert.Equal(2, db.History(project.Id).Count);
        Assert.Equal(second.Bytes, db.Get(project.Id)?.TotalBytes);
        Assert.Equal(0, (await scan.ScanAsync(db.Get(project.Id)!, ct, rebuild:true)).Reused);
    }

    [Fact]
    public async Task CancelledWorkDoesNotPublish()
    {
        using var fx = new Fixture().Unity();
        var (db, project, scan) = Setup(fx);
        var first = await scan.ScanAsync(project, TestContext.Current.CancellationToken);
        using var source = new CancellationTokenSource();
        fx.Put("Assets/new.txt", "abc");
        var progress = new SyncProgress(_ => source.Cancel());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scan.ScanAsync(project, source.Token, progress));
        Assert.Equal(first.Id, Assert.Single(db.History(project.Id)).Id);
        Assert.Null(db.FileAt(project.Id, "Assets/new.txt"));
    }

    [Fact]
    public async Task LockedMetaRetriedWithUnchangedTimestamp()
    {
        using var fx = new Fixture().Unity();
        var (db, project, scan) = Setup(fx);
        var ct = TestContext.Current.CancellationToken;
        using (File.Open(Path.Combine(fx.Project,"Assets/Wave.cs.meta"), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Equal(1, (await scan.ScanAsync(project, ct)).Issues);
        var complete = await scan.ScanAsync(db.Get(project.Id)!, ct);
        Assert.Equal(0, complete.Issues);
        Assert.Equal(3, complete.Reused);
    }
}
