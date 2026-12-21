using System.Buffers.Binary;
using System.Numerics;
using static Atlas.Optimizer.Geometry.MeshLimits;
using J = System.Text.Json.JsonElement;

namespace Atlas.Optimizer.Geometry;

internal readonly struct GltfField(ReadOnlyMemory<byte> data, int count, int components, int type, int size, int stride, bool normalized)
{
    internal int Length => count;
    internal int Width => components;
    internal int Bits => size * 8;
    internal int Type => type;
    internal bool Normalized => normalized;

    internal int Index(int i)
    {
        Require(components == 1 && !normalized && (uint)i < (uint)count, "mesh-index");
        var x = data.Span[(i * stride)..];
        return type switch
        {
            5121 => x[0],
            5123 => BinaryPrimitives.ReadUInt16LittleEndian(x),
            5125 => checked((int)BinaryPrimitives.ReadUInt32LittleEndian(x)),
            _ => throw new MediaException("mesh-index")
        };
    }

    float Float(ReadOnlySpan<byte> item)
    {
        if (type == 5126) return BinaryPrimitives.ReadSingleLittleEndian(item);
        int raw = type switch
        {
            5120 => (sbyte)item[0], 5121 => item[0], 5122 => BinaryPrimitives.ReadInt16LittleEndian(item),
            5123 => BinaryPrimitives.ReadUInt16LittleEndian(item), _ => throw new MediaException("mesh-invalid")
        };
        if (!normalized) return raw;
        return type switch
        {
            5120 => MathF.Max(-1, raw / 127f), 5121 => raw / 255f, 5122 => MathF.Max(-1, raw / 32767f),
            _ => raw / 65535f
        };
    }

    internal Vector4 Vector(int i)
    {
        Require((uint)i < (uint)count);
        var item = data.Span[(i * stride)..];
        return new(Float(item), components > 1 ? Float(item[size..]) : 0,
            components > 2 ? Float(item[(2 * size)..]) : 0, components > 3 ? Float(item[(3 * size)..]) : 1);
    }
}

internal sealed partial class GltfData
{
    static int Component(int type) => type switch
    {
        5120 or 5121 => 1, 5122 or 5123 => 2, 5125 or 5126 => 4, _ => throw new MediaException("mesh-invalid")
    };

    (ReadOnlyMemory<byte> Data, int Stride) Elements(J node, int count, int size, int width, bool strideAllowed)
    {
        int index = node.Number("bufferView");
        var view = views.At(index);
        int step = view.Number("byteStride", 0);
        Require(step == 0 || strideAllowed && step >= size * width && step <= 252 && step % 4 == 0);
        if (step == 0) step = size * width;
        int offset = node.Number("byteOffset", 0);
        Require(offset >= 0 && offset % size == 0 && view.Number("byteOffset", 0) % size == 0);
        var data = View(index);
        long bytes = (long)(count - 1) * step + size * width;
        Require(bytes <= data.Length - offset, "mesh-index");
        return (data.Slice(offset, (int)bytes), step);
    }

    internal GltfField Field(int index, int max = MaxVertices, bool indices = false)
    {
        Token.ThrowIfCancellationRequested();
        var accessor = accessors.At(index);
        int count = Count(accessor.Number("count"), max, 1);
        int type = accessor.Number("componentType"), size = Component(type);
        int width = accessor.Value("type") switch
        {
            "SCALAR" => 1, "VEC2" => 2, "VEC3" => 3, "VEC4" => 4, _ => throw new MediaException("mesh-invalid")
        };
        int element = size * width;
        bool normalized = accessor.Flag("normalized");
        Require(!normalized || type is not (5125 or 5126));
        if (indices) Require(width == 1 && !normalized && type is 5121 or 5123 or 5125, "mesh-index");
        else Require(type != 5125);
        accessorBytes = Count(accessorBytes + count * element, 1024 * MiB);
        bool hasData = accessor.Field("bufferView").Defined();
        var (source, stride) = hasData ? Elements(accessor, count, size, width, !indices) : (ReadOnlyMemory<byte>.Empty, element);
        var sparse = accessor.Field("sparse");
        if (!hasData || sparse.Defined())
        {
            decoded = Count(decoded + count * element, 640 * MiB);
            var dense = new byte[count * element];
            if (hasData)
                for (int i = 0; i < count; i++)
                {
                    if ((i & 65535) == 0) Token.ThrowIfCancellationRequested();
                    source.Span.Slice(i * stride, element).CopyTo(dense.AsSpan(i * element));
                }
            if (sparse.Defined())
            {
                int n = Count(sparse.Number("count"), count, 1);
                var ix = sparse.Field("indices");
                int keyType = ix.Number("componentType"), keySize = Component(keyType);
                var keys = new GltfField(Elements(ix, n, keySize, 1, false).Data, n, 1, keyType, keySize, keySize, false);
                var values = Elements(sparse.Field("values"), n, size, width, false).Data;
                int previous = -1;
                for (int i = 0; i < n; i++)
                {
                    if ((i & 65535) == 0) Token.ThrowIfCancellationRequested();
                    int at = keys.Index(i);
                    Require(at > previous && at < count, "mesh-index");
                    values.Span.Slice(i * element, element).CopyTo(dense.AsSpan(at * element));
                    previous = at;
                }
            }
            source = dense;
            stride = element;
        }
        return new(source, count, width, type, size, stride, normalized);
    }
}
