using System.Diagnostics;
using System.Numerics;
using static Atlas.Optimizer.Geometry.MeshLimits;
using static Atlas.Optimizer.Geometry.StudioShader;

namespace Atlas.Optimizer.Geometry;

/// <summary>A single viewport owns this renderer. Callers coalesce pointer changes and keep only the last frame.</summary>
public sealed class MeshRenderer
{
    readonly TextureCache textures = new();
    readonly SemaphoreSlim serial = new(1,1);
    static readonly SemaphoreSlim budget = new(2,2);

    public async Task<MeshPicture> RenderAsync(MeshView view, int width, int height, CancellationToken ct)
    {
        await serial.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await budget.WaitAsync(ct).ConfigureAwait(false);
            try { return await Task.Run(() => Draw(view,width,height,ct),ct).ConfigureAwait(false); }
            finally { budget.Release(); }
        }
        finally { serial.Release(); }
    }

    MeshPicture Draw(MeshView view, int width, int height, CancellationToken ct)
    {
        var timer = Stopwatch.StartNew();
        bool refine = !view.Moving && width <= 2048 && height <= 2048 && (long)width * height <= 1024 * 1024 &&
            view.Original.TriangleCount + (view.Candidate?.TriangleCount ?? 0) < 400_000;
        if (refine)
        {
            using var high = Draw(view with { Moving = true }, width*2, height*2, ct);
            var reduced = Resolve(high, view, width, height, ct);
            reduced.Milliseconds = timer.Elapsed.TotalMilliseconds;
            return reduced;
        }
        ct.ThrowIfCancellationRequested();
        Require(view.Camera.Height is > 0 and <= 1e15f && float.IsFinite(view.Camera.Center.LengthSquared())
            && float.IsFinite(view.Camera.Pitch) && float.IsFinite(view.Camera.Yaw), "mesh-settings");
        uint bg = view.Backdrop switch
        {
            MeshBackdrop.Carbon => 0xff11151bu, MeshBackdrop.Slate => 0xff39434eu, MeshBackdrop.White => 0xfff4f6f8u,
            _ => view.Light ? 0xffe8ecf1u : 0xff161b22u
        };
        textures.Begin(view);
        var result = new MeshPicture(view,width,height,bg);
        try
        {
            var mode = view.Candidate == null ? MeshCompare.Original : view.Compare;
            if (mode != MeshCompare.Candidate)
                new MeshRaster(result,false,textures,ct).Draw();
            if (mode is MeshCompare.Candidate or MeshCompare.SideBySide)
                new MeshRaster(result,true,textures,ct).Draw();
            if (mode is MeshCompare.Wireframes or MeshCompare.Overlay or MeshCompare.Silhouettes)
            {
                using var second = new MeshPicture(view,width,height,bg);
                new MeshRaster(second,true,textures,ct).Draw();
                Combine(result,second,mode,ct);
                result.TextureLimit |= second.TextureLimit;
            }
            if (view.Grid)
            {
                new MeshRaster(result,mode == MeshCompare.Candidate,textures,ct).Ground(bg);
                if (mode == MeshCompare.SideBySide) new MeshRaster(result,true,textures,ct).Ground(bg);
            }
            if (mode == MeshCompare.SideBySide)
            {
                var colors = result.Colors;
                for (int i = 0; i < height; i++)
                    colors[i*width + width/2] = view.Light ? 0xffaab5c3u : 0xff495665u;
            }
            result.Milliseconds = timer.Elapsed.TotalMilliseconds;
            return result;
        }
        catch { result.Dispose(); throw; }
    }

    static MeshPicture Resolve(MeshPicture high, MeshView view, int width, int height, CancellationToken ct)
    {
        var picture = new MeshPicture(view,width,height,0) { TextureLimit = high.TextureLimit };
        try
        {
            var bgra = picture.Frame.Bgra;
            var pixels = high.Frame.Bgra;
            for (int y = 0; y < height; y++)
            {
                if ((y & 31) == 0) ct.ThrowIfCancellationRequested();
                for (int x = 0; x < width; x++)
                {
                    int dst = y*width+x, src = y*2*high.Width+x*2;
                    int sample = high.Id[src] != 0 ? src : high.Id[src+1] != 0 ? src+1 :
                        high.Id[src+high.Width] != 0 ? src+high.Width : src+high.Width+1;
                    picture.Id[dst] = high.Id[sample];
                    picture.Depth[dst] = high.Depth[sample];
                    int i = 4*src, j = 4*(src+high.Width);
                    for (int k = 0; k < 4; k++, i++, j++)
                        bgra[4*dst+k] = (byte)((pixels[i]+pixels[i+4]+pixels[j]+pixels[j+4]+2)/4);
                }
            }
            return picture;
        }
        catch { picture.Dispose(); throw; }
    }

    static void Combine(MeshPicture a, MeshPicture b, MeshCompare mode, CancellationToken ct)
    {
        var first = a.Colors;
        var second = b.Colors;
        bool light = a.View.Backdrop == MeshBackdrop.White || a.View.Backdrop == MeshBackdrop.Theme && a.View.Light;
        Vector3 blue = new(.25f,.62f,1);
        for (int i = 0; i < first.Length; i++)
        {
            if ((i & 65535) == 0) ct.ThrowIfCancellationRequested();
            bool left = a.Id[i] != 0, right = b.Id[i] != 0;
            if (!left && !right) continue;
            if (mode == MeshCompare.Silhouettes)
                first[i] = left && right ? (light ? 0xff8795a4u : 0xff4c5d71u)
                    : left ? (light ? 0xff1b2634u : 0xffe8edf1u) : 0xff3695ffu;
            else
            {
                var oldColor = Unpack(first[i]);
                var newColor = Unpack(second[i]);
                if (mode == MeshCompare.Overlay)
                {
                    var luminance = Vector3.Dot(oldColor,new(.2126f,.7152f,.0722f));
                    var projected = Vector3.Lerp(newColor,blue,.44f);
                    first[i] = Pack(left && right ? Vector3.Lerp(new(luminance),projected,.5f) :
                        left ? new(luminance) : projected);
                }
                else
                {
                    var value = light ? 1-newColor.Y : newColor.Y;
                    first[i] = Pack(right ? Vector3.Lerp(left ? oldColor : newColor,blue,Math.Clamp(value*1.4f,0,1)) : oldColor);
                }
            }
            if (right && (!left || b.Depth[i] < a.Depth[i]))
            {
                a.Id[i] = b.Id[i];
                a.Depth[i] = b.Depth[i];
            }
        }
    }
}

