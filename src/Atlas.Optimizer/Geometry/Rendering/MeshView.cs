using System.Buffers;
using System.Numerics;
using System.Runtime.InteropServices;
using static Atlas.Optimizer.Geometry.MeshLimits;

namespace Atlas.Optimizer.Geometry;

public enum MeshMode { Shaded, Wireframe, ShadedWire, Normals, Uv, VertexColors, MaterialIds, Backfaces, GeometricError }
public enum MeshCompare { Original, Candidate, SideBySide, Overlay, Wireframes, Silhouettes }
public enum MeshBackdrop { Theme, Carbon, Slate, White }
public enum CameraView { Home, Front, Side, Top }

public readonly record struct MeshCamera(Vector3 Center, float Height, float Yaw, float Pitch, bool Orthographic = false)
{
    const float TanHalfFov = .363970234f; // 40 degrees vertical.
    public float Distance => Height / (2 * TanHalfFov);
    public float ScreenHeight(float size) => size / Height;
    public Vector3 Out => new(MathF.Sin(Yaw)*MathF.Cos(Pitch), MathF.Sin(Pitch), MathF.Cos(Yaw)*MathF.Cos(Pitch));
    public Vector3 Right => new(MathF.Cos(Yaw),0,-MathF.Sin(Yaw));
    public Vector3 Up => Vector3.Cross(Out, Right);

    public MeshCamera Look(CameraView view) => view switch
    {
        CameraView.Front => this with { Yaw = 0, Pitch = 0 },
        CameraView.Side => this with { Yaw = MathF.PI/2, Pitch = 0 },
        CameraView.Top => this with { Yaw = 0, Pitch = MathF.PI/2 },
        _ => this with { Yaw = .56f, Pitch = .32f }
    };
    public static MeshCamera Fit(MeshBounds bounds, float aspect = 1)
        => new MeshCamera(bounds.Center, Math.Max(bounds.Radius * 2.36f, 1e-6f)/Math.Clamp(aspect,.1f,1),0,0).Look(CameraView.Home);
    public MeshCamera Orbit(float dx, float dy) => this with
    {
        Yaw = (Yaw - dx) % MathF.Tau,
        Pitch = Math.Clamp(Pitch + dy, -MathF.PI/2, MathF.PI/2)
    };
    public MeshCamera Slide(float dx, float dy) => this with { Center = Center + Height * (Up*dy - Right*dx) };
    public MeshCamera Zoom(float multiplier) => this with { Height = Math.Clamp(Height * multiplier,1e-10f,1e15f) };
    public MeshCamera AtDistance(float distance) => this with { Height = Math.Clamp(2 * distance * TanHalfFov,1e-10f,1e15f) };
}

public sealed record MeshView(MeshAsset Original, MeshBounds Bounds, MeshCamera Camera,
    MeshAsset? Candidate = null, MeshMode Mode = MeshMode.Shaded, MeshCompare Compare = MeshCompare.Original,
    MeshBackdrop Backdrop = MeshBackdrop.Theme, bool Light = false, bool Grid = true, bool Textures = true,
    int Part = -1, bool Isolate = false, int UvChannel = 0, SurfaceDeviation? Deviation = null,
    float Illumination = 1, float GridStep = 0, bool Culled = false, bool Moving = false);

public sealed record MeshHit(bool Candidate, int Part, int Triangle, Vector3 Point);

/// <summary>One frame plus a matching, depth-tested pick buffer. Dispose once superseded.</summary>
public sealed class MeshPicture : IDisposable
{
    readonly byte[] pixels;
    readonly MeshView view;
    bool disposed;
    public int Width { get; }
    public int Height { get; }
    public Frame Frame => !disposed ? new(pixels,Width,Height) : throw new ObjectDisposedException(nameof(MeshPicture));
    internal readonly int[] Id;
    internal readonly float[] Depth;
    internal Span<uint> Colors => MemoryMarshal.Cast<byte,uint>(pixels.AsSpan(0,Width*Height*4));
    public double Milliseconds { get; internal set; }
    public bool TextureLimit { get; internal set; }
    public MeshView View => view;

    internal MeshPicture(MeshView view, int width, int height, uint background)
    {
        Require(width is >= 2 and <= 4096 && height is >= 2 and <= 4096 && width * height <= 4194304, "mesh-limit");
        this.view = view;
        Width = width; Height = height;
        int count = width * height;
        pixels = ArrayPool<byte>.Shared.Rent(count * 4);
        Id = ArrayPool<int>.Shared.Rent(count);
        Depth = ArrayPool<float>.Shared.Rent(count);
        Array.Clear(Id,0,count);
        Array.Fill(Depth, float.PositiveInfinity,0,count);
        Colors.Fill(background);
    }

    public float? DepthAt(int x, int y) =>
        !disposed && (uint)x < (uint)Width && (uint)y < (uint)Height && Id[y*Width+x] != 0 ? Depth[y*Width+x] : null;

    public MeshHit? Pick(int x, int y)
    {
        if (disposed || (uint)x >= (uint)Width || (uint)y >= (uint)Height) return null;
        int at = y*Width+x;
        int id = Id[at];
        if (id == 0) return null;
        bool candidate = id < 0;
        var asset = candidate ? view.Candidate! : view.Original;
        int face = Math.Abs(id)-1, p = 0;
        while (p < asset.Parts.Length && face >= asset.Parts[p].Triangles) face -= asset.Parts[p++].Triangles;
        if (p == asset.Parts.Length) return null;
        var camera = view.Camera;
        float distance = Depth[at];
        var (offset, width) = Panel(candidate);
        float scale = camera.Height / Height * (camera.Orthographic ? 1 : distance / camera.Distance);
        var point = camera.Center + camera.Out * (camera.Distance-distance)
            + camera.Right * ((x+.5f-offset-width*.5f)*scale) - camera.Up * ((y+.5f-Height*.5f)*scale);
        return new(candidate,p,face,point);
    }

    internal (int Offset, int Width) Panel(bool candidate)
    {
        if (view.Compare != MeshCompare.SideBySide || view.Candidate == null) return (0,Width);
        int half = Width / 2;
        return candidate ? (half, Width-half) : (0,half);
    }

    public Vector2? Project(Vector3 point, bool candidate = false)
    {
        var camera = view.Camera;
        var relative = point - camera.Center;
        float distance = camera.Distance - Vector3.Dot(relative, camera.Out);
        if (!camera.Orthographic && distance < camera.Height * .001f) return null;
        var (offset,width) = Panel(candidate);
        float scale = Height / camera.Height * (camera.Orthographic ? 1 : camera.Distance/distance);
        return new(offset+width*.5f+Vector3.Dot(relative,camera.Right)*scale,Height*.5f-Vector3.Dot(relative,camera.Up)*scale);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        ArrayPool<byte>.Shared.Return(pixels);
        ArrayPool<int>.Shared.Return(Id);
        ArrayPool<float>.Shared.Return(Depth);
    }
}
