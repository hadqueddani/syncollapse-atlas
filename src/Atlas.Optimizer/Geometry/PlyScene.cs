using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using static Atlas.Optimizer.Geometry.MeshLimits;

namespace Atlas.Optimizer.Geometry;

internal static class PlyScene
{
    enum Type { None, Byte, UByte, Short, UShort, Int, UInt, Float, Double }
    enum Format { Ascii, Little, Big }
    sealed record Property(string Name, Type Value, Type List = Type.None);
    sealed record Element(string Name, int Rows, List<Property> Props);

    static Type Kind(string type) => type switch
    {
        "uchar" or "uint8" => Type.UByte, "char" or "int8" => Type.Byte,
        "ushort" or "uint16" => Type.UShort, "short" or "int16" => Type.Short,
        "uint" or "uint32" => Type.UInt, "int" or "int32" => Type.Int,
        "float" or "float32" => Type.Float, "double" or "float64" => Type.Double,
        _ => throw new MediaException("mesh-format")
    };

    static double Value(ref ModelReader reader, Format format, Type type)
    {
        if (format == Format.Ascii)
        {
            var value = double.Parse(reader.Word(), NumberStyles.Float, CultureInfo.InvariantCulture);
            Require(double.IsFinite(value) && (type >= Type.Float || value == Math.Truncate(value)));
            return value;
        }
        bool be = format == Format.Big;
        return type switch
        {
            Type.Byte => (sbyte)reader.Take(1)[0], Type.UByte => reader.Take(1)[0],
            Type.Short => be ? BinaryPrimitives.ReadInt16BigEndian(reader.Take(2)) : BinaryPrimitives.ReadInt16LittleEndian(reader.Take(2)),
            Type.UShort => be ? BinaryPrimitives.ReadUInt16BigEndian(reader.Take(2)) : BinaryPrimitives.ReadUInt16LittleEndian(reader.Take(2)),
            Type.Int => be ? BinaryPrimitives.ReadInt32BigEndian(reader.Take(4)) : BinaryPrimitives.ReadInt32LittleEndian(reader.Take(4)),
            Type.UInt => be ? BinaryPrimitives.ReadUInt32BigEndian(reader.Take(4)) : BinaryPrimitives.ReadUInt32LittleEndian(reader.Take(4)),
            Type.Float => be ? BinaryPrimitives.ReadSingleBigEndian(reader.Take(4)) : reader.Single(),
            Type.Double => be ? BinaryPrimitives.ReadDoubleBigEndian(reader.Take(8)) : BinaryPrimitives.ReadDoubleLittleEndian(reader.Take(8)),
            _ => throw new MediaException("mesh-invalid")
        };
    }

    internal static MeshAsset Read(MeshInputs inputs, byte[] data)
    {
        var reader = new ModelReader(data);
        Require(reader.Line() == "ply");
        var format = reader.Line() switch
        {
            "format ascii 1.0" => Format.Ascii, "format binary_little_endian 1.0" => Format.Little,
            "format binary_big_endian 1.0" => Format.Big, _ => throw new MediaException("mesh-format")
        };
        List<Element> elements = [];
        int extras = 0;
        for (int i = 0; ; i++)
        {
            Count(i, 8192);
            string line = reader.Line();
            if (line == "end_header") break;
            var words = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0 || words[0] is "comment" or "obj_info") continue;
            if (words is ["element", var name, var number])
            {
                Count(elements.Count + 1, 64);
                Require(!elements.Any(e => e.Name == name));
                int count = Count(int.Parse(number, CultureInfo.InvariantCulture), MaxTriangles);
                elements.Add(new(name, count, []));
                if (name is not ("vertex" or "face") && count > 0) inputs.OtherPrimitives = true;
                continue;
            }
            Require(elements.Count > 0);
            var props = elements[^1].Props;
            Count(props.Count + 1, 128);
            Property prop = words switch
            {
                ["property", var type, var key] => new(key, Kind(type)),
                ["property", "list", var size, var type, var key] => new(key, Kind(type), Kind(size)),
                _ => throw new MediaException("mesh-invalid")
            };
            Require(prop.List < Type.Float && !props.Any(p => p.Name == prop.Name));
            props.Add(prop);
        }

