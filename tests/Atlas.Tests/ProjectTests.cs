using Atlas.Infrastructure;
using Atlas.Storage;
using Atlas.Unity;

namespace Atlas.Tests;

public sealed class ProjectTests
{
    [Fact]
    public void DiscoveryAndDetection()
    {
        using var fx = new Fixture().Unity();
        var probe = new ProjectProbe();
        var project = Assert.Single(probe.Discover(fx.Home, TestContext.Current.CancellationToken));
        Assert.Equal("6000.3.8f1", project.Version);
        Assert.True(project.Complete);
        Assert.StartsWith("URP", project.Pipeline);
        Assert.False(project.HasGit);
        Directory.CreateDirectory(Path.Combine(fx.Project, ".git"));
        fx.Put("ProjectSettings/GraphicsSettings.asset", "  m_CustomRenderPipeline: {fileID: 0}\n");
        var builtIn = probe.Inspect(fx.Project);
        Assert.Equal("Built-in (default)", builtIn.Pipeline);
        Assert.True(builtIn.HasGit);
        fx.Put("ProjectSettings/ProjectVersion.txt", "m_EditorVersion: ../../notUnity");
        Assert.False(probe.Inspect(fx.Project).Complete);
        Assert.Throws<InvalidDataException>(() => probe.Inspect(fx.Destination));
    }

    [Fact]
    public async Task DuplicateAndRenameKeepVersionAndGuid()
    {
        using var fx = new Fixture().Unity();
        var state = new LocalState(fx.State);
        var db = new AtlasDatabase(state);
        var manager = new ProjectManager(db, new(), new(), state);
        var first = manager.Register(fx.Project);
        fx.Put("Library/cache", "Generated");
        var copy = await manager.DuplicateAsync(first, fx.Destination, "Copy", TestContext.Current.CancellationToken);
        Assert.NotEqual(copy.Id, first.Id);
        Assert.False(Directory.Exists(Path.Combine(copy.Root, "Library")));
        var renamed = manager.Rename(copy, "另一个");
        Assert.False(Directory.Exists(copy.Root));
        Assert.True(Directory.Exists(fx.Project));
        Assert.Equal(first.Info.Version, renamed.Info.Version);
        Assert.Equal(copy.Id, renamed.Id);
        foreach (var key in new[] { "Assets/Wave.cs.meta", "ProjectSettings/ProjectVersion.txt" })
            Assert.Equal(File.ReadAllBytes(Path.Combine(first.Root, key)), File.ReadAllBytes(Path.Combine(renamed.Root, key)));
        Assert.Equal(0, manager.RecoverRenames());
        Assert.Throws<IOException>(() => manager.Rename(renamed, "另一个"));
        Assert.Throws<InvalidDataException>(() => manager.Rename(renamed, "../elsewhere"));
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            manager.DuplicateAsync(first, first.Root, "inside", TestContext.Current.CancellationToken));
    }

    [Fact]
    public void EditorLockAndVersionMismatchAreRespected()
    {
        using var fx = new Fixture().Unity();
        var state = new LocalState(fx.State);
        var manager = new ProjectManager(new AtlasDatabase(state), new(), new(), state);
        var project = manager.Register(fx.Project);
        using var file = File.Open(fx.Put("Temp/UnityLockfile", ""), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Throws<IOException>(() => manager.Rename(project, "renamed"));
        Assert.Null(new EditorLocator().Locate("1999.0.1x1"));
        Assert.Null(new EditorLocator().Locate("../../../"));
        var locator = new EditorLocator();
        if (locator.Locate(project.Info.Version) != null)
        {
            var launch = locator.Prepare(project.Info);
            Assert.Equal(new[] { "-projectPath", project.Root }, launch.ArgumentList);
            Assert.False(launch.UseShellExecute);
        }
    }
}
