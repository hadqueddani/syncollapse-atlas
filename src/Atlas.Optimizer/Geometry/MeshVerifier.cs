using System.Numerics;
using SkiaSharp;
using static Atlas.Optimizer.Geometry.MeshLimits;

namespace Atlas.Optimizer.Geometry;

internal static class MeshVerifier
{
    const string Verify = "mesh-verify";

    internal static void CheckSource(MeshAsset asset, MeshRecipe recipe, CancellationToken ct)
    {
        if (GeometryEngine.ExportBlocker(asset,recipe) is { } reason) throw new MediaException(reason);
        foreach (var image in asset.Textures.Select(t => t.Image).Distinct())
        {
            ct.ThrowIfCancellationRequested();
            using var ms = new MemoryStream(image.Data, false);
            using var codec = SKCodec.Create(ms) ?? throw new MediaException("mesh-texture");
            var info = new SKImageInfo(image.Width, image.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var pixels = new SKBitmap();
            Require(pixels.TryAllocPixels(info), "mesh-limit");
            Require(codec.GetPixels(info,pixels.GetPixels()) == SKCodecResult.Success, "mesh-texture");
        }
    }

    internal static void RoundTrip(MeshAsset original, MeshAsset result, MeshRecipe recipe, CancellationToken ct)
    {
        bool obj = recipe.Format == GeometryFormat.Obj;
        Require(result.ReadOnlyReason == null && result.TriangleCount == original.TriangleCount &&
            result.Parts.Length == original.Parts.Length && !result.MissingTextures, Verify);
        if (!obj)
        {
            Require(result.VertexCount == original.VertexCount && result.Materials.SequenceEqual(original.Materials) &&
                original.Textures.Length == result.Textures.Length, Verify);
            for (int i = 0; i < original.Textures.Length; i++)
            {
                ct.ThrowIfCancellationRequested();
                var a = original.Textures[i];
                var b = result.Textures[i];
                Require(a with { Image = b.Image } == b && a.Image.Data.AsSpan().SequenceEqual(b.Image.Data), Verify);
            }
        }
        for (int p = 0; p < original.Parts.Length; p++)
        {
            ct.ThrowIfCancellationRequested();
            var a = original.Parts[p];
            var b = result.Parts[p];
            Require(a.Channels == b.Channels && a.Indices.Length == b.Indices.Length, Verify);
            if (obj)
            {
                Require((a.Material == -1) == (b.Material == -1), Verify);
                if (a.Material >= 0)
                {
                    var m = original.Materials[a.Material];
                    var mapped = result.Materials[b.Material];
                    Require(Vector4.DistanceSquared(m.Color, mapped.Color) < 1e-9f && (m.Albedo == null) == (mapped.Albedo == null), Verify);
                    if (m.Albedo != null)
                        Require(original.Textures[m.Albedo.Texture].Image.Data.AsSpan().SequenceEqual(
                            result.Textures[mapped.Albedo!.Texture].Image.Data), Verify);
                }
            }
            else
            {
                Require(a.Material == b.Material && a.Vertices.Length == b.Vertices.Length &&
                    a.Indices.AsSpan().SequenceEqual(b.Indices), Verify);
            }
            int count = obj ? a.Indices.Length : a.Vertices.Length;
            for (int i = 0; i < count; i++)
            {
                if ((i & 16383) == 0) ct.ThrowIfCancellationRequested();
                ref readonly var x = ref a.Vertices[obj ? a.Indices[i] : i];
                ref readonly var y = ref b.Vertices[obj ? b.Indices[i] : i];
                Require(x.Position == y.Position, Verify);
                if (a.Has(MeshChannels.Normal)) Require(Vector3.DistanceSquared(x.Normal, y.Normal) <= 2e-7f, Verify);
                if (a.Has(MeshChannels.Tangent)) Require(Vector4.DistanceSquared(x.Tangent, y.Tangent) <= 2e-7f, Verify);
                if (a.Has(MeshChannels.Color))
                    Require(Vector4.DistanceSquared(x.Color,y.Color) <= (recipe.Quantize ? 1.6e-5f : 1e-10f), Verify);
                for (int j = 0; j < 4; j++)
                    if (a.Has((MeshChannels)(4 << j)))
                        Require(Vector2.DistanceSquared(x.Uv(j),y.Uv(j)) <= (recipe.Quantize ? 2e-10f : 1e-10f), Verify);
            }
        }
    }
}

public sealed partial class GeometryEngine
{
    public static string? ExportBlocker(MeshAsset asset, MeshRecipe recipe)
    {
        if (asset.ReadOnlyReason is { } reason) return reason;
        if (asset.MissingTextures || asset.Features.MissingLibraries != 0) return "mesh-texture";
        foreach (var part in asset.Parts)
        {
            if (part.Material >= 0)
                foreach (var map in asset.Materials[part.Material].Maps)
                    if (!part.Has((MeshChannels)(4 << map.Coordinates))) return "mesh-unbound";
            // OBJ cannot represent extra UV channels or tangent frames. An explicit GLB choice is required.
            if (recipe.Format == GeometryFormat.Obj)
                if (part.Has(MeshChannels.Tangent | MeshChannels.Uv1 | MeshChannels.Uv2 | MeshChannels.Uv3)) return "mesh-obj";
        }
        if (recipe.Format == GeometryFormat.Obj)
        {
            if (!asset.Materials.All(m => m.Normal == null && m.MetalRough == null && m.Occlusion == null && m.Emissive == null
                && m.Emission == Vector3.Zero && !m.Unlit && m.Alpha != MeshAlpha.Mask && !m.DoubleSided)) return "mesh-obj";
            if (!asset.Textures.All(t => t.WrapS == 10497 && t.WrapT == 10497)) return "mesh-obj";
        }
        return null;
    }
}
