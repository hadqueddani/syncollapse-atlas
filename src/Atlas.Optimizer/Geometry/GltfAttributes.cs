using System.Buffers.Binary;
using System.Numerics;
using static Atlas.Optimizer.Geometry.MeshLimits;
using static Atlas.Optimizer.Geometry.GltfData;

namespace Atlas.Optimizer.Geometry;

internal sealed partial class GltfWriter
{
    int Indices(MeshPart part)
    {
        int size = recipe.Indices == IndexChoice.UInt32 || part.IndexBits == 32 ? 4 : 2;
        Require(size == 2 || recipe.Indices != IndexChoice.UInt16, "mesh-index16");
        int count = part.Indices.Length;
        var bytes = new byte[count * size];
        for (int i = 0; i < count; i++)
        {
            if ((i & 65535) == 0) ct.ThrowIfCancellationRequested();
            int index = part.Indices[i];
            if (size == 2) BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(i*2), checked((ushort)index));
            else BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(i*4), index);
        }
        return Accessor(bytes, count, size, size == 2 ? 5123 : 5125, 1);
    }

    int Attribute(MeshPart part, int slot)
    {
        int width = slot switch { -1 or 0 => 3, 1 or 6 => 4, _ => 2 };
        int type = 5126;
        if (recipe.Quantize)
        {
            if (slot is 0 or 1) { used.Add(Quant); required.Add(Quant); type = 5122; }
            else if (slot == 6) type = 5121;
            else if (slot >= 2)
            {
                type = 5123;
                foreach (ref readonly var v in part.Vertices.AsSpan())
                {
                    var uv = v.Uv(slot-2);
                    if (uv.X is < 0 or > 1 || uv.Y is < 0 or > 1) { type = 5126; break; }
                }
            }
        }
        int size = type == 5126 ? 4 : type == 5121 ? 1 : 2;
        int stride = (width * size + 3) & ~3;
        int count = part.Vertices.Length;
        var bytes = new byte[count * stride];
        for (int i = 0; i < count; i++)
        {
            if ((i & 32767) == 0) ct.ThrowIfCancellationRequested();
            ref readonly var v = ref part.Vertices[i];
            Vector4 value = slot switch
            {
                -1 => new(v.Position, 0), 0 => new(v.Normal, 0), 1 => v.Tangent,
                6 => v.Color, _ => new(v.Uv(slot - 2), 0, 0)
            };
            if (slot == 0) Require(MathF.Abs(v.Normal.LengthSquared() - 1) < .0005f, "mesh-normal");
            if (slot == 1) Require(part.Has(MeshChannels.Normal) && MathF.Abs(value.W) == 1 &&
                MathF.Abs(value.LengthSquared() - 2) < .0005f, "mesh-tangent");
            if (slot == 6) Require(Vector4.Clamp(value, Vector4.Zero, Vector4.One) == value, "mesh-color");
            for (int k = 0; k < width; k++)
            {
                var field = bytes.AsSpan(i * stride + k * size);
                float f = value[k];
                switch (type)
                {
                    case 5126: BinaryPrimitives.WriteSingleLittleEndian(field, f); break;
                    case 5122: BinaryPrimitives.WriteInt16LittleEndian(field, (short)MathF.Round(Math.Clamp(f, -1, 1)*32767)); break;
                    case 5123: BinaryPrimitives.WriteUInt16LittleEndian(field, (ushort)MathF.Round(f*65535)); break;
                    case 5121: field[0] = (byte)MathF.Round(f*255); break;
                }
            }
        }
        return Accessor(bytes, count, stride, type, width, slot == -1 ? MeshBounds.From(part.Vertices) : null);
    }
}
