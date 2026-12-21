using System.Numerics;
using static Atlas.Optimizer.Geometry.MeshLimits;

namespace Atlas.Optimizer.Geometry;

internal static class MeshTransform
{
    public static MeshPart Bake(MeshPart part, Matrix4x4 transform, CancellationToken ct)
    {
        if (transform == Matrix4x4.Identity) return part;
        Require(transform.M14 == 0 && transform.M24 == 0 && transform.M34 == 0 && transform.M44 == 1);
        var determinant = transform.GetDeterminant();
        Require(float.IsFinite(determinant));
        bool singular = !Matrix4x4.Invert(transform, out var inverse);
        var normalMatrix = Matrix4x4.Transpose(inverse);
        static Vector3 Unit(Vector3 v) => v.LengthSquared() > 1e-30f ? Vector3.Normalize(v) : Vector3.Zero;
        for (int i = 0; i < part.Vertices.Length; i++)
        {
            if ((i & 16383) == 0) ct.ThrowIfCancellationRequested();
            ref var vertex = ref part.Vertices[i];
            vertex.Position = Vector3.Transform(vertex.Position, transform);
            if (part.Has(MeshChannels.Normal))
                vertex.Normal = singular ? Vector3.Zero : Unit(Vector3.TransformNormal(vertex.Normal, normalMatrix));
            if (part.Has(MeshChannels.Tangent))
            {
                var t = vertex.Tangent;
                var direction = Vector3.TransformNormal(new(t.X, t.Y, t.Z), transform);
                direction -= Vector3.Dot(vertex.Normal, direction) * vertex.Normal;
                vertex.Tangent = new(Unit(direction), determinant < 0 ? -t.W : t.W);
            }
        }
        if (determinant < 0)
        {
            var indices = part.Indices;
            for (int i = 0; i + 2 < indices.Length; i += 3) (indices[i + 1], indices[i + 2]) = (indices[i + 2], indices[i + 1]);
        }
        return part with { Transform = singular ? TransformState.Singular :
            determinant < 0 ? TransformState.Reflected : TransformState.Regular };
    }
}
