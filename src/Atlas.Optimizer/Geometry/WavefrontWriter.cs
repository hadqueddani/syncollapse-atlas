using System.Globalization;
using System.Text;
using static Atlas.Optimizer.Geometry.MeshLimits;

namespace Atlas.Optimizer.Geometry;

internal static class WavefrontWriter
{
    static string Token(string text, int number)
    {
        var safe = new string(text.Where(c => char.IsLetterOrDigit(c) || c is '-' or '_').Take(80).ToArray());
        return $"A{number}_" + safe;
    }

    internal static string Write(MeshAsset model, string stem, MeshStage stage, CancellationToken ct)
    {
        var encoding = new UTF8Encoding(false);
        string output = stem + ".obj";
        using var obj = new StreamWriter(stage.Create(output), encoding, 131072);
        obj.WriteLine("# SYNCOLLAPSE Atlas");
        if (model.Materials.Length > 0)
        {
            obj.WriteLine($"mtllib {stem}.mtl");
            using var mtl = new StreamWriter(stage.Create(stem + ".mtl"), encoding, 65536);
            for (int i = 0; i < model.Materials.Length; i++)
            {
                ct.ThrowIfCancellationRequested();
                var m = model.Materials[i];
                mtl.WriteLine("newmtl " + Token(m.Name, i));
                mtl.WriteLine(FormattableString.Invariant($"Kd {m.Color.X:R} {m.Color.Y:R} {m.Color.Z:R}"));
                mtl.WriteLine(FormattableString.Invariant($"d {m.Color.W:R}"));
                if (m.Albedo != null) mtl.WriteLine("map_Kd " + TextureName(m.Albedo.Texture));
                mtl.WriteLine();
            }
        }
        string TextureName(int index) => stem + "-image-" + index +
            (model.Textures[index].Image.Mime == "image/png" ? ".png" : ".jpg");
        for (int i = 0; i < model.Textures.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            var image = model.Textures[i].Image;
            Require(image.Present, "mesh-texture");
            using var texture = stage.Create(TextureName(i));
            texture.Write(image.Data);
            texture.Flush(true);
        }
        int position = 1, normal = 1, uv = 1;
        for (int n = 0; n < model.Parts.Length; n++)
        {
            var part = model.Parts[n];
            bool normals = part.Has(MeshChannels.Normal), coords = part.Has(MeshChannels.Uv0), color = part.Has(MeshChannels.Color);
            obj.WriteLine("o " + Token(part.Name, n));
            int count = part.Vertices.Length;
            for (int i = 0; i < count; i++)
            {
                if ((i & 4095) == 0) ct.ThrowIfCancellationRequested();
                ref readonly var v = ref part.Vertices[i];
                var p = v.Position;
                obj.Write(FormattableString.Invariant($"v {p.X:R} {p.Y:R} {p.Z:R}"));
                if (color)
                {
                    Require(v.Color.W == 1, "mesh-obj");
                    obj.Write(FormattableString.Invariant($" {v.Color.X:R} {v.Color.Y:R} {v.Color.Z:R}"));
                }
                obj.WriteLine();
                if (coords) obj.WriteLine(FormattableString.Invariant($"vt {v.Uv0.X:R} {1d-v.Uv0.Y:R}"));
                if (normals) obj.WriteLine(FormattableString.Invariant($"vn {v.Normal.X:R} {v.Normal.Y:R} {v.Normal.Z:R}"));
            }
            if (part.Material >= 0) obj.WriteLine("usemtl " + Token(model.Materials[part.Material].Name, part.Material));
            void Corner(int index)
            {
                obj.Write(' ');
                obj.Write((position + index).ToString(CultureInfo.InvariantCulture));
                if (coords || normals) obj.Write('/');
                if (coords) obj.Write((uv + index).ToString(CultureInfo.InvariantCulture));
                if (normals)
                {
                    obj.Write('/');
                    obj.Write((normal + index).ToString(CultureInfo.InvariantCulture));
                }
            }
            for (int i = 0; i < part.Indices.Length; i += 3)
            {
                if ((i & 8191) == 0)
                {
                    ct.ThrowIfCancellationRequested();
                    Require(obj.BaseStream.Position < MaxModel, "mesh-limit");
                }
                obj.Write('f');
                Corner(part.Indices[i]);
                Corner(part.Indices[i + 1]);
                Corner(part.Indices[i + 2]);
                obj.WriteLine();
            }
            position += count;
            if (normals) normal += count;
            if (coords) uv += count;
        }
        obj.Flush();
        Require(obj.BaseStream.Length <= MaxModel, "mesh-limit");
        return output;
    }
}
