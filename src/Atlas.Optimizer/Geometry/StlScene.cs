using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using System.Text;
using static Atlas.Optimizer.Geometry.MeshLimits;

namespace Atlas.Optimizer.Geometry;

internal ref struct ModelReader(ReadOnlySpan<byte> data)
{
    ReadOnlySpan<byte> rest = data;
    internal readonly int Remaining => rest.Length;

    internal ReadOnlySpan<byte> Take(int n)
    {
        Require(n >= 0 && n <= rest.Length);
        var value = rest[..n];
        rest = rest[n..];
        return value;
    }

    internal string Line()
    {
        Require(!rest.IsEmpty);
        int i = rest.IndexOfAny((byte)'\r', (byte)'\n');
        if (i < 0) i = rest.Length;
        Count(i, 8192);
        var line = Encoding.UTF8.GetString(Take(i)).Trim();
        if (rest.StartsWith("\r\n"u8)) rest = rest[2..];
        else if (!rest.IsEmpty) rest = rest[1..];
        return line;
    }

    internal ReadOnlySpan<byte> Word()
    {
        rest = rest.TrimStart(" \n\r\t"u8);
        int n = rest.IndexOfAny(" \n\r\t"u8);
        return Take(Count(n < 0 ? rest.Length : n, 128));
    }

    internal float Real() => float.Parse(Word(), NumberStyles.Float, CultureInfo.InvariantCulture);
    internal float Single() => BinaryPrimitives.ReadSingleLittleEndian(Take(4));
    internal Vector3 Point(bool binary) => binary ? new(Single(), Single(), Single()) : new(Real(), Real(), Real());
}

internal static class StlScene
{
    internal static MeshAsset Read(MeshInputs inputs, byte[] data)
    {
        uint header = data.Length < 84 ? 0 : BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(80));
        bool binary = 84L + 50L * header == data.Length;
        var reader = new ModelReader(data);
        if (binary)
        {
            Require(header <= MaxTriangles && header > 0, "mesh-limit");
            reader.Take(84);
        }
        else Require(reader.Line().TrimStart('\ufeff').StartsWith("solid", StringComparison.OrdinalIgnoreCase));

        // STL stores independent facet corners. Only share corners when both position
        // and the complete facet normal match. Keep hard surface edges split.
        Dictionary<(Vector3 Point, Vector3 Normal), int> shared = [];
        List<int> indices = new(binary ? (int)header * 3 : 0);
        List<MeshVertex> points = [];
        bool attributes = false, closed = binary;
        while (reader.Remaining > 0)
        {
            if ((indices.Count & 8191) == 0) inputs.Token.ThrowIfCancellationRequested();
            if (!binary)
            {
                var keyword = reader.Word();
                if (keyword.SequenceEqual("endsolid"u8))
                {
                    closed = true;
                    if (reader.Remaining > 0) reader.Line();
                    continue;
                }
                if (keyword.IsEmpty) break;
                if (keyword.SequenceEqual("solid"u8))
                {
                    Require(closed);
                    reader.Line(); closed = false;
                    inputs.OtherPrimitives = true;
                    continue;
                }
                Require(!closed && keyword.SequenceEqual("facet"u8) && reader.Word().SequenceEqual("normal"u8));
            }
            Count(indices.Count + 3, MaxTriangles * 3);
            var normal = reader.Point(binary);
            if (!binary) Require(reader.Word().SequenceEqual("outer"u8) && reader.Word().SequenceEqual("loop"u8));
            for (int k = 0; k < 3; k++)
            {
                if (!binary) Require(reader.Word().SequenceEqual("vertex"u8));
                var point = reader.Point(binary);
                if (!shared.TryGetValue((point, normal), out int i))
                {
                    i = Count(points.Count, MaxVertices - 1);
                    points.Add(new() { Position = point, Normal = normal });
                    shared.Add((point, normal), i);
                }
                indices.Add(i);
            }
            if (binary) attributes |= BinaryPrimitives.ReadUInt16LittleEndian(reader.Take(2)) != 0;
            else Require(reader.Word().SequenceEqual("endloop"u8) && reader.Word().SequenceEqual("endfacet"u8));
        }
        Require(closed && points.Count > 0, "mesh-empty");
        var part = new MeshPart(inputs.Stem, -1, MeshChannels.Normal, points.ToArray(), indices.ToArray());
        return inputs.Finish([part], [], [], new(SourcePoints: indices.Count, ExtraChannels: attributes ? 1 : 0));
    }
}
