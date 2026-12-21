using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using static Atlas.Optimizer.Geometry.MeshLimits;
using static Atlas.Optimizer.Geometry.GltfData;

namespace Atlas.Optimizer.Geometry;

internal sealed partial class GltfWriter(MeshAsset model, MeshRecipe recipe, MeshStage stage, CancellationToken ct)
{
    readonly JsonArray accessors = [], views = [], meshes = [], nodes = [];
    readonly SortedSet<string> used = new(StringComparer.Ordinal), required = new(StringComparer.Ordinal);
    FileStream bin = null!;
    MeshWorker? worker;
    int fallback;

    internal string Write(string stem)
    {
        bool binary = recipe.Format == GeometryFormat.Glb;
        string name = stem + (binary ? ".glb" : ".gltf");
        using var payload = stage.Create(stem + ".bin", binary);
        bin = payload;
        using var compression = recipe.Compress ? new MeshWorker(ct) : null;
        worker = compression;
        var scene = new JsonArray();
        foreach (var part in model.Parts)
        {
            ct.ThrowIfCancellationRequested();
            var attrs = new JsonObject { ["POSITION"] = Attribute(part, -1) };
            for (int i = 0; i <= 6; i++)
                if (part.Has((MeshChannels)(1 << i)))
                {
                    var key = i switch { 0 => "NORMAL", 1 => "TANGENT", 6 => "COLOR_0", _ => "TEXCOORD_" + (i - 2) };
                    attrs[key] = Attribute(part, i);
                }
            var primitive = new JsonObject { ["attributes"] = attrs, ["indices"] = Indices(part) };
            if (part.Material >= 0) primitive["material"] = part.Material;
            scene.Add(nodes.Count);
            nodes.Add(new JsonObject { ["name"] = part.Name, ["mesh"] = meshes.Count });
            meshes.Add(new JsonObject { ["name"] = part.Name, ["primitives"] = new JsonArray(primitive) });
        }
        var root = new JsonObject
        {
            ["asset"] = new JsonObject { ["version"] = "2.0", ["generator"] = "SYNCOLLAPSE Atlas" },
            ["scene"] = 0, ["scenes"] = new JsonArray(new JsonObject { ["nodes"] = scene }),
            ["nodes"] = nodes, ["meshes"] = meshes, ["accessors"] = accessors, ["bufferViews"] = views
        };
        Materials(root);
        var data = new JsonObject { ["byteLength"] = bin.Length };
        if (!binary) data["uri"] = stem + ".bin";
        var buffers = new JsonArray(data);
        if (recipe.Compress)
        {
            used.Add(Ext); required.Add(Ext);
            buffers.Add(new JsonObject
            {
                ["byteLength"] = fallback,
                ["extensions"] = new JsonObject { [Ext] = new JsonObject { ["fallback"] = true } }
            });
        }
        root["buffers"] = buffers;
        if (used.Count > 0) root["extensionsUsed"] = JsonSerializer.SerializeToNode(used);
        if (required.Count > 0) root["extensionsRequired"] = JsonSerializer.SerializeToNode(required);
        var json = JsonSerializer.SerializeToUtf8Bytes(root);
        Count(json.Length, 64 * MiB);
        using var output = stage.Create(name);
        if (!binary)
        {
            bin.Flush(true);
            output.Write(json);
        }
        else
        {
            Align();
            int padded = (json.Length + 3) & ~3;
            int size = Count(28 + padded + (int)bin.Length, MaxModel);
            using var writer = new BinaryWriter(output, Encoding.UTF8, true);
            writer.Write(0x46546c67);
            writer.Write(2);
            writer.Write(size);
            writer.Write(padded);
            writer.Write(0x4e4f534a);
            writer.Write(json);
            for (int i = json.Length; i < padded; i++) writer.Write((byte)' ');
            writer.Write((int)bin.Length);
            writer.Write(0x004e4942);
            writer.Flush();
            bin.Position = 0;
            var bytes = new byte[MiB];
            while (bin.Read(bytes) is var n && n > 0)
            {
                ct.ThrowIfCancellationRequested();
                output.Write(bytes, 0, n);
            }
        }
        output.Flush(true);
        return name;
    }

    void Align()
    {
        while ((bin.Position & 3) != 0) bin.WriteByte(0);
    }

    int Append(byte[] bytes)
    {
        Align();
        int position = (int)bin.Position;
        Require(bin.Position + bytes.Length <= MaxModel, "mesh-limit");
        bin.Write(bytes);
        return position;
    }

    int View(byte[] bytes, int count, int stride, bool indices)
    {
        var view = new JsonObject { ["byteLength"] = bytes.Length, ["target"] = indices ? 34963 : 34962 };
        if (!indices) view["byteStride"] = stride;
        if (worker == null)
        {
            view["buffer"] = 0;
            view["byteOffset"] = Append(bytes);
        }
        else
        {
            // INDICES preserves corner order. TRIANGLES may cyclically rotate a face.
            byte[] packed = worker.Codec(true, indices ? 2 : 0, stride, count, 0, bytes);
            view["buffer"] = 1;
            view["byteOffset"] = fallback;
            fallback = Count((fallback + bytes.Length + 3) & ~3, 640 * MiB);
            view["extensions"] = new JsonObject
            {
                [Ext] = new JsonObject
                {
                    ["buffer"] = 0, ["byteOffset"] = Append(packed), ["byteLength"] = packed.Length,
                    ["byteStride"] = stride, ["count"] = count, ["mode"] = indices ? "INDICES" : "ATTRIBUTES"
                }
            };
        }
        views.Add(view);
        return views.Count - 1;
    }

    int Accessor(byte[] bytes, int count, int stride, int type, int width, MeshBounds? bounds = null)
    {
        var item = new JsonObject
        {
            ["bufferView"] = View(bytes, count, stride, width == 1),
            ["count"] = count, ["componentType"] = type, ["type"] = width == 1 ? "SCALAR" : "VEC" + width
        };
        if (width > 1 && type != 5126) item["normalized"] = true;
        if (bounds is { } box)
        {
            item["min"] = new JsonArray(box.Minimum.X, box.Minimum.Y, box.Minimum.Z);
            item["max"] = new JsonArray(box.Maximum.X, box.Maximum.Y, box.Maximum.Z);
        }
        accessors.Add(item);
        return accessors.Count - 1;
    }
}
