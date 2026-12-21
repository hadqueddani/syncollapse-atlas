using System.Numerics;
using static Atlas.Optimizer.Geometry.MeshLimits;

namespace Atlas.Optimizer.Geometry;

public sealed record SurfaceSamples(float[][] FaceError, int Samples, int Faces, int TotalFaces, double Maximum, double Rms)
{
    public bool Partial => Faces < TotalFaces;
}

public sealed record SurfaceDeviation(SurfaceSamples Original, SurfaceSamples Candidate, double Extent)
{
    public int Samples => Original.Samples + Candidate.Samples;
    public double Peak => Math.Max(Original.Maximum, Candidate.Maximum);
    public double? Normalized => Extent > 0 ? Peak / Extent : null;
    public double Rms => Math.Sqrt((Original.Rms * Original.Rms * Original.Samples +
        Candidate.Rms * Candidate.Rms * Candidate.Samples) / Samples);
}

public sealed partial class GeometryEngine
{
    /// <summary>Bidirectional point-to-triangle sampling in the same world space.
    /// A sampled lower bound on the largest discrepancy, never a Hausdorff guarantee.</summary>
    public Task<SurfaceDeviation> MeasureAsync(MeshAsset original, MeshAsset candidate, CancellationToken ct,
        int maxFacesPerDirection = 100_000, IProgress<int>? progress = null)
        => RunAsync(() =>
        {
            Count(maxFacesPerDirection, 500_000, 1);
            static MeshBounds Bounds(MeshAsset model) =>
                model.Parts.Select(x => MeshBounds.From(x.Vertices)).Aggregate((a,b) => a.With(b));
            var reference = Bounds(original);
            var common = reference.With(Bounds(candidate));
            Require(common.Extent > 1e-16f, "mesh-distance");
            progress?.Report(0);
            var a = SurfaceDistance.Measure(original, candidate, common, maxFacesPerDirection, ct);
            progress?.Report(50);
            var b = SurfaceDistance.Measure(candidate, original, common, maxFacesPerDirection, ct);
            progress?.Report(100);
            return new SurfaceDeviation(a,b,reference.Extent);
        }, ct);
}

internal sealed class SurfaceDistance
{
    readonly record struct Face(int Part, int At, Vector3 Center);
    readonly record struct Node(MeshBounds Bounds, int Left, int Right, int First, int Count);
    readonly Face[] faces;
    readonly List<Node> nodes;
    readonly MeshAsset target;
    readonly Vector3 origin;
    readonly float scale;
    readonly CancellationToken ct;
    long remaining = 160_000_000;

    SurfaceDistance(MeshAsset target, MeshBounds common, CancellationToken ct)
    {
        this.target = target;
        this.ct = ct;
        origin = common.Center;
        scale = 1 / common.Extent;
        faces = new Face[Count(target.TriangleCount, MaxTriangles, 1)];
        nodes = new List<Node>(faces.Length / 3 + 32);
        int n = 0;
        for (int p = 0; p < target.Parts.Length; p++)
        {
            var part = target.Parts[p];
            for (int i = 0; i < part.Indices.Length; i += 3)
            {
                if ((i & 16383) == 0) ct.ThrowIfCancellationRequested();
                var (a,b,c) = Triangle(part, i);
                if (Vector3.Cross(b-a,c-a).LengthSquared() < 1e-30f) continue;
                faces[n++] = new(p,i,(a+b+c)/3);
            }
        }
        Require(n > 0, "mesh-distance");
        Build(0,n,0);
    }

    (Vector3 A, Vector3 B, Vector3 C) Triangle(MeshPart part, int at)
    {
        var points = part.Vertices;
        var ix = part.Indices;
        return ((points[ix[at]].Position-origin)*scale, (points[ix[at+1]].Position-origin)*scale,
            (points[ix[at+2]].Position-origin)*scale);
    }

