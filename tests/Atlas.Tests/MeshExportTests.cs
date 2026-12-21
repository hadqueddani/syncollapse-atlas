using System.Security.Cryptography;
using System.Text.Json;
using Atlas.Infrastructure;
using Atlas.Optimizer;
using Atlas.Optimizer.Geometry;

namespace Atlas.Tests;

public class MeshExportTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;
    internal static MeshExporter Writer(Fixture f, Func<string,long>? free = null)
    {
        var state = new LocalState(f.State);
        return new(state, new(state,free), new(state));
    }

    [Theory]
    [InlineData(GeometryFormat.Glb, false, false)]
    [InlineData(GeometryFormat.Gltf, false, true)]
    [InlineData(GeometryFormat.Glb, true, false)]
    [InlineData(GeometryFormat.Gltf, true, true)]
    [InlineData(GeometryFormat.Obj, false, false)]
    public async Task OutputsRoundTripAndReferenceTheNewTextureWithoutModifyingOriginals(GeometryFormat format, bool compress, bool quantize)
    {
        using var f = new Fixture();
        var source = MeshImportTests.WriteMaterial(f);
        var engine = new GeometryEngine();
        var inspection = await engine.InspectAsync(source, Ct);
        var directory = Path.Combine(f.Destination, "Isla 東京");
        var recipe = new MeshRecipe { Reduction = 0, Format = format, Quantize = quantize, Compress = compress };
        var result = await Writer(f).ExportAsync(inspection, recipe, directory, Ct);
        var level = Assert.Single(result.Levels);
        Assert.Equal(2, level.Triangles);
        Assert.Equal(4, level.Vertices);
        var actual = await engine.ImportAsync(Path.Combine(directory,level.Name), Ct);
        Assert.Equal(32, Assert.Single(actual.Textures).Image.Width);
        Assert.All(actual.Sources, s => Assert.True(File.Exists(Path.Combine(directory,s.Relative))));
        foreach (var file in result.Files)
        {
            var data = await File.ReadAllBytesAsync(Path.Combine(directory,file.Name), Ct);
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(data)), file.Sha256);
        }
        GeometrySourceUnchanged(inspection);
        var repeated = await Assert.ThrowsAsync<MediaException>(() => Writer(f).ExportAsync(inspection, recipe, directory, Ct));
        Assert.Equal("occupied", repeated.Code);
        if (Environment.GetEnvironmentVariable("ATLAS_CAPTURE") is { Length: > 0 } home)
        {
            var folder = Directory.CreateDirectory(Path.Combine(home,"models", $"{format}-{compress}-{quantize}")).FullName;
            foreach (var file in result.Files)
                File.Copy(Path.Combine(directory,file.Name), Path.Combine(folder,file.Name), true);
        }
    }

    static void GeometrySourceUnchanged(MeshInspection inspection)
        => MeshExporter.RequireFiles(inspection.Asset, Ct);

    [Fact]
    public async Task FourLevelSetWithHighPrecisionAttributesAndCompressedIndicesIsReimported()
    {
        using var f = new Fixture();
        var engine = new GeometryEngine();
        var start = await engine.ImportAsync(MeshImportTests.WriteMaterial(f), Ct);
        var grid = GeometryTests.Grid(32,.03f);
        for (int i = 0; i < grid.Vertices.Length; i++)
        {
            grid.Vertices[i].Uv1 = grid.Vertices[i].Uv0 * 4;
            grid.Vertices[i].Tangent = new(1,0,0,-1);
        }
        grid = grid with { Channels = grid.Channels | MeshChannels.Tangent | MeshChannels.Uv1 };
        var source = await engine.AnalyzeAsync(start with { Parts = [grid] }, Ct);
        var profile = MeshRecipe.For(GeometryPreset.LodGeneration) with { Compress = true, Quantize = true, Indices = IndexChoice.UInt32 };
        var folder = Path.Combine(f.Destination, "Jetty");
        var result = await Writer(f).ExportAsync(source, profile, folder, Ct);
        Assert.Equal(4, result.Levels.Length);
        Assert.Equal(5, result.Files.Length);
        int triangles = int.MaxValue;
        foreach (var level in result.Levels)
        {
            var input = await engine.ImportAsync(Path.Combine(folder,level.Name), Ct);
            Assert.True(input.TriangleCount < triangles);
            Assert.Equal(32, input.Parts[0].SourceIndexBits);
            Assert.Equal(grid.Channels, input.Channels);
            Assert.All(input.Parts[0].Vertices, v => Assert.Equal((1-v.Position.Y)*4, v.Uv1.Y, 5));
            triangles = input.TriangleCount;
        }
        var report = JsonSerializer.Deserialize<MeshReport>(await File.ReadAllTextAsync(Path.Combine(folder,"atlas-geometry.json"),Ct), MeshExporter.Json);
        Assert.Equal(profile.Levels[1].Transition, report!.Levels[1].Transition);
        Assert.Equal(4, report.Artifacts.Length);
        if (Environment.GetEnvironmentVariable("ATLAS_CAPTURE") is { Length: > 0 } home)
        {
            var copy = Directory.CreateDirectory(Path.Combine(home,"models","lod")).FullName;
            foreach (var file in result.Files)
                File.Copy(Path.Combine(folder,file.Name), Path.Combine(copy,file.Name), true);
        }
    }

    [Fact]
    public async Task OutputChangedAfterRoundTripIsRejectedAndOnlyOwnedFilesAreCleaned()
    {
        using var f = new Fixture();
        var input = await new GeometryEngine().InspectAsync(MeshImportTests.WriteMaterial(f), Ct);
        var folder = Path.Combine(f.Destination, "Export");
        var progress = new Callback(x =>
        {
            if (x.Percent != 94) return;
            string staging = Directory.EnumerateDirectories(f.Destination).Single();
            File.AppendAllText(Path.Combine(staging,"Model.glb"), "changed");
            File.WriteAllText(Path.Combine(staging,"keep.txt"), "not owned");
        });
        var ex = await Assert.ThrowsAsync<MediaException>(() => Writer(f).ExportAsync(input, new(), folder, Ct, progress));
        Assert.Equal("mesh-verify", ex.Code);
        Assert.False(Directory.Exists(folder));
        Assert.Equal("keep.txt", Path.GetFileName(Assert.Single(Directory.EnumerateFiles(f.Destination, "*", SearchOption.AllDirectories))));
    }

    [Fact]
    public async Task ColoredObjRoundTripPreservesTheRgbVertexExtension()
    {
        using var f = new Fixture();
        var engine = new GeometryEngine();
        var imported = await engine.ImportAsync(MeshImportTests.WriteMaterial(f), Ct);
        var model = await engine.AnalyzeAsync(imported with { Parts = [GeometryTests.Grid(4)] }, Ct);
        var result = await Writer(f).ExportAsync(model, new() { Format = GeometryFormat.Obj, Reduction = 0 },
            Path.Combine(f.Destination,"Colored"),Ct);
        Assert.Equal(25, Assert.Single(result.Levels).Vertices);
    }

    sealed class Callback(Action<MeshProgress> action) : IProgress<MeshProgress>
    {
        public void Report(MeshProgress value) => action(value);
    }

    [Fact]
    public async Task CancellationAfterEncodingLeavesNoOutputOrStagingAndDoesNotTouchMeta()
    {
        using var f = new Fixture().Unity();
        var file = MeshImportTests.WriteMaterial(f,"Assets/Pier.obj");
        var meta = f.Put("Assets/Pier.obj.meta","guid: aaaa1111aaaa1111aaaa1111aaaa1111");
        var engine = new GeometryEngine();
        var input = await engine.InspectAsync(file, Ct);
        var writer = Writer(f);
        var directory = Path.Combine(f.Destination,"Export");
        using var cancel = new CancellationTokenSource();
        var progress = new Callback(x => { if (x.Stage == "verifying") cancel.Cancel(); });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            writer.ExportAsync(input, new(), directory, cancel.Token, progress));
        Assert.Empty(Directory.EnumerateFileSystemEntries(f.Destination));
        Assert.Equal("guid: aaaa1111aaaa1111aaaa1111aaaa1111", await File.ReadAllTextAsync(meta,Ct));
        GeometrySourceUnchanged(input);
        var ex = await Assert.ThrowsAsync<MediaException>(() =>
            writer.ExportAsync(input, new(), Path.Combine(f.Project,"Assets","Bad"), Ct));
        Assert.Equal("unsafe", ex.Code);
    }

    [Fact]
    public async Task NotEnoughSpaceOrChangedSidecarWithSameLengthAndDateStopsTheExport()
    {
        using var f = new Fixture();
        var input = await new GeometryEngine().InspectAsync(MeshImportTests.WriteMaterial(f), Ct);
        var destination = Path.Combine(f.Destination,"Model");
        var full = await Assert.ThrowsAsync<MediaException>(() => Writer(f,_ => 0).ExportAsync(input,new(),destination,Ct));
        Assert.Equal("space", full.Code);
        var library = Path.Combine(f.Project,"Models","materials","brick.mtl");
        var stamp = File.GetLastWriteTimeUtc(library);
        var before = await File.ReadAllTextAsync(library,Ct);
        await File.WriteAllTextAsync(library, before.Replace("0.5","0.3"),Ct);
        File.SetLastWriteTimeUtc(library,stamp);
        var ex = await Assert.ThrowsAsync<MediaException>(() => Writer(f).ExportAsync(input,new(),destination,Ct));
        Assert.Equal("changed", ex.Code);
        Assert.Empty(Directory.EnumerateFileSystemEntries(f.Destination));
    }
}
