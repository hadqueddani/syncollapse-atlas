using System.Numerics;
using System.Text;
using Atlas.Core;
using static Atlas.Optimizer.Geometry.MeshLimits;

namespace Atlas.Optimizer.Geometry;

internal static class NativeScenes
{
    internal static MeshAsset Read(MeshInputs inputs, byte[] data, bool fbx)
    {
        var ct = inputs.Token;
        var (mtl, prefix) = fbx ? (Array.Empty<byte>(), "") : Libraries(inputs, data);
        using var worker = new MeshWorker(ct);
        return worker.Import(fbx, data, mtl, r =>
        {
            int Number(int max = int.MaxValue) => Count(r.ReadInt32(), max);
            float Unit()
            {
                var value = r.ReadSingle();
                Require(value is >= 0 and <= 1);
                return value;
            }
            int count = Number(MaxParts), nm = Number(MaxParts), nt = Number(MaxTextures);
            var features = new MeshFeatures(Number(), Number(), Number(), Number(), Number(), Number(),
                Number(), Number(), Number(), fbx, fbx && nm > 0, Number(1) == 1);
            MeshMap? Map()
            {
                int slot = r.ReadInt32();
                Require(slot >= -1 && slot < nt, "mesh-index");
                return slot >= 0 ? new(slot) : null;
            }
            var materials = new MeshMaterial[nm];
            for (int i = 0; i < nm; i++)
            {
                string name = Label(MeshWorker.Text(r), $"Material {i + 1}");
                var color = new Vector4(Unit(), Unit(), Unit(), Unit());
                float metal = Unit(), roughness = Unit();
                var albedo = Map();
                var normal = Map();
                var ao = Map();
                var emission = Map();
                var factor = new Vector3(Unit(), Unit(), Unit());
                int slots = Number();
                materials[i] = new(name, color, metal, roughness, albedo, Normal: normal, Occlusion: ao, Emissive: emission,
                    Emission: factor, Alpha: color.W < 1 ? MeshAlpha.Blend : MeshAlpha.Opaque);
                if (slots > materials[i].Maps.Count()) features = features with { ApproximateMaterials = true };
            }
            var textures = new MeshTexture[nt];
            for (int i = 0; i < nt; i++)
            {
                string name = MeshWorker.Text(r);
                int wrapS = Number(33071), wrapT = Number(33071);
                var embedded = MeshWorker.Blob(r, MaxTexture);
                MeshImage image;
                if (embedded.Length > 0) image = inputs.Image(name, embedded);
                else if (fbx && Path.IsPathRooted(name)) image = MeshInputs.Missing(name);
                else image = inputs.ImageFile(prefix + name);
                textures[i] = new(image, wrapS, wrapT);
            }
            var parts = new MeshPart[count];
            int vertices = MaxVertices, indices = MaxTriangles * 3;
            for (int i = 0; i < count; i++)
            {
                ct.ThrowIfCancellationRequested();
                string name = Label(MeshWorker.Text(r), inputs.Stem + " " + (i + 1));
                int slot = r.ReadInt32();
                var channels = (MeshChannels)Number(127);
                var transform = (TransformState)Number(2);
                var (v, ix) = MeshWorker.Buffers(r, vertices, indices);
                vertices -= v.Length;
                indices -= ix.Length;
                parts[i] = new(name, slot, channels, v, ix, transform);
            }
            return inputs.Finish(parts, materials, textures, features);
        });
    }

    static (byte[], string) Libraries(MeshInputs inputs, ReadOnlySpan<byte> data)
    {
        using var libraries = new MemoryStream();
        var names = new HashSet<string>(RelativePath.Comparer);
        string? parent = null;
        if (data.StartsWith(Encoding.UTF8.Preamble)) data = data[3..];
        int lines = 0;
        while (data.Length > 0)
        {
            if ((++lines & 8191) == 0) inputs.Token.ThrowIfCancellationRequested();
            var end = data.IndexOfAny((byte)'\n', (byte)'\r');
            if (end < 0) end = data.Length;
            var line = data[..end].Trim(" \t"u8);
            data = end < data.Length ? data[(end + 1)..] : [];
            if (line.Length >= 2 && line[0] is (byte)'l' or (byte)'p' && line[1] is 32 or 9)
                inputs.OtherPrimitives = true;
            if (line.Length < 8 || !line.StartsWith("mtllib"u8) || line[6] is not (32 or 9)) continue;
            Count(line.Length, 4096);
            var raw = Encoding.UTF8.GetString(line[7..]).Split('#')[0].Trim().Trim('"');
            var paths = raw.Split(".mtl ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            for (int i = 0; i < paths.Length; i++)
            {
                var key = MeshInputs.Key((i == paths.Length - 1 ? paths[i] : paths[i] + ".mtl").Trim());
                Require(Path.GetExtension(key).Equals(".mtl", StringComparison.OrdinalIgnoreCase), "mesh-path");
                if (!names.Add(key)) continue;
                Count(names.Count, 64);
                parent ??= RelativePath.Parent(key);
                Require(RelativePath.Comparer.Equals(parent, RelativePath.Parent(key)), "mesh-path");
                try
                {
                    var bytes = inputs.Read(key, 16 * MiB - (int)libraries.Length - 1);
                    libraries.Write(bytes);
                    libraries.WriteByte(10);
                }
                catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
                { inputs.MissingLibraries++; }
            }
        }
        return (libraries.ToArray(), string.IsNullOrEmpty(parent) ? "" : parent + "/");
    }
}
