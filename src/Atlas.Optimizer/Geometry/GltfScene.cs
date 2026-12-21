using System.Numerics;
using static Atlas.Optimizer.Geometry.MeshLimits;
using J = System.Text.Json.JsonElement;

namespace Atlas.Optimizer.Geometry;

internal sealed class GltfScene(MeshInputs inputs, GltfData data)
{
    readonly List<MeshPart> parts = [];
    readonly J meshes = data.Root.Field("meshes"), nodes = data.Root.Field("nodes");
    readonly HashSet<int> visited = [], modelIndices = [];
    int vertices, triangles, shapes, extras;
    bool baked, joints;
    long weights;
    CancellationToken Ct => inputs.Token;

    internal static MeshAsset Read(MeshInputs inputs, byte[] bytes, bool binary)
    {
        using var data = new GltfData(inputs, bytes, binary);
        return new GltfScene(inputs, data).Scene();
    }

    MeshAsset Scene()
    {
        var root = data.Root;
        var skins = root.Field("skins");
        var bones = new HashSet<int>();
        int skinCount = skins.Size(MaxParts);
        for (int i = 0; i < skinCount; i++)
        {
            var group = skins[i].Field("joints");
            for (int j = 0, n = group.Size(65536); j < n; j++)
            {
                int joint = group[j].GetInt32();
                nodes.At(joint);
                bones.Add(joint);
            }
        }
        var animations = root.Field("animations");
        int clips = animations.Size(MaxParts), curves = 0;
        for (int i = 0; i < clips; i++) curves += animations[i].Field("channels").Size(131072);

        int meshCount = meshes.Size(MaxParts), nodeCount = nodes.Size(131072);
        Require(meshCount > 0, "mesh-empty");
        var scenes = root.Field("scenes");
        if (scenes.Size(MaxParts) > 0)
        {
            var roots = scenes.At(root.Number("scene", 0)).Field("nodes");
            for (int i = 0, n = roots.Size(nodeCount); i < n; i++)
                Node(roots[i].GetInt32(), Matrix4x4.Identity, 0);
            baked |= scenes.GetArrayLength() > 1 || modelIndices.Count < meshCount;
        }
        else if (nodeCount > 0)
        {
            var children = new HashSet<int>();
            for (int i = 0; i < nodeCount; i++)
            {
                var group = nodes[i].Field("children");
                for (int j = 0, n = group.Size(nodeCount); j < n; j++) children.Add(group[j].GetInt32());
            }
            for (int i = 0; i < nodeCount; i++)
                if (!children.Contains(i)) Node(i, Matrix4x4.Identity, 0);
            Require(visited.Count == nodeCount);
        }
        else for (int i = 0; i < meshCount; i++) Mesh(i, "", Matrix4x4.Identity);

        var textures = data.Textures();
        var materials = data.Materials(out var approximate);
        var features = new MeshFeatures(bones.Count, Math.Max(skinCount, joints ? 1 : 0), weights, shapes, clips, curves,
            ExtraChannels: extras, Baked: baked, ApproximateMaterials: approximate);
        return inputs.Finish(parts.ToArray(), materials, textures, features);
    }

    void Node(int index, Matrix4x4 parent, int depth)
    {
        Ct.ThrowIfCancellationRequested();
        Require(depth <= 256 && visited.Add(index));
        var node = nodes.At(index);
        var world = Transform(node) * parent;
        baked |= depth != 0 || world != Matrix4x4.Identity;
        if (node.Field("skin").Defined()) data.Root.Field("skins").At(node.Number("skin"));
        if (node.Field("extensions").Field("EXT_mesh_gpu_instancing").Defined()) extras++;
        if (node.Field("mesh").Defined()) Mesh(node.Number("mesh"), node.Value("name"), world);
        var children = node.Field("children");
        for (int i = 0, n = children.Size(131072); i < n; i++) Node(children[i].GetInt32(), world, depth + 1);
    }

    static Matrix4x4 Transform(J node)
    {
        if (node.Field("matrix").Defined())
        {
            Require(!node.Field("scale").Defined() && !node.Field("rotation").Defined() && !node.Field("translation").Defined());
            var a = node.Vector("matrix", 16);
            return new(a[0], a[1], a[2], a[3], a[4], a[5], a[6], a[7],
                a[8], a[9], a[10], a[11], a[12], a[13], a[14], a[15]);
        }
        var matrix = Matrix4x4.Identity;
        if (node.Field("scale").Defined())
        {
            var a = node.Vector("scale", 3);
            matrix = Matrix4x4.CreateScale(a[0], a[1], a[2]);
        }
        if (node.Field("rotation").Defined())
        {
            var a = node.Vector("rotation", 4);
            var q = new Quaternion(a[0], a[1], a[2], a[3]);
            Require(q.LengthSquared() is > .99f and < 1.01f);
            matrix *= Matrix4x4.CreateFromQuaternion(Quaternion.Normalize(q));
        }
        if (node.Field("translation").Defined())
        {
            var a = node.Vector("translation", 3);
            matrix *= Matrix4x4.CreateTranslation(a[0], a[1], a[2]);
        }
        return matrix;
    }

