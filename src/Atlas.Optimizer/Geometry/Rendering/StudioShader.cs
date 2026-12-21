using System.Numerics;

namespace Atlas.Optimizer.Geometry;

internal sealed class StudioShader
{
    readonly MeshMode mode;
    readonly bool normals, color, uv, selected, dimmed;
    readonly int uvChannel;
    readonly MeshMaterial m;
    readonly Vector3 eye, key, rim, half;
    readonly float intensity;
    readonly Vector3 id;
    readonly SurfaceTexture? texture;
    readonly MeshTexture? sampler;
    readonly float peak;
    readonly bool light;
    internal readonly float[]? Errors;
    internal readonly float LineWidth;

    public StudioShader(MeshPicture picture, MeshAsset model, int index, bool candidate, TextureCache cache)
    {
        var view = picture.View;
        var part = model.Parts[index];
        mode = view.Compare == MeshCompare.Wireframes ? MeshMode.Wireframe : view.Mode;
        m = part.Material >= 0 ? model.Materials[part.Material] : Default;
        id = Palette[(int)((uint)(part.Material < 0 ? index : part.Material) % Palette.Length)];
        light = view.Backdrop == MeshBackdrop.White || view.Backdrop == MeshBackdrop.Theme && view.Light;
        selected = view.Part == index && view.Compare != MeshCompare.Silhouettes;
        dimmed = view.Part >= 0 && !selected && !view.Isolate;
        normals = part.Has(MeshChannels.Normal);
        color = part.Has(MeshChannels.Color);
        uvChannel = Math.Clamp(view.UvChannel,0,3);
        uv = part.Has((MeshChannels)(4 << uvChannel));
        eye = view.Camera.Out;
        key = Vector3.Normalize(eye*.82f + view.Camera.Up*.9f - view.Camera.Right*.65f);
        half = Vector3.Normalize(key + eye);
        rim = Vector3.Normalize(view.Camera.Right*.9f + view.Camera.Up*.7f - eye*.5f);
        intensity = Math.Clamp(view.Illumination, .15f, 3);
        if (view.Textures && m.Albedo is { } map && part.Has((MeshChannels)(4 << map.Coordinates))
            && mode is MeshMode.Shaded or MeshMode.ShadedWire)
        {
            sampler = model.Textures[map.Texture];
            texture = cache.Load(sampler.Image);
            if (texture == null) picture.TextureLimit = true;
        }
        if (view.Deviation != null)
        {
            var errors = candidate ? view.Deviation.Candidate : view.Deviation.Original;
            if (errors.FaceError.Length > index && errors.FaceError[index].Length == part.Triangles)
                Errors = errors.FaceError[index];
            peak = MathF.Max((float)view.Deviation.Peak, view.Bounds.Extent * 1e-6f);
        }
        LineWidth = mode == MeshMode.Wireframe ? .83f : mode == MeshMode.ShadedWire ? .64f : 0;
    }

    static readonly MeshMaterial Default = new("",new(.48f,.55f,.63f,1),.08f,.56f);
    static readonly Vector3 Blue = new(.26f,.63f,1f);
    static readonly Vector3[] Palette =
    [
        new(.36f,.65f,.96f), new(.80f,.76f,.53f), new(.32f,.78f,.7f), new(.68f,.53f,.94f),
        new(.97f,.62f,.53f), new(.55f,.75f,.94f), new(.79f,.51f,.70f), new(.50f,.82f,.5f)
    ];

    internal static uint Pack(Vector3 rgb, float alpha = 1)
    {
        var p = Vector3.Clamp(rgb, Vector3.Zero, Vector3.One) * 255f + new Vector3(.5f);
        return ((uint)(Math.Clamp(alpha,0,1)*255+.5f) << 24) | ((uint)p.X << 16) | ((uint)p.Y << 8) | (uint)p.Z;
    }
    internal static Vector3 Unpack(uint color) => new Vector3((color >> 16) & 255, (color >> 8) & 255, color & 255)/255;
    static Vector3 Rgb(Vector4 value) => new(value.X,value.Y,value.Z);
    static float Fraction(float x) => x-MathF.Floor(x);

