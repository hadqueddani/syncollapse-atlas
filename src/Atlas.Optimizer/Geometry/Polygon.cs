using System.Numerics;
using static Atlas.Optimizer.Geometry.MeshLimits;

namespace Atlas.Optimizer.Geometry;

/// <summary>Ear clipping of simple polygons after projection onto the dominant plane.
/// A per-scene work limit prevents adversarial polygons from exhausting the UI worker.</summary>
internal sealed class Polygon(CancellationToken ct)
{
    long remaining = 120_000_000;
    readonly List<int> active = [];
    Vector2[] points = [];

    internal void Append(ReadOnlySpan<int> face, IReadOnlyList<MeshVertex> vertices, List<int> output)
    {
        int n = Count(face.Length, 4096, 3);
        Count(output.Count + (n - 2) * 3, MaxTriangles * 3);
        foreach (int i in face) Require((uint)i < (uint)vertices.Count, "mesh-index");
        if (n == 3) { output.Add(face[0]); output.Add(face[1]); output.Add(face[2]); return; }
        Vector3 normal = Vector3.Zero, origin = vertices[face[0]].Position;
        for (int i = 1; i < n - 1; i++) normal += Vector3.Cross(vertices[face[i]].Position - origin, vertices[face[i + 1]].Position - origin);
        var abs = Vector3.Abs(normal);
        var axis = abs.X > abs.Y && abs.X > abs.Z ? 0 : abs.Y > abs.Z ? 1 : 2;
        Require(float.IsFinite(normal[axis]) && normal[axis] != 0, "mesh-polygon");
        int sign = Math.Sign(normal[axis]);
        if (points.Length < n) points = new Vector2[n];
        active.Clear();
        for (int i = 0; i < n; i++)
        {
            var p = vertices[face[i]].Position - origin;
            points[i] = new(p[(axis + 1) % 3], p[(axis + 2) % 3]);
            active.Add(i);
        }
        double Turn(int a, int b, int c)
        {
            var u = points[b] - points[a];
            var v = points[c] - points[a];
            return sign * ((double)u.X * v.Y - (double)u.Y * v.X);
        }
        while (active.Count > 3)
        {
            ct.ThrowIfCancellationRequested();
            bool found = false;
            int length = active.Count;
            for (int i = 0; i < length; i++)
            {
                Require((remaining -= length) >= 0, "mesh-limit");
                int a = active[(i + length - 1) % length], b = active[i], c = active[(i + 1) % length];
                if (Turn(a,b,c) <= 0) continue;
                bool inside = false;
                foreach (int j in active)
                    if (j != a && j != b && j != c && Turn(a,b,j) >= 0 && Turn(b,c,j) >= 0 && Turn(c,a,j) >= 0)
                    { inside = true; break; }
                if (inside) continue;
                output.Add(face[a]); output.Add(face[b]); output.Add(face[c]);
                active.RemoveAt(i);
                found = true;
                break;
            }
            Require(found, "mesh-polygon");
        }
        foreach (int i in active) output.Add(face[i]);
    }
}