    internal static SurfaceSamples Measure(MeshAsset source, MeshAsset target, MeshBounds bounds, int cap, CancellationToken ct)
    {
        var bvh = new SurfaceDistance(target,bounds,ct);
        int total = source.TriangleCount, count = Math.Min(total, cap);
        var heat = new float[source.Parts.Length][];
        double sum = 0, max = 0;
        int used = 0, start = 0, next = 0;
        for (int p = 0; p < source.Parts.Length; p++)
        {
            ct.ThrowIfCancellationRequested();
            var part = source.Parts[p];
            var errors = heat[p] = new float[part.Triangles];
            Array.Fill(errors, -1f);
            while (next < count)
            {
                int face = (int)((long)next * total / count) - start;
                if (face >= part.Triangles) break;
                if ((next & 255) == 0) ct.ThrowIfCancellationRequested();
                next++;
                var (a,b,c) = bvh.Triangle(part, face * 3);
                if (Vector3.Cross(b-a,c-a).LengthSquared() < 1e-30f) continue;
                float da = bvh.Nearest(a), db = bvh.Nearest(b), dc = bvh.Nearest(c), dm = bvh.Nearest((a+b+c)/3);
                float d = MathF.Max(MathF.Max(da,db),MathF.Max(dc,dm));
                errors[face] = MathF.Sqrt(d) * bounds.Extent;
                sum += (double)da + db + dc + dm;
                max = Math.Max(max, d);
                used++;
            }
            start += part.Triangles;
        }
        Require(used > 0, "mesh-distance");
        return new(heat, used * 4, used, total, Math.Sqrt(max) * bounds.Extent, Math.Sqrt(sum / (used*4)) * bounds.Extent);
    }

    int Build(int first, int end, int depth)
    {
        ct.ThrowIfCancellationRequested();
        var center = faces[first].Center;
        var bounds = new MeshBounds(center,center);
        var centroids = bounds;
        for (int i = first; i < end; i++)
        {
            if ((i & 65535) == 0) ct.ThrowIfCancellationRequested();
            var f = faces[i];
            var (a,b,c) = Triangle(target.Parts[f.Part],f.At);
            bounds = bounds.With(a).With(b).With(c);
            centroids = centroids.With(f.Center);
        }
        int node = nodes.Count;
        nodes.Add(default);
        if (end-first <= 8 || depth >= 40)
        {
            nodes[node] = new(bounds,0,0,first,end-first);
            return node;
        }
        var size = centroids.Size;
        int axis = size.X > size.Y && size.X > size.Z ? 0 : size.Y > size.Z ? 1 : 2;
        float split = centroids.Center[axis];
        int pivot = first;
        for (int i = first; i < end; i++)
            if (faces[i].Center[axis] < split)
            {
                (faces[pivot], faces[i]) = (faces[i], faces[pivot]);
                pivot++;
            }
        // Even identical centroids must make progress.
        if (pivot - first < (end - first) / 16 + 1 || end - pivot < (end - first) / 16 + 1) pivot = (first + end) / 2;
        int left = Build(first, pivot, depth + 1), right = Build(pivot, end, depth + 1);
        nodes[node] = new(bounds,left,right,0,0);
        return node;
    }

    static float Bound(Vector3 p, MeshBounds box) => Vector3.DistanceSquared(p,Vector3.Clamp(p,box.Minimum,box.Maximum));

    float Nearest(Vector3 point)
    {
        float best = float.MaxValue;
        Span<int> stack = stackalloc int[48];
        int n = 1;
        stack[0] = 0;
        while (n != 0 && best > 0)
        {
            if ((--remaining & 32767) == 0) ct.ThrowIfCancellationRequested();
            Require(remaining > 0, "mesh-limit");
            var node = nodes[stack[--n]];
            if (Bound(point,node.Bounds) >= best) continue;
            if (node.Count != 0)
            {
                for (int i = node.First; i < node.First + node.Count; i++)
                {
                    var face = faces[i];
                    var (a,b,c) = Triangle(target.Parts[face.Part], face.At);
                    best = MathF.Min(best, ToTriangle(point,a,b,c));
                }
                continue;
            }
            float left = Bound(point,nodes[node.Left].Bounds), right = Bound(point,nodes[node.Right].Bounds);
            if (MathF.Max(left,right) < best) stack[n++] = left < right ? node.Right : node.Left;
            if (MathF.Min(left,right) < best) stack[n++] = left < right ? node.Left : node.Right;
        }
        return best;
    }

    static float Segment(Vector3 p, Vector3 a, Vector3 b)
    {
        var ab = b - a;
        float t = Math.Clamp(Vector3.Dot(p-a,ab) / MathF.Max(ab.LengthSquared(),1e-35f),0,1);
        return Vector3.DistanceSquared(p, a + ab*t);
    }

    static float ToTriangle(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
    {
        var normal = Vector3.Cross(b-a,c-a);
        if (Vector3.Dot(Vector3.Cross(b-a,p-a),normal) >= 0 &&
            Vector3.Dot(Vector3.Cross(c-b,p-b),normal) >= 0 &&
            Vector3.Dot(Vector3.Cross(a-c,p-c),normal) >= 0)
        {
            float height = Vector3.Dot(p-a,normal);
            return height * height / normal.LengthSquared();
        }
        return MathF.Min(Segment(p,a,b),MathF.Min(Segment(p,b,c),Segment(p,c,a)));
    }
}