        var polygon = new Polygon(inputs.Token);
        MeshVertex[] vertices = [];
        MeshChannels channels = MeshChannels.None;
        List<int> indices = [];
        int[] face = new int[4];
        int bits = 0;
        long budget = 200_000_000;
        foreach (var element in elements)
        {
            bool isPoint = element.Name == "vertex";
            var props = element.Props;
            bool Has(string name) => props.Any(p => p.Name == name && p.List == Type.None);
            if (isPoint)
            {
                Require(Has("x") && Has("y") && Has("z"));
                if (Has("nx") && Has("ny") && Has("nz")) channels |= MeshChannels.Normal;
                if (Has("red") && Has("green") && Has("blue")) channels |= MeshChannels.Color;
                if ((Has("s") && Has("t")) || (Has("u") && Has("v")) || (Has("texture_u") && Has("texture_v")))
                    channels |= MeshChannels.Uv0;
                Require((long)element.Rows * 3 <= reader.Remaining, "mesh-limit");
                vertices = new MeshVertex[element.Rows];
            }
            Require(props.Count > 0);
            for (int i = 0; i < element.Rows; i++)
            {
                if ((i & 4095) == 0) inputs.Token.ThrowIfCancellationRequested();
                var v = new MeshVertex();
                if ((channels & MeshChannels.Color) != 0) v.Color.W = 1;
                Require((budget -= props.Count) >= 0, "mesh-limit");
                foreach (var prop in props)
                {
                    if (prop.List != Type.None)
                    {
                        int n = Count(checked((int)Value(ref reader, format, prop.List)), 4096);
                        Require((budget -= n) >= 0, "mesh-limit");
                        bool polygonFace = element.Name == "face" && prop.Name is "vertex_indices" or "vertex_index";
                        if (polygonFace)
                        {
                            Require(prop.Value < Type.Float && vertices.Length > 0);
                            bits = prop.Value is Type.Byte or Type.UByte ? 8 : prop.Value is Type.Short or Type.UShort ? 16 : 32;
                            if (n > face.Length) face = new int[n];
                            for (int k = 0; k < n; k++) face[k] = checked((int)Value(ref reader, format, prop.Value));
                            polygon.Append(face.AsSpan(0, n), vertices, indices);
                        }
                        else
                        {
                            if (i == 0) extras++;
                            for (int k = 0; k < n; k++) Value(ref reader, format, prop.Value);
                        }
                        continue;
                    }
                    float value = (float)Value(ref reader, format, prop.Value);
                    if (!isPoint) { if (i == 0) extras++; continue; }
                    float color = value / (prop.Value switch
                    {
                        Type.UByte => 255f, Type.UShort => 65535f, Type.UInt => uint.MaxValue, _ => 1f
                    });
                    switch (prop.Name)
                    {
                        case "x": v.Position.X = value; break;
                        case "y": v.Position.Y = value; break;
                        case "z": v.Position.Z = value; break;
                        case "nx": v.Normal.X = value; break;
                        case "ny": v.Normal.Y = value; break;
                        case "nz": v.Normal.Z = value; break;
                        case "red": v.Color.X = color; break;
                        case "green": v.Color.Y = color; break;
                        case "blue": v.Color.Z = color; break;
                        case "alpha": v.Color.W = color; break;
                        case "u" or "s" or "texture_u": v.Uv0.X = value; break;
                        case "v" or "t" or "texture_v": v.Uv0.Y = 1 - value; break;
                        default: if (i == 0) extras++; break;
                    }
                }
                if (isPoint) vertices[i] = v;
            }
        }
        Require(indices.Count > 0, "mesh-empty");
        return inputs.Finish([new(inputs.Stem, -1, channels, vertices, indices.ToArray(), SourceIndexBits: bits)],
            [], [], new(ExtraChannels: extras));
    }
}
