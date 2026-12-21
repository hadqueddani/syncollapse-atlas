using System.Buffers;
using System.Numerics;
using static Atlas.Optimizer.Geometry.MeshLimits;
using static Atlas.Optimizer.Geometry.StudioShader;

namespace Atlas.Optimizer.Geometry;

internal sealed partial class MeshRaster
{
    readonly MeshPicture picture;
    readonly MeshView view;
    readonly MeshAsset model;
    readonly MeshCamera camera;
    readonly bool candidate, ortho;
    readonly Vector3 right, up, axis;
    readonly int offset, width, height, pitch;
    readonly float distance, scale, near;
    readonly TextureCache cache;
    readonly CancellationToken ct;
    long pixels = 250_000_000;

    internal MeshRaster(MeshPicture picture, bool candidate, TextureCache cache, CancellationToken ct)
    {
        this.picture = picture;
        this.candidate = candidate;
        this.cache = cache;
        this.ct = ct;
        view = picture.View;
        model = candidate ? view.Candidate! : view.Original;
        (offset,width) = picture.Panel(candidate);
        height = picture.Height;
        pitch = picture.Width;
        camera = view.Camera;
        right = camera.Right;
        up = camera.Up;
        axis = camera.Out;
        ortho = camera.Orthographic;
        distance = camera.Distance;
        scale = height/camera.Height;
        near = camera.Height*.001f;
    }

    Vector3 Coordinates(Vector3 world)
    {
        var delta = world - camera.Center;
        return new(Vector3.Dot(delta,right),Vector3.Dot(delta,up),distance-Vector3.Dot(delta,axis));
    }
    Vector3 Project(Vector3 p)
    {
        var k = ortho ? scale : scale * distance / p.Z;
        return new(offset + width*.5f + k*p.X,height*.5f - k*p.Y,p.Z);
    }

    internal void Draw()
    {
        if (view.Culled) return;
        // Opaque geometry establishes depth before blended materials.
        for (int pass = 0; pass < 2; pass++)
        {
            int faceBase = 0;
            for (int i = 0; i < model.Parts.Length; i++)
            {
                ct.ThrowIfCancellationRequested();
                var part = model.Parts[i];
                bool blend = part.Material >= 0 && model.Materials[part.Material].Alpha == MeshAlpha.Blend;
                if (blend == (pass == 1) && (!view.Isolate || view.Part < 0 || view.Part == i))
                    DrawPart(part, new StudioShader(picture,model,i,candidate,cache), faceBase);
                faceBase += part.Triangles;
            }
        }
    }

    void DrawPart(MeshPart part, StudioShader shader, int faceBase)
    {
        var points = part.Vertices;
        var indices = part.Indices;
        var transform = ArrayPool<Vector3>.Shared.Rent(points.Length);
        try
        {
            for (int i = 0; i < points.Length; i++)
            {
                if ((i & 32767) == 0) ct.ThrowIfCancellationRequested();
                transform[i] = Coordinates(points[i].Position);
            }
            int sign = candidate ? -1 : 1;
            for (int i = 0; i < part.Triangles; i++)
            {
                if ((i & 2047) == 0) ct.ThrowIfCancellationRequested();
                int a = indices[3*i], b = indices[3*i+1], c = indices[3*i+2];
                var pa = transform[a]; var pb = transform[b]; var pc = transform[c];
                int id = sign * (faceBase + i + 1);
                if (!ortho && (pa.Z < near || pb.Z < near || pc.Z < near))
                {
                    if (pa.Z >= near || pb.Z >= near || pc.Z >= near)
                        Clipped(pa,pb,pc,points[a],points[b],points[c],shader,id,i);
                    continue;
                }
                Rasterize(Project(pa),Project(pb),Project(pc),points[a],points[b],points[c],shader,id,i);
            }
        }
        finally { ArrayPool<Vector3>.Shared.Return(transform); }
    }

