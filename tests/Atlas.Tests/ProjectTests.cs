using Atlas.Infrastructure;
using Atlas.Storage;
using Atlas.Unity;

namespace Atlas.Tests;

public sealed class ProjectTests
{
    [Fact]
    public void RenamingNeitherMovesNorOverlapsOtherRegisteredProjects()
    {
        using var f = new Fixture().Unity();
        var state = new LocalState(f.State);
        var db = new AtlasDatabase(state);
        var manager = new ProjectManager(db, new(), new(), state);
        var root = manager.Register(f.Project);
        f.Put("Nested/ProjectSettings/ProjectVersion.txt", "m_EditorVersion: 6000.3.8f1");
        f.Put("Nested/Assets/Scene.unity", "%YAML 1.1");
        f.Put("Nested/Packages/manifest.json", "{}");
        var nested = manager.Register(Path.Combine(f.Project,"Nested"));
        db.Organize(nested.Id, false, "", true);
        Assert.Throws<InvalidDataException>(()=>manager.Rename(root, "another"));
        Assert.Throws<InvalidDataException>(()=>manager.Rename(nested, "inside"));
        Assert.True(Directory.Exists(nested.Root));
        Assert.Throws<InvalidDataException>(()=>manager.Register(Path.Combine(AppContext.BaseDirectory,"Extras","Signal Harbor")));
    }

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
    public void DiscoverySkipsOptedOutTreesAndAtlasPartialsButPreservesOrdinaryProjectNames()
    {
        using var fx = new Fixture().Unity();
        var probe = new ProjectProbe();
        var manager = new ProjectManager(new AtlasDatabase(new LocalState(fx.State)), probe, new(), new(fx.State));
        string Demo(string name)
        {
            var root = Path.Combine(fx.Destination,name);
            Directory.CreateDirectory(Path.Combine(root,"Assets"));
            Directory.CreateDirectory(Path.Combine(root,"ProjectSettings"));
            File.WriteAllText(Path.Combine(root,"ProjectSettings","ProjectVersion.txt"),"m_EditorVersion: 6000.3.8f1");
            return root;
        }
        Demo($".atlas-copy-{Guid.NewGuid():N}.partial");
        Demo($"Atlas-Restore-{Guid.NewGuid():N}.partial");
        var ignored = Demo(Path.Combine("Workbench","Project"));
        File.WriteAllText(Path.Combine(fx.Destination,"Workbench",".atlasignore"),"");
        var ordinary = Demo("Atlas-Restore-Prototype.partial");
        var ct = TestContext.Current.CancellationToken;
        var candidates = probe.Discover(fx.Home,ct);
        Assert.Equal(2,candidates.Count);
        Assert.Contains(candidates,c=>c.Root==ordinary);
        Assert.Contains(candidates,c=>c.Root==fx.Project);
        Assert.Equal(ignored,manager.Register(ignored).Root);
        Assert.True(File.Exists(Path.Combine(AppContext.BaseDirectory,".atlasignore")));
        Assert.Empty(probe.Discover(AppContext.BaseDirectory,ct));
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
        fx.Put("obj", "regular root file");
        var copy = await manager.DuplicateAsync(first, fx.Destination, "Copy", TestContext.Current.CancellationToken);
        Assert.NotEqual(copy.Id, first.Id);
        Assert.Equal("regular root file", File.ReadAllText(Path.Combine(copy.Root,"obj")));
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

    [Theory]
    [InlineData("edit")]
    [InlineData("add")]
    [InlineData("remove")]
    [InlineData("editor")]
    [InlineData("cancel")]
    public async Task DuplicateDoesNotPublishIfSourceChangesOrOperationIsCancelled(string eventName)
    {
        using var fx = new Fixture().Unity();
        var state = new LocalState(fx.State);
        var db = new AtlasDatabase(state);
        var manager = new ProjectManager(db, new(), new(), state);
        var source = manager.Register(fx.Project);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        FileStream? editor = null;
        var progress = new SyncProgress(p =>
        {
            if (p.Stage != "source" || p.Done != 0) return;
            switch (eventName)
            {
                case "edit": fx.Put("Assets/Wave.cs", "class Wave { int staged; }"); break;
                case "add": fx.Put("Assets/new material.mat", "new"); break;
                case "remove": File.Move(Path.Combine(fx.Project, "Assets/Wave.cs.meta"), Path.Combine(fx.Home, "saved.meta")); break;
                case "editor": editor = File.Open(fx.Put("Temp/UnityLockfile", ""), FileMode.Open, FileAccess.ReadWrite, FileShare.None); break;
                case "cancel": cancellation.Cancel(); break;
            }
        });
        try
        {
            Task Attempt() => manager.DuplicateAsync(source, fx.Destination, "Attempt", cancellation.Token, progress);
            if (eventName == "cancel") await Assert.ThrowsAnyAsync<OperationCanceledException>(Attempt);
            else await Assert.ThrowsAsync<IOException>(Attempt);
            Assert.False(Directory.Exists(Path.Combine(fx.Destination, "Attempt")));
            Assert.Single(Directory.GetDirectories(fx.Destination, ".atlas-copy-*.partial"));
            Assert.Equal(source.Root, Assert.Single(db.Projects()).Root);
        }
        finally { editor?.Dispose(); }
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
