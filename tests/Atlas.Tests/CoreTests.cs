namespace Atlas.Tests;

public class CoreTests
{
    [Theory]
    [InlineData("")]
    [InlineData("..")]
    [InlineData("/file")]
    [InlineData("a/../../file")]
    [InlineData("a\\..\\b")]
    [InlineData("D:\\outside")]
    [InlineData("\\\\machine\\share")]
    [InlineData("dir/file:stream")]
    [InlineData("dir/CON.txt")]
    [InlineData("Lpt2 .log")]
    [InlineData("dir/a. ")]
    [InlineData("dir//a")]
    [InlineData("a\u0000b")]
    public void UnsafeKeysRejected(string key) => Assert.Throws<InvalidDataException>(() => RelativePath.Validate(key));

    [Fact]
    public void KeyUnderRoot()
    {
        var root = Path.GetFullPath("a");
        Assert.True(RelativePath.Under(RelativePath.Resolve(root, @"Assets\東京\árbol.png"), root));
        Assert.False(RelativePath.Under(root + "s", root));
        Assert.False(RelativePath.Under(root, root));
        Assert.True(RelativePath.Under(root, root, true));
    }

    [Theory]
    [InlineData("Assets/Library/x.png", AssetKind.Texture, Origin.Source)]
    [InlineData("Library/x.dll", AssetKind.Plugin, Origin.Generated)]
    [InlineData("Temp/x.wav", AssetKind.Audio, Origin.Temporary)]
    [InlineData(".git/objects/file", AssetKind.Other, Origin.VersionControl)]
    [InlineData("Assets/p.JpG.meta", AssetKind.Metadata, Origin.Source)]
    public void Categories(string path, AssetKind kind, Origin origin)
    {
        Assert.Equal(kind, AssetRules.Classify(path));
        Assert.Equal(origin, AssetRules.OriginOf(path));
    }
}