    void Mesh(int index, string node, Matrix4x4 world)
    {
        var mesh = meshes.At(index);
        string name = Label(node, Label(mesh.Value("name"), "Mesh " + (index + 1)));
        var primitives = mesh.Field("primitives");
        int morphs = 0;
        for (int p = 0, n = primitives.Size(MaxParts); p < n; p++)
        {
            Count(parts.Count + 1, MaxParts);
            Ct.ThrowIfCancellationRequested();
            var primitive = primitives[p];
            int mode = primitive.Number("mode", 4);
            if (mode is >= 0 and < 4) { inputs.OtherPrimitives = true; continue; }
            Require(mode is 4 or 5 or 6);
            var attrs = primitive.Field("attributes");
            var positions = data.Field(attrs.Number("POSITION"));
            Require(positions.Width == 3);
            vertices = Count(vertices + positions.Length, MaxVertices);
            var points = new MeshVertex[positions.Length];
            var channels = MeshChannels.None;
            int fields = 0;
            foreach (var attr in attrs.EnumerateObject())
            {
                Count(++fields, 64);
                var key = attr.Name;
                if (key.StartsWith("JOINTS_", StringComparison.Ordinal)) { joints = true; continue; }
                var field = key == "POSITION" ? positions : data.Field(attr.Value.GetInt32());
                Require(points.Length == field.Length);
                if (key.StartsWith("WEIGHTS_", StringComparison.Ordinal))
                {
                    Require(field.Width == 4);
                    joints = true;
                    for (int v = 0; v < points.Length; v++)
                    {
                        if ((v & 16383) == 0) Ct.ThrowIfCancellationRequested();
                        var value = field.Vector(v);
                        for (int j = 0; j < 4; j++) if (value[j] > 0) weights++;
                    }
                    continue;
                }
                int slot = key switch
                {
                    "POSITION" => -1, "NORMAL" => 0, "TANGENT" => 1, "TEXCOORD_0" => 2,
                    "TEXCOORD_1" => 3, "TEXCOORD_2" => 4, "TEXCOORD_3" => 5, "COLOR_0" => 6, _ => 7
                };
                if (slot == 7) { extras++; continue; }
                if (slot >= 0) channels |= (MeshChannels)(1 << slot);
                Require(slot switch { -1 or 0 => field.Width == 3, 1 => field.Width == 4,
                    6 => field.Width is 3 or 4, _ => field.Width == 2 });
                for (int v = 0; v < points.Length; v++)
                {
                    if ((v & 16383) == 0) Ct.ThrowIfCancellationRequested();
                    ref var vertex = ref points[v];
                    var value = field.Vector(v);
                    switch (slot)
                    {
                        case -1: vertex.Position = new(value.X, value.Y, value.Z); break;
                        case 0: vertex.Normal = new(value.X, value.Y, value.Z); break;
                        case 1: vertex.Tangent = value; break;
                        case 6: vertex.Color = value; break;
                        default: vertex.SetUv(slot - 2, new(value.X, value.Y)); break;
                    }
                }
            }
            var ix = Indices(primitive, points.Length, mode, out var bits);
            int material = primitive.Number("material");
            morphs = Math.Max(morphs, primitive.Field("targets").Size(65536));
            parts.Add(MeshTransform.Bake(new(name, material, channels, points, ix, SourceIndexBits: bits), world, Ct));
        }
        if (modelIndices.Add(index)) shapes += morphs;
    }

    int[] Indices(J primitive, int pointCount, int mode, out int bits)
    {
        bool explicitIndices = primitive.Field("indices").Defined();
        var field = explicitIndices ? data.Field(primitive.Number("indices"), MaxTriangles * 3, true) : default;
        bits = explicitIndices ? field.Bits : 0;
        int count = explicitIndices ? field.Length : pointCount;
        Require(count >= 3 && (mode != 4 || count % 3 == 0), "mesh-index");
        int size = mode == 4 ? count / 3 : count - 2;
        triangles = Count(triangles + size, MaxTriangles);
        var result = new int[size * 3];
        int Read(int i)
        {
            int raw = explicitIndices ? field.Index(i) : i;
            Require((uint)raw < (uint)pointCount && !(explicitIndices && (field.Bits == 8 && raw == 255 ||
                field.Bits == 16 && raw == 65535)), "mesh-index");
            return raw;
        }
        for (int i = 0; i < size; i++)
        {
            if ((i & 8191) == 0) Ct.ThrowIfCancellationRequested();
            int start = mode == 4 ? i * 3 : i;
            int flip = mode == 5 ? i % 2 : 0;
            result[3*i] = Read(mode == 6 ? 0 : start + flip);
            result[3*i+1] = Read(start + 1 - flip);
            result[3*i+2] = Read(start + 2);
        }
        return result;
    }
}
