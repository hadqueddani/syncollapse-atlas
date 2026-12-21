using System.Globalization;
using System.Numerics;
using System.Xml;
using System.Xml.Linq;
using static Atlas.Optimizer.Geometry.MeshLimits;
using X = System.Xml.Linq.XElement;

namespace Atlas.Optimizer.Geometry;

internal sealed partial class ColladaScene(MeshInputs inputs, X root)
{
    readonly Dictionary<string, X> ids = new(StringComparer.Ordinal);
    readonly XNamespace ns = root.Name.Namespace;
    readonly List<MeshMaterial> materials = [];
    readonly List<MeshTexture> textures = [];
    readonly List<MeshPart> parts = [];
    readonly Dictionary<string, int> slots = new(StringComparer.Ordinal);
    readonly HashSet<X> active = [];
    readonly Polygon polygon = new(inputs.Token);
    CancellationToken Ct => inputs.Token;
    int vertices, triangles, extras, visits, sourcePoints;
    long budget = 120_000_000;
    bool baked;

    internal static MeshAsset Read(MeshInputs inputs, byte[] bytes)
    {
        Count(bytes.Length, 96 * MiB);
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true,
            IgnoreProcessingInstructions = true, IgnoreWhitespace = true,
            MaxCharactersInDocument = 96 * MiB, MaxCharactersFromEntities = 4096
        };
        using var stream = new MemoryStream(bytes, false);
        using (var check = XmlReader.Create(stream, settings))
        {
            int n = 0;
            while (check.Read())
            {
                if ((++n & 4095) == 0) inputs.Token.ThrowIfCancellationRequested();
                Require(check.Depth <= 128 && n <= 600000 && check.AttributeCount <= 128 && check.Name.Length <= 256, "mesh-limit");
            }
        }
        stream.Position = 0;
        using var reader = XmlReader.Create(stream, settings);
        var root = X.Load(reader);
        Require(root.Name.LocalName == "COLLADA");
        return new ColladaScene(inputs, root).Scene();
    }

    static string Attr(X? x, string name, string fallback = "") => x?.Attribute(name)?.Value ?? fallback;
    static int Int(X? x, string name, int fallback = 0) => (int?)x?.Attribute(name) ?? fallback;
    static string Local(string url)
    {
        Require(url.Length > 1 && url[0] == '#', "mesh-path");
        return url[1..];
    }
    X Ref(string url) => ids.TryGetValue(Local(url), out var value) ? value : throw new MediaException("mesh-index");

    ref struct Numbers(string text)
    {
        ReadOnlySpan<char> rest = text.AsSpan();
        internal bool More => !rest.TrimStart().IsEmpty;
        ReadOnlySpan<char> Next()
        {
            rest = rest.TrimStart();
            int at = rest.IndexOfAny(" \t\n\r".AsSpan());
            if (at == -1) at = rest.Length;
            var token = rest[..Count(at, 128, 1)];
            rest = rest[at..];
            return token;
        }
        internal int Index() => int.Parse(Next(), CultureInfo.InvariantCulture);
        internal float Real() => float.Parse(Next(), NumberStyles.Float, CultureInfo.InvariantCulture);
    }

    float[] Values(X node, int n)
    {
        var tokens = new Numbers(node.Value);
        Require((budget -= n) >= 0, "mesh-limit");
        Count(n, 32_000_000, 1);
        var result = new float[n];
        for (int i = 0; i < n; i++)
        {
            if ((i & 32767) == 0) Ct.ThrowIfCancellationRequested();
            result[i] = tokens.Real();
            Require(float.IsFinite(result[i]));
        }
        Require(!tokens.More);
        return result;
    }

    MeshAsset Scene()
    {
        foreach (var entry in root.Descendants())
        {
            var id = Attr(entry, "id");
            if (id.Length > 0) Require(ids.TryAdd(id, entry));
        }
        var asset = root.Element(ns + "asset");
        float scale = (float?)asset?.Element(ns + "unit")?.Attribute("meter") ?? 1;
        Require(float.IsFinite(scale) && scale > 0);
        var orient = asset?.Element(ns + "up_axis")?.Value.Trim() switch
        {
            "Z_UP" => Matrix4x4.CreateRotationX(-MathF.PI / 2),
            "X_UP" => Matrix4x4.CreateRotationZ(MathF.PI / 2),
            null or "Y_UP" => Matrix4x4.Identity, _ => throw new MediaException("mesh-transform")
        };
        var world = Matrix4x4.CreateScale(scale) * orient;
        var instance = root.Element(ns + "scene")?.Element(ns + "instance_visual_scene");
        var visual = instance == null ? root.Descendants(ns + "visual_scene").FirstOrDefault() : Ref(Attr(instance, "url"));
        if (visual != null)
        {
            baked = true;
            foreach (var node in visual.Elements(ns + "node")) Node(node, world, 0);
        }
        else foreach (var geo in root.Descendants(ns + "geometry")) Geometry(geo, null, world, "");
        int bones = root.Descendants(ns + "node").Count(n => Attr(n, "type") == "JOINT");
        int weights = 0, morphs = 0;
        foreach (var skin in root.Descendants(ns + "vertex_weights"))
        {
            var vcount = new Numbers(skin.Element(ns + "vcount")?.Value ?? "");
            while (vcount.More) weights = checked(weights + Count(vcount.Index(), 65536));
        }
        foreach (var morph in root.Descendants(ns + "morph"))
        {
            var source = morph.Element(ns + "targets")?.Elements(ns + "input").FirstOrDefault(x => Attr(x, "semantic") == "MORPH_TARGET");
            morphs += source == null ? 1 : Count(Int(Ref(Attr(source, "source")).Descendants(ns + "accessor").FirstOrDefault(), "count", 1), 65536, 1);
        }
        int clips = root.Descendants(ns + "animation_clip").Count();
        int animations = root.Elements(ns + "library_animations").Sum(x => x.Elements(ns + "animation").Count());
        var features = new MeshFeatures(bones, root.Descendants(ns + "skin").Count(), weights, morphs,
            clips != 0 ? clips : animations, root.Descendants(ns + "channel").Count(), SourcePoints: sourcePoints,
            ExtraChannels: extras, Baked: baked || world != Matrix4x4.Identity, ApproximateMaterials: materials.Count != 0);
        return inputs.Finish(parts.ToArray(), materials.ToArray(), textures.ToArray(), features);
    }

    void Node(X node, Matrix4x4 parent, int depth)
    {
        Ct.ThrowIfCancellationRequested();
        Require(depth < 128 && ++visits <= 131072 && active.Add(node), "mesh-limit");
        var world = parent;
        foreach (var item in node.Elements())
        {
            Require(--budget > 0, "mesh-limit");
            switch (item.Name.LocalName)
            {
                case "matrix":
                    var a = Values(item, 16);
                    // COLLADA serializes rows for column-vector math. Numerics multiplies row vectors.
                    world = new Matrix4x4(a[0],a[4],a[8],a[12], a[1],a[5],a[9],a[13],
                        a[2],a[6],a[10],a[14], a[3],a[7],a[11],a[15]) * world;
                    break;
                case "translate":
                    var t = Values(item, 3);
                    world = Matrix4x4.CreateTranslation(t[0], t[1], t[2]) * world;
                    break;
                case "rotate":
                    var r = Values(item, 4);
                    world = Matrix4x4.CreateFromAxisAngle(Vector3.Normalize(new(r[0],r[1],r[2])), r[3]*MathF.PI/180) * world;
                    break;
                case "scale":
                    var s = Values(item, 3);
                    world = Matrix4x4.CreateScale(s[0],s[1],s[2]) * world;
                    break;
                case "lookat" or "skew": throw new MediaException("mesh-transform");
            }
        }
        foreach (var item in node.Elements())
        {
            switch (item.Name.LocalName)
            {
                case "node": Node(item, world, depth + 1); break;
                case "instance_node": Node(Ref(Attr(item, "url")), world, depth + 1); break;
                case "instance_geometry": Geometry(Ref(Attr(item, "url")), item, world, Attr(node, "name")); break;
                case "instance_controller":
                    var controller = Ref(Attr(item, "url"));
                    for (int i = 0; controller.Name == ns + "controller"; i++)
                    {
                        Require(i < 16);
                        var control = controller.Element(ns + "skin") ?? controller.Element(ns + "morph");
                        controller = Ref(Attr(control, "source"));
                    }
                    Geometry(controller, item, world, Attr(node, "name"));
                    break;
            }
        }
        active.Remove(node);
    }
}