internal sealed partial class MeshRaster
{
    internal void Ground(uint background)
    {
        if (MathF.Abs(axis.Y) < .002f) return;
        float spacing = view.GridStep > 0 ? view.GridStep : MathF.Pow(10, MathF.Floor(MathF.Log10(camera.Height / 6)));
        if (view.GridStep <= 0)
        {
            if (camera.Height / spacing > 30) spacing *= 5;
            else if (camera.Height / spacing > 14) spacing *= 2;
        }
        bool light = view.Backdrop == MeshBackdrop.White || view.Backdrop == MeshBackdrop.Theme && view.Light;
        var colors = picture.Colors;
        Vector3 grid = light ? new(.51f,.59f,.68f) : new(.39f,.46f,.54f);
        var bg = Unpack(background);
        float plane = view.Bounds.Minimum.Y;
        var eye = camera.Center + axis * distance;
        for (int y = 0; y < height; y++)
        {
            if ((y & 63) == 0) ct.ThrowIfCancellationRequested();
            float t = (height*.5f-y-.5f) / scale;
            var origin = ortho ? eye + up*t : eye;
            var ray = ortho ? -axis : up*(t/distance) - axis;
            if (MathF.Abs(ray.Y) < .0001f) continue;
            float z = (plane-origin.Y)/ray.Y;
            if (!ortho && (z <= near || z > 7*distance)) continue;
            var point = origin + ray*z;
            float step = (ortho ? 1 : z/distance) / scale;
            if (step*3 > spacing) continue;
            var dx = right*step;
            var dy = (ray * (up.Y/ray.Y) - up)*step;
            float pixelX = MathF.Max(1e-20f,MathF.Sqrt(dx.X*dx.X + dy.X*dy.X));
            float pixelZ = MathF.Max(1e-20f,MathF.Sqrt(dx.Z*dx.Z + dy.Z*dy.Z));
            point -= dx*(width*.5f-.5f);
            float alpha = .26f*Math.Clamp((spacing/Math.Max(pixelX,pixelZ)-2)*.18f,0,1)*Math.Clamp(MathF.Abs(ray.Y)*5,0,1)*Math.Clamp(1 - MathF.Abs(z-distance)/(6*distance),0,1);
            int at = y*pitch + offset;
            for (int x = 0; x < width; x++,at++)
            {
                if (picture.Id[at] != 0) continue;
                var p = point + dx*x;
                float u = MathF.Round(p.X/spacing), v = MathF.Round(p.Z/spacing);
                float delta = MathF.Min(MathF.Abs(p.X-u*spacing)/pixelX,MathF.Abs(p.Z-v*spacing)/pixelZ);
                if (delta > 1.15f) continue;
                float line = MathF.Min(MathF.Abs(p.X),MathF.Abs(p.Z)) < step ? 1.1f : .64f;
                colors[at] = Pack(Vector3.Lerp(bg,grid,alpha*Math.Clamp(line+.48f-delta,0,1)));
            }
        }
    }
}
