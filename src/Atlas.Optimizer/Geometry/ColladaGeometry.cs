using System.Numerics;
using static Atlas.Optimizer.Geometry.MeshLimits;
using X = System.Xml.Linq.XElement;

namespace Atlas.Optimizer.Geometry;

internal sealed partial class ColladaScene
{
    sealed record Source(float[] Data, int Length, int Stride, int Start)
    {
        internal Vector4 Vector(int i, int components)
        {
            Require((uint)i < (uint)Length && Stride >= components, "mesh-index");
            int at = Start + i * Stride;
            return new(Data[at], Data[at + 1], components > 2 ? Data[at + 2] : 0, components > 3 ? Data[at + 3] : 1);
        }
    }

    readonly Dictionary<X, Source> cache = [];
    Source Stream(X node)
    {
        if (cache.TryGetValue(node, out var source)) return source;
        var accessor = node.Descendants(ns + "accessor").First();
        var array = Ref(Attr(accessor, "source"));
        Require(array.Name == ns + "float_array");
        var values = Values(array, Int(array, "count"));
        int offset = Int(accessor, "offset"), stride = Count(Int(accessor, "stride", 1), 32, 1);
        int n = Count(Int(accessor, "count"), MaxVertices * 3, 1);
        Require(offset >= 0 && (long)offset + (long)stride * n <= values.Length);
        return cache[node] = new(values, n, stride, offset);
    }

    sealed record Input(string Semantic, int Offset, int Set, Source Data);

    void Geometry(X geo, X? instance, Matrix4x4 world, string label)
    {
        var mesh = geo.Element(ns + "mesh");
        if (mesh == null) { inputs.OtherPrimitives = true; return; }
        var name = Label(label, Label(Attr(geo, "name"), Label(Attr(geo, "id"), inputs.Stem)));
        foreach (var primitive in mesh.Elements())
        {
            string kind = primitive.Name.LocalName;
            if (kind is "vertices" or "source" or "extra") continue;
            if (kind is not ("triangles" or "polylist" or "polygons")) { inputs.OtherPrimitives = true; continue; }
            if (primitive.Elements(ns + "ph").Any()) throw new MediaException("mesh-polygon");
            int count = Count(Int(primitive, "count"), MaxTriangles);
            if (count == 0) continue;
            Count(parts.Count + 1, MaxParts);
            List<Input> fields = [];
            var mask = MeshChannels.None;
            int width = 0;
            void Add(X element, int offset)
            {
                Count(fields.Count, 31);
                int set = Int(element, "set");
                var semantic = Attr(element, "semantic");
                switch (semantic)
                {
                    case "POSITION": break;
                    case "NORMAL": mask |= MeshChannels.Normal; break;
                    case "TANGENT" or "TEXTANGENT" when set == 0: mask |= MeshChannels.Tangent; break;
                    case "BINORMAL" or "TEXBINORMAL" when set == 0: break;
                    case "TEXCOORD" when set is >= 0 and < 4: mask |= (MeshChannels)(4 << set); break;
                    case "COLOR" when set == 0: mask |= MeshChannels.Color; break;
                    default: extras++; return;
                }
                fields.Add(new(semantic, offset, set, Stream(Ref(Attr(element, "source")))));
            }
            foreach (var entry in primitive.Elements(ns + "input"))
            {
                int offset = Count(Int(entry, "offset"), 31);
                width = Math.Max(width, offset + 1);
                if (Attr(entry, "semantic") == "VERTEX")
                    foreach (var v in Ref(Attr(entry, "source")).Elements(ns + "input")) Add(v, offset);
                else Add(entry, offset);
            }
            Require(width > 0 && fields.Count(f => f.Semantic == "POSITION") == 1);
            var positions = fields.First(f => f.Semantic == "POSITION");
            sourcePoints = checked(sourcePoints + positions.Data.Length);
            var points = new List<MeshVertex>();
            var lookup = new Dictionary<(int, MeshVertex), int>();
            var indices = new List<int>();
            int[] row = new int[width], face = new int[4];
            var sizes = new Numbers(primitive.Element(ns + "vcount")?.Value ?? "");
            int groups = 0;
            foreach (var p in primitive.Elements(ns + "p"))
            {
                var numbers = new Numbers(p.Value);
                do
                {
                    if ((groups & 4095) == 0) Ct.ThrowIfCancellationRequested();
                    Require(++groups <= count);
                    int size = kind == "triangles" ? 3 : kind == "polylist" ? Count(sizes.Index(), 4096, 3) : 4096;
                    int corners = 0;
                    while (corners < size && numbers.More)
                    {
                        Require((budget -= width) > 0, "mesh-limit");
                        for (int i = 0; i < width; i++) row[i] = numbers.Index();
                        MeshVertex vertex = new();
                        Vector3 bitangent = default;
                        foreach (var f in fields)
                        {
                            var value = f.Data.Vector(row[f.Offset], f.Semantic switch
                            {
                                "TEXCOORD" => 2, "COLOR" when f.Data.Stride >= 4 => 4, _ => 3
                            });
                            switch (f.Semantic)
                            {
                                case "POSITION": vertex.Position = new(value.X, value.Y, value.Z); break;
                                case "NORMAL": vertex.Normal = new(value.X, value.Y, value.Z); break;
                                case "TEXCOORD": vertex.SetUv(f.Set, new(value.X, 1 - value.Y)); break;
                                case "COLOR": vertex.Color = value; break;
                                case "TANGENT" or "TEXTANGENT": vertex.Tangent = new(value.X, value.Y, value.Z, -1); break;
                                case "BINORMAL" or "TEXBINORMAL": bitangent = new(value.X, value.Y, value.Z); break;
                            }
                        }
                        var t = vertex.Tangent;
                        if (t.W != 0 && Vector3.Dot(bitangent, Vector3.Cross(vertex.Normal, new(t.X,t.Y,t.Z))) < 0) vertex.Tangent.W = 1;
                        var key = (row[positions.Offset], vertex);
                        if (!lookup.TryGetValue(key, out int index))
                        {
                            vertices = Count(vertices + 1, MaxVertices);
                            lookup[key] = index = points.Count;
                            points.Add(vertex);
                        }
                        if (corners == face.Length) Array.Resize(ref face, corners * 2);
                        face[corners++] = index;
                    }
                    Require(kind == "polygons" ? !numbers.More : corners == size, "mesh-polygon");
                    triangles = Count(triangles + corners - 2, MaxTriangles);
                    polygon.Append(face.AsSpan(0, corners), points, indices);
                } while (numbers.More);
            }
            Require(groups == count && !sizes.More);
            int material = Material(instance, Attr(primitive, "material"));
            var part = new MeshPart(name, material, mask, points.ToArray(), indices.ToArray());
            parts.Add(MeshTransform.Bake(part, world, Ct));
        }
    }

