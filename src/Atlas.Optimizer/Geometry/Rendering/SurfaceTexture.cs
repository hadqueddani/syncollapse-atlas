using System.Numerics;
using System.Runtime.InteropServices;
using SkiaSharp;
using static Atlas.Optimizer.Geometry.MeshLimits;

namespace Atlas.Optimizer.Geometry;

/// <summary>Decoded, bounded base-color texture for the software studio preview.</summary>
internal sealed class SurfaceTexture(byte[] bgra, int width, int height)
{
    internal int Bytes => bgra.Length;
    internal static SurfaceTexture? Decode(MeshImage image, int budget)
    {
        if (!image.Present || budget <= 0) return null;
        var (w,h) = NativeImages.Fit(image.Width,image.Height,1536);
        if (w * h * 4 > budget) return null;
        using var ms = new MemoryStream(image.Data, false);
        using var codec = SKCodec.Create(ms);
        if (codec == null) return null;
        var size = codec.GetScaledDimensions(Math.Min(1, 1536f / Math.Max(image.Width,image.Height)));
        Require((long)size.Width * size.Height <= 67108864, "mesh-limit");
        var info = new SKImageInfo(size.Width,size.Height,SKColorType.Bgra8888,SKAlphaType.Unpremul);
        using var raw = new SKBitmap();
        if (!raw.TryAllocPixels(info) || codec.GetPixels(info,raw.GetPixels()) != SKCodecResult.Success) return null;
        using var resized = raw.Width == w && raw.Height == h ? null :
            raw.Resize(new SKSizeI(w,h),new SKSamplingOptions(SKFilterMode.Linear));
        var source = resized ?? raw;
        if (source.Width != w || source.Height != h) return null;
        var pixels = new byte[w*h*4];
        for (int y = 0; y < h; y++) Marshal.Copy(source.GetPixels()+source.RowBytes*y,pixels,w*4*y,w*4);
        return new(pixels,w,h);
    }

    static float Wrap(float value, int mode)
    {
        if (mode == 33071) return Math.Clamp(value,0,1);
        if (mode == 33648) return 1 - MathF.Abs(value - MathF.Floor(value * .5f) * 2 - 1);
        return value - MathF.Floor(value);
    }

    Vector4 Pixel(int x, int y)
    {
        int at = 4 * (x + y*width);
        return new Vector4(bgra[at+2],bgra[at+1],bgra[at],bgra[at+3]) * (1f/255f);
    }

    internal Vector4 Sample(Vector2 uv, MeshTexture sampler)
    {
        var u = Wrap(uv.X,sampler.WrapS) * width - .5f;
        var v = Wrap(uv.Y,sampler.WrapT) * height - .5f;
        static int Point(int p, int size, int mode) => mode == 10497
            ? p < 0 ? size-1 : p >= size ? 0 : p : Math.Clamp(p,0,size-1);
        int x = (int)MathF.Floor(u), y = (int)MathF.Floor(v);
        if (sampler.MagFilter == 9728) return Pixel(Point((int)(u+.5f),width,sampler.WrapS),Point((int)(v+.5f),height,sampler.WrapT));
        int x0 = Point(x,width,sampler.WrapS), x1 = Point(x+1,width,sampler.WrapS);
        int y0 = Point(y,height,sampler.WrapT), y1 = Point(y+1,height,sampler.WrapT);
        return Vector4.Lerp(Vector4.Lerp(Pixel(x0,y0),Pixel(x1,y0),u-x),
            Vector4.Lerp(Pixel(x0,y1),Pixel(x1,y1),u-x),v-y);
    }
}

internal sealed class TextureCache
{
    readonly Dictionary<MeshImage,SurfaceTexture?> textures = [];
    int remaining = 32 * MiB;
    MeshAsset? current, other;

    internal void Begin(MeshView view)
    {
        if (!ReferenceEquals(view.Original,current) || !ReferenceEquals(view.Candidate,other))
        {
            textures.Clear();
            remaining = 32 * MiB;
        }
        current = view.Original;
        other = view.Candidate;
    }
    internal SurfaceTexture? Load(MeshImage image)
    {
        if (textures.TryGetValue(image, out var t)) return t;
        t = SurfaceTexture.Decode(image,remaining);
        if (t != null) remaining -= t.Bytes;
        return textures[image] = t;
    }
}