    internal uint Paint(in MeshVertex a, in MeshVertex b, in MeshVertex c, Vector3 w, Vector3 face, bool front,
        float line, int triangle)
    {
        float x = w.X, y = w.Y, z = w.Z;
        Vector3 ink = light ? new(.11f,.16f,.23f) : new(.75f,.84f,.94f);
        if (mode == MeshMode.Wireframe)
            return Pack(Vector3.Lerp(light ? new(.87f,.9f,.94f) : new(.086f,.114f,.15f), selected ? Blue : ink,line));
        var n = face;
        if (normals)
        {
            var normal = x * a.Normal + y * b.Normal + z * c.Normal;
            if (normal.LengthSquared() > 1e-12f) n = Vector3.Normalize(normal);
        }
        const uint absent = 0xff59616b;
        if (mode == MeshMode.Normals) return normals ? Pack(n * .5f + new Vector3(.5f)) : absent;
        if (mode == MeshMode.Backfaces) return Pack(front ? new(.3f,.64f,.97f) : new(.95f,.38f,.24f));
        if (mode == MeshMode.MaterialIds) return Pack(id*(.67f+.33f*MathF.Abs(Vector3.Dot(n,eye))));
        if (mode == MeshMode.GeometricError)
        {
            if (Errors == null || Errors[triangle] < 0) return absent;
            float amount = Math.Clamp(Errors[triangle]/MathF.Max(peak,1e-15f),0,1);
            return Pack(amount < .5f ? Vector3.Lerp(new(.09f,.27f,.52f),new(.27f,.8f,.93f),2*amount)
                : Vector3.Lerp(new(.27f,.8f,.93f),new(1,.43f,.15f),2*amount-1));
        }
        if (mode == MeshMode.Uv)
        {
            if (!uv) return absent;
            var uvw = a.Uv(uvChannel)*x + b.Uv(uvChannel)*y + c.Uv(uvChannel)*z;
            float u = Fraction(uvw.X), v = Fraction(uvw.Y);
            float check = (((int)(u*12)+(int)(v*12)) & 1) == 0 ? .68f : 1;
            return Pack(new Vector3(.1f+.9f*u,.12f+.84f*v,.64f) * check);
        }
        var vertex = color ? a.Color*x + b.Color*y + c.Color*z : Vector4.One;
        if (mode == MeshMode.VertexColors) return color ? Pack(Vector3.SquareRoot(Vector3.Max(Rgb(vertex),Vector3.Zero))) : absent;
        var baseColor = m.Color * vertex;
        if (texture != null)
        {
            int set = m.Albedo!.Coordinates;
            var sample = texture.Sample(a.Uv(set)*x+b.Uv(set)*y+c.Uv(set)*z,sampler!);
            baseColor *= new Vector4(sample.X*sample.X,sample.Y*sample.Y,sample.Z*sample.Z,sample.W);
        }
        if (m.Alpha == MeshAlpha.Mask && baseColor.W < m.Cutoff) return 0;
        var albedo = Vector3.Max(Rgb(baseColor),Vector3.Zero);
        if (!front) n = -n;
        float cosine = MathF.Max(0,Vector3.Dot(n,key)), edge = MathF.Max(0,Vector3.Dot(n,rim));
        float highlight = MathF.Max(0,Vector3.Dot(n,half));
        float spec = highlight*highlight;
        spec *= spec;
        spec *= spec;
        float gloss = 1-m.Roughness;
        spec *= (.6f + .4f * spec * spec * (gloss+.2f)) * (.035f + .12f*gloss + .2f*m.Metal);
        var shading = .24f + .07f*n.Y + cosine*.73f + edge*edge*.46f;
        var rgb = m.Unlit ? albedo : (albedo*shading+new Vector3(spec))*intensity + m.Emission;
        rgb = Vector3.SquareRoot(Vector3.Max(rgb,Vector3.Zero));
        if (selected) rgb = Vector3.Lerp(rgb, Blue,.19f);
        if (dimmed) rgb *= .58f;
        if (line > 0) rgb = Vector3.Lerp(rgb, selected ? Blue : new(.07f,.13f,.20f),line*.88f);
        return Pack(rgb,m.Alpha == MeshAlpha.Blend ? baseColor.W : 1);
    }
}
