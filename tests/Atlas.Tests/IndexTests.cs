using Atlas.Infrastructure;
using Atlas.Storage;
using Atlas.Unity;

namespace Atlas.Tests;

public sealed class IndexTests
{
    [Fact]
    public void ReaderIsolationRollbackAndPaging()
    {
        using var fx = new Fixture().Unity();
        var db = new AtlasDatabase(new LocalState(fx.State));
        var id = db.Register(new ProjectProbe().Inspect(fx.Project)).Id;
        var ct = TestContext.Current.CancellationToken;
        var a = new IndexEntry("Assets/Ícon.png", 100, 500, AssetKind.Texture, Origin.Source);
        using (var writer = db.BeginIndex(id))
        {
            Assert.False(writer.Visit(a.Path, a.Bytes, a.ModifiedUtc));
            writer.Put(a, []);
            writer.Folder(new("Assets", 100, 1));
            Assert.Empty(db.Files(id, new(), ct).Items);
            writer.Publish(new(0, id, Units.Now, 100, 1, 0, 0, 1, 0, [], []), 500, ct);
        }
        using (var writer = db.BeginIndex(id))
        {
            Assert.True(writer.Visit(a.Path, a.Bytes, a.ModifiedUtc));
            writer.Put(a with { Bytes = 200 }, []);
            Assert.Equal(100, db.FileAt(id, a.Path)?.Bytes);
        }
        Assert.Equal(a, Assert.Single(db.Files(id, new(Folder: "Assets", Search: "íco"), ct).Items));
        Assert.Empty(db.Files(id, new(Folder: "Asset"), ct).Items);
        Assert.Single(db.Folders(id));
        Assert.Single(db.History(id));
    }
}