    int Material(X? instance, string symbol)
    {
        if (string.IsNullOrEmpty(symbol)) return -1;
        var binding = instance?.Descendants(ns + "instance_material").FirstOrDefault(x => Attr(x, "symbol") == symbol);
        var id = binding == null ? symbol : Local(Attr(binding, "target"));
        if (slots.TryGetValue(id, out int slot)) return slot;
        Count(materials.Count + 1, MaxParts);
        ids.TryGetValue(id, out var material);
        string name = Label(Attr(material, "name"), symbol);
        Vector4 rgba = Vector4.One;
        MeshMap? albedo = null;
        var instanceEffect = material?.Element(ns + "instance_effect");
        if (instanceEffect != null)
        {
            var profile = Ref(Attr(instanceEffect, "url")).Element(ns + "profile_COMMON");
            var diffuse = profile?.Descendants(ns + "diffuse").FirstOrDefault();
            if (diffuse?.Element(ns + "color") is { } color)
            {
                var values = Values(color, 4);
                rgba = new(values[0],values[1],values[2],values[3]);
            }
            if (diffuse?.Element(ns + "texture") is { } texture)
            {
                X? Param(string key) => profile!.Elements(ns + "newparam").FirstOrDefault(x => Attr(x, "sid") == key);
                string source = Attr(texture, "texture");
                var surface = Param(source)?.Element(ns + "sampler2D")?.Element(ns + "source")?.Value.Trim();
                var image = surface == null ? source : Param(surface)?.Element(ns + "surface")?.Element(ns + "init_from")?.Value.Trim();
                string uri = image != null && ids.TryGetValue(image, out var item)
                    ? item.Element(ns + "init_from")?.Value.Trim() ?? "" : "";
                Count(textures.Count + 1, MaxTextures);
                albedo = new(textures.Count);
                textures.Add(new(inputs.ImageFile(uri, true)));
            }
        }
        else inputs.MissingLibraries++;
        slots[id] = materials.Count;
        materials.Add(new(name, rgba, Albedo: albedo, Alpha: rgba.W < 1 ? MeshAlpha.Blend : MeshAlpha.Opaque));
        return materials.Count - 1;
    }
}
