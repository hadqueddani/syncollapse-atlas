using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Atlas.Core;
using Atlas.Infrastructure;
using static Atlas.Optimizer.Geometry.MeshLimits;

namespace Atlas.Optimizer.Geometry;

public sealed record MeshProgress(string Stage, int Percent, int Level = -1);
public sealed record MeshLevel(int Level, string Name, int Target, int Triangles, int Vertices, int Parts,
    long FileBytes, long BundleBytes, long BufferBytes, double SimplificationMs, float RelativeError, int Locked,
    float? Transition, float? ReferenceDistance, bool TransparentOrder);
public sealed record MeshExport(string Directory, MeshLevel[] Levels, MeshArtifact[] Files, double ElapsedMs)
{
    [JsonIgnore] public long Bytes => Files.Sum(x => x.Bytes);
}
public sealed record MeshReport(string Format, int Schema, string SourceDigest, long InputBytes, int InputVertices,
    int InputTriangles, MeshChannels Channels, MeshFeatures Features, MeshRecipe Options, MeshLevel[] Levels,
    MeshArtifact[] Artifacts, long Utc);

/// <summary>Copy-only geometry publisher. Every level is closed, re-opened, compared, hashed and
/// included in a single atomic directory rename. No Unity source, .meta or previous export is replaced.</summary>
public sealed class MeshExporter(LocalState state, OutputPlanner planner, MediaStore store)
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true, Converters = { new JsonStringEnumConverter() }, MaxDepth = 24,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public Task<MeshExport> ExportAsync(MeshInspection source, MeshRecipe recipe, string destination, CancellationToken ct,
        IProgress<MeshProgress>? progress = null) => GeometryEngine.RunAsync(() =>
            Export(source, recipe, destination, Guid.NewGuid().ToString("N"), ct, progress), ct);

    internal void Destination(string destination)
    {
        var folder = SafeFileSystem.Root(Path.GetDirectoryName(destination)!);
        var name = RelativePath.ValidateName(Path.GetFileName(destination));
        Require(!name.StartsWith('.') && !name.EndsWith(".meta", StringComparison.OrdinalIgnoreCase) &&
            ProjectPaths.UnityRoot(folder) == null && !ProjectPaths.Reserved(destination,state.Home), "unsafe");
        Require(SafeFileSystem.Child(folder, name).Equals(destination, RelativePath.Comparison), "unsafe");
        if (Path.Exists(destination) || Path.Exists(destination + ".meta")) throw new MediaException("occupied");
        SafeFileSystem.RequireVacant(destination);
        SafeFileSystem.RequireVacant(destination + ".meta");
    }

    internal static void RequireFiles(MeshAsset asset, CancellationToken ct)
    {
        Require(asset.Sources.Length > 0 && !string.IsNullOrEmpty(asset.Path), "changed");
        var root = SafeFileSystem.Root(Path.GetDirectoryName(asset.Path)!);
        foreach (var source in asset.Sources)
        {
            ct.ThrowIfCancellationRequested();
            string path = SafeFileSystem.Child(root, source.Relative);
            using var hold = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, FileOptions.SequentialScan);
            Require(hold.Length == source.Bytes && File.GetLastWriteTimeUtc(path).Ticks == source.Modified &&
                MeshStage.Digest(hold,ct) == source.Hash, "changed");
        }
    }

    internal MeshExport Export(MeshInspection source, MeshRecipe recipe, string destination, string id, CancellationToken ct,
        IProgress<MeshProgress>? progress, Action<MeshPending>? journal = null, Action<MeshExport>? publishing = null)
    {
        var watch = Stopwatch.StartNew();
        var asset = source.Asset;
        ct.ThrowIfCancellationRequested();
        progress?.Report(new("checking", 0));
        recipe.Validate(asset.Parts.Length);
        Destination(destination);
        RequireFiles(asset, ct);
        MeshVerifier.CheckSource(asset, recipe, ct);
        var limits = store.Settings();
        int count = recipe.GenerateLods ? recipe.Levels.Length : 1;
        var path = Path.GetDirectoryName(destination)!;
        long imageBytes = asset.Textures.Sum(x => (long)x.Image.Data.Length);
        long estimate = Math.Min(MaxModel, asset.BufferBytes * (recipe.Format == GeometryFormat.Obj ? 6 : 2) + imageBytes + 2 * MiB);
        planner.RequireSpace(path, estimate * (count + (recipe.Format == GeometryFormat.Glb ? 1 : 0)) + UnityLodWriter.Estimate(recipe,asset), limits);
        using var stage = new MeshStage(state, destination, id, journal);
        using var companion = recipe.GenerateLods && recipe.UnityGroup ? new UnityLodWriter(stage,recipe) : null;
        var levels = new MeshLevel[count];
        for (int i = 0; i < count; i++)
        {
            ct.ThrowIfCancellationRequested();
            int lod = recipe.GenerateLods ? i : -1;
            void Notify(string step, int percent) => progress?.Report(new(step, 4 + (i * 90 + percent * 90 / 100) / count, lod));
            Notify("simplifying", 0);
            levels[i] = Level(stage, source, recipe, lod, ct, Notify, companion);
        }
        progress?.Report(new("verifying", 94));
        companion?.Finish(levels,ct);
        var report = new MeshReport("atlas.geometry", 1, asset.Sources[0].Hash, asset.TotalBytes,
            asset.VertexCount, asset.TriangleCount, asset.Channels, asset.Features, recipe, levels, stage.Hashes(ct), Units.Now);
        using (var file = stage.Create("atlas-geometry.json"))
        {
            JsonSerializer.Serialize(file, report, Json);
            file.Flush(true);
            file.Position = 0;
            var verify = JsonSerializer.Deserialize<MeshReport>(file, Json);
            Require(verify?.SourceDigest == report.SourceDigest && verify.Levels.SequenceEqual(levels), "mesh-verify");
        }
        var files = stage.Hashes(ct);
        RequireFiles(asset, ct);
        planner.RequireSpace(path, 0, limits);
        progress?.Report(new("publishing", 98));
        var result = new MeshExport(destination, levels, files, watch.Elapsed.TotalMilliseconds);
        publishing?.Invoke(result);
        stage.Publish(files, ct);
        progress?.Report(new("complete", 100));
        return result with { ElapsedMs = watch.Elapsed.TotalMilliseconds };
    }

    static MeshLevel Level(MeshStage stage, MeshInspection source, MeshRecipe recipe, int level, CancellationToken ct,
        Action<string,int> report,UnityLodWriter? companion)
    {
        var reduction = GeometryEngine.Simplify(source, recipe, level, ct);
        var model = reduction.Model;
        var stem = level < 0 ? "Model" : "LOD" + level;
        report("encoding", 48);
        string name = recipe.Format == GeometryFormat.Obj ? WavefrontWriter.Write(model, stem, stage, ct) :
            new GltfWriter(model,recipe,stage,ct).Write(stem);
        report("verifying", 80);
        var imported = GeometryEngine.Read(SafeFileSystem.Child(stage.Root, name), ct);
        MeshVerifier.RoundTrip(model, imported, recipe, ct);
        stage.Verified(imported);
        companion?.Append(level,imported,ct);
        var display = level < 0 ? null : recipe.Levels[level];
        return new(level, name, reduction.Target, imported.TriangleCount, imported.VertexCount, imported.Parts.Length,
            imported.FileBytes, imported.TotalBytes, imported.BufferBytes, reduction.ProcessingMs, reduction.RelativeError,
            reduction.LockedVertices, display?.Transition, display?.Distance, reduction.RetainedTransparentOrder);
    }
}
