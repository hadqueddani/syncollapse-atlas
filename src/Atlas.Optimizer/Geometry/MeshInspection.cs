using System.Numerics;
using static Atlas.Optimizer.Geometry.MeshLimits;

namespace Atlas.Optimizer.Geometry;

public readonly record struct MeshBounds(Vector3 Minimum, Vector3 Maximum)
{
    public Vector3 Size => Maximum - Minimum;
    public Vector3 Center => (Minimum + Maximum) * .5f;
    public float Extent => MathF.Max(Size.X, MathF.Max(Size.Y, Size.Z));
    public float Radius => Size.Length() * .5f;
    public MeshBounds With(Vector3 point) => new(Vector3.Min(Minimum, point), Vector3.Max(Maximum, point));
    public MeshBounds With(MeshBounds box) => With(box.Minimum).With(box.Maximum);
    public static MeshBounds From(ReadOnlySpan<MeshVertex> points)
    {
        var box = new MeshBounds(points[0].Position, points[0].Position);
        foreach (ref readonly var p in points) box = box.With(p.Position);
        return box;
    }
}

public enum GeometryIssue
{
    MissingNormals, InvalidNormals, OpposedNormals, MissingUv, UvSeams, RepeatedVertices, UnusedVertices,
    DegenerateFaces, RepeatedFaces, NonManifold, InconsistentWinding, ReflectedTransform, SingularTransform,
    HighDensity, RepeatedMaterial, SharedMaterial, RepeatedPart, MissingImage, UnboundUv, MissingLibrary,
    ApproximateMaterial, SourceWarning, BakedScene, Animated, ExtraChannels, OtherPrimitives, InvalidColors,
    InvalidTangents
}

public sealed record MeshFinding(GeometryIssue Issue, int Count, int Part = -1, int[]? Vertices = null,
    int RelatedPart = -1, int Material = -1);

[Flags]
public enum VertexMark : byte
{
    None = 0, Boundary = 1, UvSeam = 2, NormalSeam = 4, Crease = 8, Support = 16, Shared = 32, AttributeSeam = 64,
    NonManifold = 128
}

public sealed record MeshTopology(MeshBounds Bounds, double SurfaceArea, VertexMark[] Marks,
    int OpenEdges, int DistinctPositions, int DistinctVertices)
{
    public double? TriangleDensity(int triangles) => SurfaceArea > 0 ? triangles / SurfaceArea : null;
}

public sealed record MeshInspection(MeshAsset Asset, MeshBounds Bounds, MeshTopology[] Topology, MeshFinding[] Findings)
{
    public long DecodedTextureBytes => Asset.Textures.Select(t => t.Image).Distinct().Sum(t => (long)t.Width * t.Height * 4);
    public bool HasInvalidAttributes => Findings.Any(f => f.Issue is GeometryIssue.InvalidColors or
        GeometryIssue.InvalidNormals or GeometryIssue.InvalidTangents or GeometryIssue.UnboundUv);
}

public sealed partial class GeometryEngine
{
    public Task<MeshInspection> InspectAsync(string file, CancellationToken ct, IProgress<int>? progress = null)
        => RunAsync(() =>
        {
            progress?.Report(0);
            var model = Read(file, ct);
            progress?.Report(30);
            return Analyze(model, ct, progress);
        }, ct);

    public Task<MeshInspection> AnalyzeAsync(MeshAsset model, CancellationToken ct)
        => RunAsync(() => Analyze(model, ct), ct);

