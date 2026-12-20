using Atlas.Infrastructure;
using NAudio.Wave;
using SkiaSharp;

namespace Atlas.Tests;

public class PreviewTests
{
    [Fact]
    public void ExternalOpenerRefusesProgramsInstallersShortcutsAndScriptAssociations()
    {
        using var fx = new Fixture().Unity();
        var native = new NativeShell();
        foreach (var suffix in new[] { "EXE", "Ps1", "py", "pyw", "js", "bat", "dll", "lnk", "url", "msix", "appinstaller", "scf" })
        {
            string key = "Assets/Test.png." + suffix;
            fx.Put(key, "");
            Assert.Throws<InvalidOperationException>(() => native.OpenDocument(fx.Project, key));
        }
    }

    [Fact]
    public async Task BoundedImageTextAndWave()
    {
        using var fx = new Fixture().Unity();
        var service = new PreviewService();
        var token = TestContext.Current.CancellationToken;
        IndexEntry Row(string key)
        {
            var item = SafeFileSystem.Stat(fx.Project, key);
            return new(key, item.Bytes, item.Utc, AssetRules.Classify(key), Origin.Source);
        }
        var text = await service.ReadAsync(fx.Project, Row("Assets/Wave.cs"), token);
        Assert.Equal("class Wave {}", text.Text);
        Assert.Contains("guid:", text.Meta);
        fx.Put("Assets/long.txt", new string('x', 500000));
        var preview = await service.ReadAsync(fx.Project, Row("Assets/long.txt"), token);
        Assert.True(preview.Truncated);
        Assert.Equal(32768, preview.Text?.Length);
        using (var bitmap = new SKBitmap(256, 64))
        {
            bitmap.Erase(SKColors.CornflowerBlue);
            using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(Path.Combine(fx.Project, "Assets/art.png"), data.ToArray());
        }
        var image = await service.ReadAsync(fx.Project, Row("Assets/art.png"), token, 128);
        Assert.NotNull(image.Png);
        using var decoded = SKBitmap.Decode(image.Png);
        Assert.Equal(128, decoded.Width);
        Assert.Equal(32, decoded.Height);
        if (!OperatingSystem.IsWindows()) return;
        using (var writer = new WaveFileWriter(Path.Combine(fx.Project, "Assets/test.wav"), new WaveFormat(44100, 16, 1)))
            writer.Write(new byte[88200], 0, 88200);
        var audio = await service.ReadAsync(fx.Project, Row("Assets/test.wav"), token);
        Assert.True(audio.Playable);
        Assert.Contains("00:01", audio.Format);
    }
}
