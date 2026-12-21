using System.Numerics;
using System.Runtime.InteropServices;

namespace Atlas.Optimizer.Geometry;

[Flags]
public enum MeshChannels
{
    None = 0, Normal = 1, Tangent = 2, Uv0 = 4, Uv1 = 8, Uv2 = 16, Uv3 = 32, Color = 64
}

public enum TransformState { Regular, Reflected, Singular }

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct MeshVertex : IEquatable<MeshVertex>
{
    public Vector3 Position;
    public Vector3 Normal;
    public Vector4 Tangent;
    public Vector2 Uv0, Uv1, Uv2, Uv3;
    public Vector4 Color;

    public readonly bool Equals(MeshVertex other) => Position == other.Position && Normal == other.Normal &&
        Tangent == other.Tangent && Uv0 == other.Uv0 && Uv1 == other.Uv1 && Uv2 == other.Uv2 && Uv3 == other.Uv3 && Color == other.Color;
    public override readonly bool Equals(object? obj) => obj is MeshVertex other && Equals(other);
    public override readonly int GetHashCode() => HashCode.Combine(Position, Normal, Tangent, Uv0, Uv1, Uv2, Uv3, Color);

    public readonly Vector2 Uv(int n) => n switch
    {
        0 => Uv0, 1 => Uv1, 2 => Uv2, 3 => Uv3, _ => throw new ArgumentOutOfRangeException(nameof(n))
    };

    public void SetUv(int n, Vector2 uv)
    {
        switch (n)
        {
            case 0: Uv0 = uv; break;
            case 1: Uv1 = uv; break;
            case 2: Uv2 = uv; break;
            case 3: Uv3 = uv; break;
            default: throw new ArgumentOutOfRangeException(nameof(n));
        }
    }
}

/// <summary>Right-handed, Y up, metres for formats with units. Texture origin is top left.
/// Parts and buffers are shared between analysis and the viewer. Never modify in place.</summary>
public sealed record MeshPart(string Name, int Material, MeshChannels Channels, MeshVertex[] Vertices,
    int[] Indices, TransformState Transform = TransformState.Regular, int SourceIndexBits = 0)
{
    public int Triangles => Indices.Length / 3;
    public bool Has(MeshChannels flag) => (Channels & flag) != 0;
    public int UvCount => BitOperations.PopCount((uint)Channels & 60);
    public int IndexBits => Vertices.Length <= 65535 ? 16 : 32;
    public int Stride => 12 + (Has(MeshChannels.Normal) ? 12 : 0) + (Has(MeshChannels.Tangent) ? 16 : 0)
        + UvCount * 8 + (Has(MeshChannels.Color) ? 16 : 0);
    public long BufferBytes => (long)Vertices.Length * Stride + Indices.Length * (IndexBits / 8);
}

public enum MeshAlpha { Opaque, Mask, Blend }
public sealed record MeshMap(int Texture, int Coordinates = 0, float Strength = 1);
public sealed record MeshMaterial(string Name, Vector4 Color, float Metal = 0, float Roughness = .7f,
    MeshMap? Albedo = null, MeshMap? MetalRough = null, MeshMap? Normal = null, MeshMap? Occlusion = null,
    MeshMap? Emissive = null, Vector3 Emission = default, MeshAlpha Alpha = MeshAlpha.Opaque, float Cutoff = .5f,
    bool DoubleSided = false, bool Unlit = false)
{
    public IEnumerable<MeshMap> Maps => new[] { Albedo, MetalRough, Normal, Occlusion, Emissive }.OfType<MeshMap>();
}

public sealed record MeshImage(string Name, string Mime, byte[] Data, int Width, int Height)
{
    public bool Present => Data.Length > 0;
}
public sealed record MeshTexture(MeshImage Image, int WrapS = 10497, int WrapT = 10497, int MinFilter = 0, int MagFilter = 0);

public sealed record MeshFeatures(int Bones = 0, int Skins = 0, long Weights = 0, int Shapes = 0,
    int Animations = 0, int Curves = 0, int Warnings = 0, int SourcePoints = 0, int ExtraChannels = 0,
    bool Baked = false, bool ApproximateMaterials = false, bool OtherPrimitives = false, int MissingLibraries = 0)
{
    public bool Animated => Bones > 0 || Skins > 0 || Weights > 0 || Shapes > 0 || Animations > 0 || Curves > 0;
}

public sealed record MeshFile(string Relative, long Bytes, long Modified, string Hash);
public sealed record MeshAsset(string Path, MeshFile[] Sources, MeshPart[] Parts, MeshMaterial[] Materials,
    MeshTexture[] Textures, MeshFeatures Features)
{
    public long FileBytes => Sources.Length > 0 ? Sources[0].Bytes : 0;
    public long TotalBytes => Sources.Sum(x => x.Bytes);
    public long BufferBytes => Parts.Sum(x => x.BufferBytes);
    public int VertexCount => Parts.Sum(x => x.Vertices.Length);
    public int TriangleCount => Parts.Sum(x => x.Triangles);
    public MeshChannels Channels => Parts.Aggregate(MeshChannels.None, (mask, part) => mask | part.Channels);
    public string? ReadOnlyReason => Features.Animated ? "mesh-animated" :
        Features.ExtraChannels > 0 ? "mesh-channels" :
        Features.OtherPrimitives ? "mesh-primitives" :
        Parts.Any(x => x.Transform == TransformState.Singular) ? "mesh-transform" : null;
    public bool MissingTextures => Textures.Any(x => !x.Image.Present);
}

internal static class MeshLimits
{
    internal const int MiB = 1024 * 1024, MaxVertices = 4_000_000, MaxTriangles = 4_000_000,
        MaxParts = 16384, MaxTextures = 4096, MaxModel = 512 * MiB, MaxTexture = 64 * MiB,
        MaxTexturesBytes = 192 * MiB;
    internal static void Require(bool condition, string code = "mesh-invalid")
    {
        if (!condition) throw new MediaException(code);
    }
    internal static int Count(int value, int max, int min = 0)
    {
        Require(value >= min && value <= max, "mesh-limit");
        return value;
    }
    internal static string Label(string? value, string fallback)
    {
        if (string.IsNullOrWhiteSpace(value)) return fallback;
        return new string(value.Take(256).Where(c => !char.IsControl(c) && c is not (>= '\u202a' and <= '\u202e' or >= '\u2066' and <= '\u2069')).ToArray()).Trim();
    }

    internal static void Validate(MeshPart part, int materials, CancellationToken ct)
    {
        Count(part.Vertices.Length, MaxVertices, 1);
        Count(part.Indices.Length, MaxTriangles * 3, 3);
        Require(part.Indices.Length % 3 == 0 && part.Material >= -1 && part.Material < materials &&
            (uint)part.Channels < 128 && Enum.IsDefined(part.Transform));
        ReadOnlySpan<float> values = MemoryMarshal.Cast<MeshVertex, float>(part.Vertices);
        for (int i = 0; i < values.Length; i++)
        {
            if ((i & 0x3ffff) == 0) ct.ThrowIfCancellationRequested();
            if (!(MathF.Abs(values[i]) <= 1e12f)) throw new MediaException("mesh-invalid");
        }
        for (int i = 0; i < part.Indices.Length; i++)
        {
            if ((i & 0x3ffff) == 0) ct.ThrowIfCancellationRequested();
            if ((uint)part.Indices[i] >= (uint)part.Vertices.Length) throw new MediaException("mesh-index");
        }
    }
}