    internal static MeshInspection Analyze(MeshAsset model, CancellationToken ct, IProgress<int>? progress = null)
    {
        Require(model.Parts.Length > 0 && model.Parts[0].Vertices.Length > 0, "mesh-empty");
        Count(model.VertexCount, MaxVertices);
        Count(model.TriangleCount, MaxTriangles);
        Count(model.Parts.Length, MaxParts);
        var topology = new MeshTopology[model.Parts.Length];
        List<MeshFinding> findings = [];
        var bounds = new MeshBounds(model.Parts[0].Vertices[0].Position, model.Parts[0].Vertices[0].Position);
        Dictionary<(MeshBounds, int, ulong), int> sets = [];
        Dictionary<int, int> materialUse = [];
        long complete = 0;
        long total = model.VertexCount + model.TriangleCount;
        for (int i = 0; i < model.Parts.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            var part = model.Parts[i];
            Validate(part, model.Materials.Length, ct);
            var item = MeshTopologyBuilder.Build(part, i, findings, ct, out ulong fingerprint);
            topology[i] = item;
            bounds = bounds.With(item.Bounds);
            if (part.Transform != TransformState.Regular)
                findings.Add(new(part.Transform == TransformState.Reflected ? GeometryIssue.ReflectedTransform :
                    GeometryIssue.SingularTransform, 1, i));
            var signature = (item.Bounds, part.Triangles, fingerprint);
            if (!sets.TryAdd(signature, i))
                findings.Add(new(GeometryIssue.RepeatedPart, 1, i, RelatedPart: sets[signature]));
            if (part.Material >= 0)
            {
                if (!materialUse.TryAdd(part.Material, i))
                    findings.Add(new(GeometryIssue.SharedMaterial, 1, i, RelatedPart: materialUse[part.Material], Material: part.Material));
                foreach (var map in model.Materials[part.Material].Maps)
                    if (!part.Has((MeshChannels)(4 << map.Coordinates)))
                    { findings.Add(new(GeometryIssue.UnboundUv, 1, i, Material: part.Material)); break; }
            }
            if (part.Triangles >= 150000) findings.Add(new(GeometryIssue.HighDensity, part.Triangles, i));
            complete += part.Vertices.Length + part.Triangles;
            progress?.Report(30 + (int)(complete * 62 / total));
        }
        if (topology.Length > 1) MarkShared(model, topology, ct);
        Dictionary<MeshMaterial,int> originals = [];
        for (int i = 0; i < model.Materials.Length; i++)
            if (!originals.TryAdd(model.Materials[i] with { Name = "" }, i))
                findings.Add(new(GeometryIssue.RepeatedMaterial, 1, Material: i));

        void Report(GeometryIssue issue, int n) { if (n > 0) findings.Add(new(issue, n)); }
        var status = model.Features;
        Report(GeometryIssue.MissingImage, model.Textures.Count(t => !t.Image.Present));
        Report(GeometryIssue.MissingLibrary, status.MissingLibraries);
        Report(GeometryIssue.ApproximateMaterial, status.ApproximateMaterials ? 1 : 0);
        Report(GeometryIssue.BakedScene, status.Baked ? 1 : 0);
        Report(GeometryIssue.Animated, status.Animated ? 1 : 0);
        Report(GeometryIssue.ExtraChannels, status.ExtraChannels);
        Report(GeometryIssue.OtherPrimitives, status.OtherPrimitives ? 1 : 0);
        Report(GeometryIssue.SourceWarning, status.Warnings);
        progress?.Report(100);
        return new(model, bounds, topology, findings.ToArray());
    }

    static void MarkShared(MeshAsset model, MeshTopology[] topology, CancellationToken ct)
    {
        Dictionary<Vector3, int> first = new(model.VertexCount);
        for (int p = 0; p < model.Parts.Length; p++)
        {
            var vertices = model.Parts[p].Vertices;
            for (int i = 0; i < vertices.Length; i++)
            {
                if ((i & 16383) == 0) ct.ThrowIfCancellationRequested();
                var key = vertices[i].Position;
                if (!first.TryAdd(key, p) && first[key] != p) first[key] = -1;
            }
        }
        for (int p = 0; p < model.Parts.Length; p++)
        {
            var vertices = model.Parts[p].Vertices;
            for (int i = 0; i < vertices.Length; i++)
            {
                if ((i & 16383) == 0) ct.ThrowIfCancellationRequested();
                if (first[vertices[i].Position] == -1) topology[p].Marks[i] |= VertexMark.Shared;
            }
        }
    }
}
