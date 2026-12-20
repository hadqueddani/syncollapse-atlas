using Atlas.Infrastructure;
using Atlas.Unity;
using NAudio.Wave;
using SkiaSharp;
using System.Diagnostics;

namespace Atlas.Tests;

public sealed class MediaTests
{
    static IndexEntry Inspect(Fixture fx, string path)
    {
        var item = SafeFileSystem.Stat(fx.Project, path);
        return new(item.Relative,item.Bytes,item.Utc,AssetRules.Classify(item.Relative),Origin.Source);
    }

    [Fact]
    public async Task PngCopyIsBoundedAndNeverReplacesPriorCopies()
    {
        using var fx = new Fixture().Unity();
        const string key = "Assets/art.png";
        var path = Path.Combine(fx.Project,key);
        using (var bitmap = new SKBitmap(2048, 512))
        {
            bitmap.Erase(SKColors.CadetBlue);
            using var data = bitmap.Encode(SKEncodedImageFormat.Png,100);
            File.WriteAllBytes(path,data.ToArray());
        }
        var ct = TestContext.Current.CancellationToken;
        var original = await Streams.HashAsync(path,ct);
        var service = new MediaExporter(new());
        var project = new Project(1,new ProjectProbe().Inspect(fx.Project));
        var input = Inspect(fx,key);
        var output = await service.ExportAsync(project,input,fx.Destination,"",ct);
        var other = await service.ExportAsync(project,input,fx.Destination,"",ct);
        Assert.NotEqual(output,other);
        using var decoded = SKBitmap.Decode(output);
        Assert.Equal(1024,decoded.Width);
        Assert.Equal(original,await Streams.HashAsync(path,ct));
        await Assert.ThrowsAsync<InvalidDataException>(() => service.ExportAsync(project,input,fx.Project,"",ct));
    }

    [Fact]
    public async Task ExternalConverterNeedsUserSelectedTool()
    {
        using var fx = new Fixture().Unity();
        var ct = TestContext.Current.CancellationToken;
        using (var writer = new WaveFileWriter(Path.Combine(fx.Project,"Assets/test.wav"),new WaveFormat(44100,16,1)))
            writer.Write(new byte[88200],0,88200);
        var service = new MediaExporter(new());
        var project = new Project(1,new ProjectProbe().Inspect(fx.Project));
        var input = Inspect(fx,"Assets/test.wav");
        await Assert.ThrowsAsync<FileNotFoundException>(() => service.ExportAsync(project,input,fx.Destination,"",ct));
    }

    [Fact]
    public async Task LocalFfmpegConvertsSyntheticAudioAndVideo()
    {
        var tool = Environment.GetEnvironmentVariable("ATLAS_TEST_FFMPEG");
        if(string.IsNullOrWhiteSpace(tool))tool=Atlas.Optimizer.ToolPair.Resolve()?.FFmpeg;
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(tool), "Set ATLAS_TEST_FFMPEG to a trusted FFmpeg binary.");
        using var fx = new Fixture().Unity();
        var ct = TestContext.Current.CancellationToken;
        using (var writer = new WaveFileWriter(Path.Combine(fx.Project,"Assets/test.wav"),new WaveFormat(44100,16,1)))
            writer.Write(new byte[88200],0,88200);
        var service = new MediaExporter(new());
        var project = new Project(1,new ProjectProbe().Inspect(fx.Project));
        var input = Inspect(fx,"Assets/test.wav");
        var output = await service.ExportAsync(project,input,fx.Destination,tool,ct);
        Assert.Equal("OggS", System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(output),0,4));
        var video = Path.Combine(fx.Project,"Assets/sample.mkv");
        var start = new ProcessStartInfo(tool) { CreateNoWindow = true, UseShellExecute = false };
        foreach (var a in new[] {"-v","error","-f","lavfi","-i","testsrc2=size=128x96:rate=10","-t","0.5","-c:v","ffv1",video})
            start.ArgumentList.Add(a);
        using var process = Process.Start(start)!;
        await process.WaitForExitAsync(ct);
        Assert.Equal(0,process.ExitCode);
        var movie = await service.ExportAsync(project,Inspect(fx,"Assets/sample.mkv"),fx.Destination,tool,ct);
        Assert.True(File.ReadAllBytes(movie).AsSpan().StartsWith(new byte[]{0x1a,0x45,0xdf,0xa3}));
    }
}
