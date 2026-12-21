using System.Diagnostics;
using System.Numerics;
using static Atlas.Optimizer.Geometry.MeshLimits;

namespace Atlas.Optimizer.Geometry;

public sealed record MeshReduction(MeshAsset Model, int Level, int Target, double ProcessingMs,
    float RelativeError, int LockedVertices, int OriginalTriangles, bool RetainedTransparentOrder)
{
    public double Reduction => 100 * (1 - Model.TriangleCount / (double)OriginalTriangles);
    public bool TargetMet => Model.TriangleCount <= Target;
}

public sealed partial class GeometryEngine
{
    public Task<MeshReduction> SimplifyAsync(MeshInspection source, MeshRecipe recipe, int level, CancellationToken ct,
        IProgress<int>? progress = null) => RunAsync(() => Simplify(source, recipe, level, ct, progress), ct);

    internal static MeshReduction Simplify(MeshInspection source, MeshRecipe recipe, int level,
        CancellationToken ct, IProgress<int>? progress = null)
    {
        var watch = Stopwatch.StartNew();
        ct.ThrowIfCancellationRequested();
        var asset = source.Asset;
        if (asset.ReadOnlyReason is { } reason) throw new MediaException(reason);
        recipe.Validate(asset.Parts.Length);
        Require(level == -1 || recipe.GenerateLods && (uint)level < (uint)recipe.Levels.Length, "mesh-levels");
        int target = recipe.Target(asset.TriangleCount, level);
        float tolerance = level < 0 ? recipe.Error : recipe.Levels[level].Error;
        var settings = (recipe.Deduplicate ? MeshOps.Deduplicate : 0)
            | (recipe.Borders ? MeshOps.Border : 0)
            | (recipe.Normals ? MeshOps.Normals : 0)
            | (recipe.UvSeams ? MeshOps.PreserveUv : 0)
            | (recipe.Attributes ? MeshOps.Attributes : 0)
            | (recipe.Cache ? MeshOps.Cache : 0)
            | (recipe.Fetch ? MeshOps.Fetch : 0)
            | (recipe.Overdraw ? MeshOps.Overdraw : 0)
            | (recipe.Silhouette ? MeshOps.Folds : 0)
            | (recipe.TrimDegenerate ? MeshOps.Trim : 0);
        var preserve = VertexMark.NonManifold
            | (recipe.Borders ? VertexMark.Boundary : 0)
            | (recipe.Silhouette ? VertexMark.Support | VertexMark.Crease : 0)
            | (recipe.UvSeams ? VertexMark.UvSeam : 0)
            | (recipe.Normals ? VertexMark.NormalSeam : 0)
            | (recipe.Materials ? VertexMark.Shared : 0)
            | (recipe.Attributes ? VertexMark.AttributeSeam : 0);
        int original = asset.TriangleCount;
        var parts = new MeshPart[asset.Parts.Length];
        var whole = recipe.Regions.Where(x => x.Radius == 0).Select(x => x.Part).ToHashSet();
        int available = original - whole.Sum(i => asset.Parts[i].Triangles);
        int budget = Math.Max(0, target - original + available);
        int complete = 0, locked = 0;
        float maxError = 0;
        bool transparent = false;
        progress?.Report(0);
        using var worker = new MeshWorker(ct);
        for (int i = 0; i < parts.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            var input = asset.Parts[i];
            if (whole.Contains(i) || input.Vertices.Length < 3)
            {
                parts[i] = input;
                locked += input.Vertices.Length;
            }
            else
            {
                int goal = Math.Clamp((int)Math.Round(budget * (double)input.Triangles / Math.Max(1, available)), 1, input.Triangles);
                available -= input.Triangles;
                budget = Math.Max(0, budget - goal);
                var marks = source.Topology[i].Marks;
                var regions = recipe.Regions.Where(zone => zone.Part == -1 || zone.Part == i).ToArray();
                var locks = new byte[input.Vertices.Length];
                for (int v = 0; v < locks.Length; v++)
                {
                    if ((v & 16383) == 0) ct.ThrowIfCancellationRequested();
                    if ((marks[v] & preserve) != 0) locks[v] = 1;
                    else foreach (var zone in regions)
                    {
                        if (Vector3.DistanceSquared(zone.Center,input.Vertices[v].Position) <= zone.Radius * zone.Radius)
                        { locks[v] = 1; break; }
                    }
                    if (locks[v] != 0) locked++;
                }
                var flags = settings;
                if (input.Material >= 0 && asset.Materials[input.Material].Alpha == MeshAlpha.Blend)
                {
                    flags &= ~(MeshOps.Cache | MeshOps.Overdraw);
                    transparent = true;
                }
                var reduced = worker.ProcessPart(input, goal, tolerance, flags, locks);
                parts[i] = recipe.RebuildNormals ? Normals(reduced.Part, ct) : reduced.Part;
                maxError = Math.Max(maxError, reduced.Error);
            }
            complete += input.Triangles;
            progress?.Report((int)(complete * 100L / original));
        }
        // A preview has no encoded file size until the writer verifies actual output.
        var model = asset with { Path = "", Sources = [], Parts = parts };
        return new(model, level, target, watch.Elapsed.TotalMilliseconds, maxError, locked, original, transparent);
    }

    static MeshPart Normals(MeshPart part, CancellationToken ct)
    {
        Require(!part.Has(MeshChannels.Tangent), "mesh-tangent");
        var vertices = part.Vertices;
        var ix = part.Indices;
        foreach (ref var vertex in vertices.AsSpan()) vertex.Normal = default;
        var extent = MeshBounds.From(vertices).Extent;
        var scale = extent > 1e-18f ? 1 / extent : 1;
        for (int i = 0; i < ix.Length; i += 3)
        {
            if ((i & 16383) == 0) ct.ThrowIfCancellationRequested();
            ref var a = ref vertices[ix[i]];
            ref var b = ref vertices[ix[i+1]];
            ref var c = ref vertices[ix[i+2]];
            var n = Vector3.Cross((b.Position-a.Position)*scale,(c.Position-a.Position)*scale);
            a.Normal += n; b.Normal += n; c.Normal += n;
        }
        foreach (ref var vertex in vertices.AsSpan())
        {
            Require(vertex.Normal.LengthSquared() > 1e-30f, "mesh-normal");
            vertex.Normal = Vector3.Normalize(vertex.Normal);
        }
        return part with { Channels = part.Channels | MeshChannels.Normal };
    }
}
