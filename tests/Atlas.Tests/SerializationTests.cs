using Atlas.Infrastructure;
using Atlas.Unity;

namespace Atlas.Tests;

public sealed class SerializationTests
{
    [Fact]
    public void ReadsOnlyUnitySerializationAndSkipsBuiltIns()
    {
        using var fx = new Fixture().Unity();
        var reader = new SerializationReader();
        const string guid = "aaaa1111aaaa1111aaaa1111aaaa1111";
        var token = TestContext.Current.CancellationToken;
        var id = reader.Read(fx.Project, SafeFileSystem.Stat(fx.Project, "Assets/Wave.cs.meta"), token);
        Assert.Equal(guid, id.Guid);
        fx.Put("Assets/scene.unity", "%YAML 1.1\n" + new string(' ', 32730)
            + "  m_Script: {fileID: 11500000, guid: " + guid + ", type: 3}\n  m_Other: {guid: " + guid.ToUpperInvariant()
            + "}\n  m_Builtin: {guid: 0000000000000000f000000000000000}\n");
        var read = reader.Read(fx.Project, SafeFileSystem.Stat(fx.Project, "Assets/scene.unity"), token);
        Assert.Equal(guid, Assert.Single(read.References));
        fx.Put("Assets/scene.unity", "\0binary guid: " + guid);
        var binary = reader.Read(fx.Project, SafeFileSystem.Stat(fx.Project, "Assets/scene.unity"), token);
        Assert.Empty(binary.References);
        Assert.Equal("binary", binary.Issue);
        fx.Put("Assets/abc.cs", "// guid: " + guid);
        Assert.Empty(reader.Read(fx.Project, SafeFileSystem.Stat(fx.Project, "Assets/abc.cs"), token).References);
    }

    [Fact]
    public void LockedSidecarIsRetryable()
    {
        using var fx = new Fixture().Unity();
        var path = SafeFileSystem.Child(fx.Project, "Assets/Wave.cs.meta");
        using var file = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var reader = new SerializationReader();
        var result = reader.Read(fx.Project, SafeFileSystem.Stat(fx.Project, "Assets/Wave.cs.meta"), TestContext.Current.CancellationToken);
        Assert.Equal("unreadable", result.Issue);
        Assert.Null(result.Guid);
    }
}
