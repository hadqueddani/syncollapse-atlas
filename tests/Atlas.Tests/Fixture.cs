using Atlas.Infrastructure;

namespace Atlas.Tests;

public sealed class Fixture : IDisposable
{
    readonly string container = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "Atlas.TestRuns"));
    public string Home { get; }
    public string Project => Path.Combine(Home, "Isla Ámbar 東京");
    public string State => Path.Combine(Home, "state");
    public string Destination => Path.Combine(Home, "output");
    public Fixture()
    {
        Home = Path.Combine(container, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Home);
        Directory.CreateDirectory(Destination);
    }

    public Fixture Unity()
    {
        Put("ProjectSettings/ProjectVersion.txt", "m_EditorVersion: 6000.3.8f1\nm_EditorVersionWithRevision: 6000.3.8f1 (d00d)\n");
        Put("Packages/manifest.json", """{"dependencies":{"com.unity.render-pipelines.universal":"17.0.0"}}""");
        Put("Assets/Wave.cs", "class Wave {}");
        Put("Assets/Wave.cs.meta", "fileFormatVersion: 2\nguid: aaaa1111aaaa1111aaaa1111aaaa1111\n");
        return this;
    }

    public string Put(string path, string contents)
    {
        var absolute = RelativePath.Resolve(Project, path);
        Directory.CreateDirectory(Path.GetDirectoryName(absolute)!);
        File.WriteAllText(absolute, contents);
        return absolute;
    }

    public void Dispose()
    {
        if (!RelativePath.Under(Home, container) || !Guid.TryParseExact(Path.GetFileName(Home), "N", out _))
            throw new InvalidOperationException();
        for (var attempt = 0; Directory.Exists(Home); attempt++)
        {
            try { Directory.Delete(Home, true); break; }
            catch (IOException ex) when (OperatingSystem.IsWindows() && (ex.HResult & 0xffff) is 32 or 33 && attempt < 6)
            {
                // Windows virus scanning and final handle closure can outlive a just-disposed SQLite connection.
                Thread.Sleep(25 << attempt);
            }
        }
    }
}

public sealed class InfrastructureTests
{
    [Fact]
    public void WalkIncludesUnicodeAndCancellation()
    {
        using var fx = new Fixture().Unity();
        fx.Put("Assets/妙/ó.txt", "abcdef");
        var rows = SafeFileSystem.Walk(fx.Project, TestContext.Current.CancellationToken).ToList();
        Assert.Equal(5, rows.Count);
        Assert.Contains(rows, item => item.Relative == "Assets/妙/ó.txt" && item.Bytes == 6);
        using var source = new CancellationTokenSource();
        source.Cancel();
        Assert.Throws<OperationCanceledException>(() => SafeFileSystem.Walk(fx.Project, source.Token).ToList());
    }

    [Fact]
    public async Task LockedFilesAndNoOverwrite()
    {
        using var fx = new Fixture().Unity();
        var path = fx.Put("Assets/test.txt", "12345");
        var target = Path.Combine(fx.Destination, "copy.txt");
        var token = TestContext.Current.CancellationToken;
        var result = await Streams.CopyNewAsync(path, target, token);
        Assert.Equal(await Streams.HashAsync(target, token), result.Hash);
        await Assert.ThrowsAsync<IOException>(() => Streams.CopyNewAsync(path, target, token));
        using var file = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        await Assert.ThrowsAsync<IOException>(() => Streams.HashAsync(path, token));
        Assert.Equal(5, SafeFileSystem.Stat(fx.Project, "Assets/test.txt").Bytes);
    }

    [Fact]
    public async Task JunctionsAreNeitherTraversedNorFollowed()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var fx = new Fixture().Unity();
        var token = TestContext.Current.CancellationToken;
        var start = new System.Diagnostics.ProcessStartInfo(
            Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"))
        { UseShellExecute = false, CreateNoWindow = true };
        start.ArgumentList.Add("-NoProfile");
        start.ArgumentList.Add("-Command");
        start.ArgumentList.Add("New-Item -ItemType Junction -Path $env:TEST_LINK -Target $env:TEST_TARGET | Out-Null");
        var path = Path.Combine(fx.Project, "Assets", "loop");
        start.Environment["TEST_LINK"] = path;
        start.Environment["TEST_TARGET"] = fx.Project;
        using var process = System.Diagnostics.Process.Start(start)!;
        await process.WaitForExitAsync(token);
        Assert.Equal(0, process.ExitCode);
        try
        {
            var errors = new List<ScanIssue>();
            Assert.Equal(4, SafeFileSystem.Walk(fx.Project, token, errors.Add).Count());
            Assert.Equal("link", Assert.Single(errors).Code);
            Assert.Throws<InvalidDataException>(() => SafeFileSystem.Child(fx.Project, "Assets/loop/Assets/Wave.cs"));
            Assert.Throws<InvalidDataException>(() => SafeFileSystem.Root(path));
            Assert.Throws<IOException>(() => SafeFileSystem.Walk(fx.Project, token).ToList());
        }
        finally { Directory.Delete(path); }
    }

    [Fact]
    public void StateLogsNoSecrets()
    {
        using var fx = new Fixture();
        var state = new LocalState(fx.State);
        state.Log("test", new IOException("secret content"));
        Assert.DoesNotContain("secret", File.ReadAllText(Path.Combine(fx.State, "operations.log")));
    }

    [Fact]
    public void RejectsOverlappingTreesAndSnapshots()
    {
        using var fx = new Fixture().Unity();
        Assert.Throws<InvalidDataException>(() => SafeFileSystem.Separate(fx.Home, fx.Project));
        var entry = SafeFileSystem.Stat(fx.Project, "Assets/Wave.cs");
        fx.Put("Assets/Wave.cs", "other");
        Assert.Throws<IOException>(() => SafeFileSystem.RequireUnchanged(fx.Project, entry));
        Assert.Throws<InvalidDataException>(() => SafeFileSystem.Child(fx.Project, "../external"));
    }
}