    readonly record struct Corner(Vector3 Location, MeshVertex Value);
    void Clipped(Vector3 a, Vector3 b, Vector3 c, in MeshVertex va, in MeshVertex vb, in MeshVertex vc,
        StudioShader shader, int id, int index)
    {
        Span<Corner> face = stackalloc Corner[] { new(a,va), new(b,vb), new(c,vc) };
        Span<Corner> clipped = stackalloc Corner[4];
        int n = 0;
        for (int i = 0; i < 3; i++)
        {
            ref readonly var v = ref face[i];
            ref readonly var w = ref face[(i+1)%3];
            bool inside = v.Location.Z >= near;
            if (inside) clipped[n++] = v;
            if (inside == (w.Location.Z >= near)) continue;
            float t = (near-v.Location.Z)/(w.Location.Z-v.Location.Z);
            var p = Vector3.Lerp(v.Location,w.Location,t);
            p.Z = near;
            clipped[n++] = new(p,new MeshVertex
            {
                Position = Vector3.Lerp(v.Value.Position,w.Value.Position,t),
                Normal = Vector3.Lerp(v.Value.Normal,w.Value.Normal,t),
                Color = Vector4.Lerp(v.Value.Color,w.Value.Color,t),
                Uv0 = Vector2.Lerp(v.Value.Uv0,w.Value.Uv0,t), Uv1 = Vector2.Lerp(v.Value.Uv1,w.Value.Uv1,t),
                Uv2 = Vector2.Lerp(v.Value.Uv2,w.Value.Uv2,t), Uv3 = Vector2.Lerp(v.Value.Uv3,w.Value.Uv3,t)
            });
        }
        for (int j = 1; j + 1 < n; j++)
            Rasterize(Project(clipped[0].Location), Project(clipped[j].Location), Project(clipped[j+1].Location),
                clipped[0].Value,clipped[j].Value,clipped[j+1].Value,shader,id,index);
    }

    void Rasterize(Vector3 a, Vector3 b, Vector3 c, in MeshVertex va, in MeshVertex vb, in MeshVertex vc,
        StudioShader shader, int id, int triangle)
    {
        var min = Vector3.Min(a,Vector3.Min(b,c));
        var max = Vector3.Max(a,Vector3.Max(b,c));
        if (min.X > offset+width || max.X < offset || min.Y > height || max.Y < 0) return;
        float area = (b.X-a.X)*(c.Y-a.Y) - (b.Y-a.Y)*(c.X-a.X);
        if (!float.IsFinite(area) || MathF.Abs(area) < .00001f) return;
        int left = (int)MathF.Max(offset, MathF.Ceiling(min.X-.5f));
        int top = (int)MathF.Max(0, MathF.Ceiling(min.Y-.5f));
        int endX = (int)MathF.Min(offset+width-1, MathF.Floor(max.X-.5f));
        int endY = (int)MathF.Min(height-1,MathF.Floor(max.Y-.5f));
        if (left > endX || top > endY) return;
        Require((pixels -= (long)(endX-left+1)*(endY-top+1)) >= 0, "mesh-draw");
        bool front = area < 0;
        var face = Vector3.Cross(vb.Position-va.Position,vc.Position-va.Position);
        float len = face.Length();
        face = len > 1e-30f && float.IsFinite(len) ? face/len : axis;
        var stepX = new Vector3(b.Y-c.Y, c.Y-a.Y, a.Y-b.Y) / area;
        var stepY = new Vector3(c.X-b.X, a.X-c.X, b.X-a.X) / area;
        var delta = stepX*(left+.5f-a.X) + Vector3.UnitX;
        var altitudes = shader.LineWidth > 0 ? Vector3.One/Vector3.SquareRoot(stepX*stepX+stepY*stepY) : default;
        var depth = new Vector3(a.Z,b.Z,c.Z);
        var inverse = ortho ? Vector3.One : Vector3.One/depth;
        var colors = picture.Colors;
        for (int y = top; y <= endY; y++)
        {
            if ((y & 127) == 0) ct.ThrowIfCancellationRequested();
            var first = delta + stepY*(y+.5f-a.Y);
            int at = y*pitch + left;
            for (int x = left; x <= endX; x++,at++)
            {
                var bary = first + stepX*(x-left);
                if (bary.X < -.000003f || bary.Y < -.000003f || bary.Z < -.000003f) continue;
                float z = ortho ? Vector3.Dot(depth,bary) : 1/Vector3.Dot(inverse,bary);
                if (!(z < picture.Depth[at])) continue;
                var weights = ortho ? bary : bary*inverse*z;
                float line = 0;
                if (shader.LineWidth > 0)
                {
                    var dist = altitudes*bary;
                    line = Math.Clamp(shader.LineWidth+.5f-MathF.Min(dist.X,MathF.Min(dist.Y,dist.Z)),0,1);
                }
                uint paint = shader.Paint(va,vb,vc,weights,face,front,line,triangle);
                if (paint == 0) continue;
                if (paint < 0xff000000)
                    paint = Pack(Vector3.Lerp(Unpack(colors[at]),Unpack(paint),(paint >> 24)/255f));
                colors[at] = paint;
                picture.Depth[at] = z;
                picture.Id[at] = id;
            }
        }
    }
}
