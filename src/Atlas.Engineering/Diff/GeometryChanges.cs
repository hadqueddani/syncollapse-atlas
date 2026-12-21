using Atlas.Core;
using Atlas.Infrastructure;
using Atlas.Optimizer;
using Atlas.Optimizer.Geometry;

namespace Atlas.Engineering;

public sealed record GeometryPair(MeshInspection A, MeshInspection B, MeshLevel? ExportedLevel = null)
{
    public double TriangleChange => (B.Asset.TriangleCount/(double)A.Asset.TriangleCount - 1)*100;
    public long InputChange => B.Asset.TotalBytes - A.Asset.TotalBytes;
    public long BufferChange => B.Asset.BufferBytes - A.Asset.BufferBytes;
}

/// <summary>Decodes the main file and each sidecar from its own tree. Archive entries and Git
/// objects are hash-checked in memory, without writing user-controlled file names to disk.</summary>
public sealed class GeometryChanges(GeometryEngine engine)
{
    sealed class VersionReader(VersionTree tree, string prefix) : IGeometryContent
    {
        public async Task<GeometryPayload> ReadAsync(string relative, int limit, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            string path = prefix.Length > 0 ? prefix+"/"+relative : relative;
            var file = tree.Find(path) ?? throw new FileNotFoundException();
            Guard.Require(tree.HasContent && file.Facts?.Lfs != true,"metadataOnly");
            Guard.Require(file.Bytes >= 0 && file.Bytes <= limit,"previewLimit");
            var data = GC.AllocateUninitializedArray<byte>((int)file.Bytes);
            using var output = new MemoryStream(data,true);
            await ProjectVersions.ReadContent(tree,file,output,ct).ConfigureAwait(false);
            Guard.Require(output.Position == file.Bytes,"changed");
            return new(data,file.Modified,file.Hash);
        }
    }

    public static bool Supported(VersionDelta change) => !change.Flags.HasFlag(FileDelta.LfsPointer) &&
        change.From != null && change.To != null && GeometryEngine.CanRead(change.From.Path) && GeometryEngine.CanRead(change.To.Path);

    public async Task<GeometryPair> CompareAsync(ProjectComparison pair,VersionDelta change,CancellationToken ct)
    {
        Guard.Require(Supported(change),"unsupported");
        Guard.Require(pair.A.HasContent && pair.B.HasContent,"metadataOnly");
        async Task<MeshInspection> Side(VersionTree tree,VersionFile file)
        {
            Guard.Require(tree.Find(file.Path)==file,"stale");
            var reader=new VersionReader(tree,RelativePath.Parent(file.Path));
            return await engine.InspectRevisionAsync(file.Path,reader,ct).ConfigureAwait(false);
        }
        var a = await Side(pair.A,change.From!).ConfigureAwait(false);
        var b = await Side(pair.B,change.To!).ConfigureAwait(false);
        return new(a,b);
    }

    public async Task<GeometryPair> CompareExportAsync(MeshJob job,MeshLevel level,CancellationToken ct)
    {
        if (!job.Verified || job.Output is not { } output || !output.Levels.Contains(level))
            throw new MediaException("expired");
        var a = await engine.InspectAsync(job.Source.Path,ct).ConfigureAwait(false);
        Guard.Require(a.Asset.Sources.SequenceEqual(job.Source.Files),"changed");
        var path = SafeFileSystem.Child(SafeFileSystem.Root(output.Directory),level.Name);
        var b = await engine.InspectAsync(path,ct).ConfigureAwait(false);
        var manifest = output.Files.ToDictionary(f=>f.Name,RelativePath.Comparer);
        foreach (var source in b.Asset.Sources)
            Guard.Require(manifest.TryGetValue(source.Relative,out var item) && item.Bytes == source.Bytes &&
                item.Sha256 == source.Hash,"changed");
        Guard.Require(b.Asset.TotalBytes == level.BundleBytes && b.Asset.TriangleCount == level.Triangles &&
            b.Asset.VertexCount == level.Vertices && !b.Asset.MissingTextures && b.Asset.Features.MissingLibraries == 0,"changed");
        return new(a,b,level);
    }
}
