using Atlas.Infrastructure;
using Atlas.Storage;

namespace Atlas.Tests;

public sealed class CatalogTests
{
    [Fact]
    public void SettingsSurviveRestartAndNormalize()
    {
        using var fx = new Fixture();
        var state = new LocalState(fx.State);
        var db = new AtlasDatabase(state);
        Assert.Equal(new Preferences(), db.Load());
        var options = new Preferences("es", true, EditorRoot: "D:\\Editor", GitLimitMiB: -3, Width: 23);
        db.Save(options);
        Assert.Equal(options with { GitLimitMiB = 1, Width = 940 }, new AtlasDatabase(state).Load());
    }

    [Fact]
    public void ProjectLifecycleAndTagSearch()
    {
        using var fx = new Fixture().Unity();
        var db = new AtlasDatabase(new LocalState(fx.State));
        var info = new ProjectInfo(fx.Project, "6000.3.8f1", "URP", true, 30, true, true, true);
        var registered = db.Register(info);
        db.Organize(registered.Id, true, " Demo, DEMO,   Perú, 游戏 ", false);
        db.RecordOpen(registered.Id, 42);
        var result = db.Register(info with { HasGit = false });
        Assert.Equal(registered.Id, result.Id);
        Assert.True(result.Favorite);
        Assert.False(result.Info.HasGit);
        Assert.Equal(42, result.LastOpenedUtc);
        Assert.Equal("Demo, Perú, 游戏", result.Tags);
        Assert.Equal(result, Assert.Single(db.Projects("PERÚ", favorites:true)));
        Assert.Equal(result, Assert.Single(db.Projects("東京")));
        Assert.Empty(db.Projects("' OR 1=1;"));
        db.Organize(registered.Id, true, result.Tags, true);
        Assert.Empty(db.Projects());
        Assert.Single(db.Projects(archived: true));
        db.Relocate(registered.Id, info with { Root = fx.Destination });
        Assert.Equal(fx.Destination, db.Get(registered.Id)?.Root);
    }
}
