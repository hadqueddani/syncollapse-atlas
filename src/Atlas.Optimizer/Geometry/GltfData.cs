using System.Buffers.Binary;
using System.Text.Json;
using static Atlas.Optimizer.Geometry.MeshLimits;
using J = System.Text.Json.JsonElement;

namespace Atlas.Optimizer.Geometry;

internal static class GltfJson
{
    internal static bool Defined(this J node) => node.ValueKind != JsonValueKind.Undefined;
    internal static J Field(this J node, string name)
        => node.Defined() && node.TryGetProperty(name, out var x) ? x : default;
    internal static J At(this J array, int n)
    {
        Require(array.Defined() && (uint)n < (uint)array.GetArrayLength(), "mesh-index");
        return array[n];
    }
    internal static int Size(this J array, int max)
        => array.Defined() ? Count(array.GetArrayLength(), max) : 0;
    internal static int Number(this J node, string name, int fallback = -1)
        => node.Field(name) is var x && x.Defined() ? x.GetInt32() : fallback;
    internal static bool Flag(this J node, string name) => node.Field(name) is var x && x.Defined() && x.GetBoolean();
    internal static float Scalar(this J node, string name, float fallback)
    {
        var x = node.Field(name);
        var v = x.Defined() ? x.GetSingle() : fallback;
        Require(float.IsFinite(v));
        return v;
    }
    internal static string Value(this J node, string name, string fallback = "")
    {
        var x = node.Field(name);
        if (!x.Defined()) return fallback;
        var result = x.GetString() ?? throw new MediaException("mesh-invalid");
        Count(result.Length, name == "uri" ? 192 * MiB : 32768);
        return result;
    }
    internal static float[] Vector(this J x, string name, int n)
    {
        var data = x.Field(name);
        Require(data.Size(n) == n);
        var values = new float[n];
        for (int i = 0; i < n; i++)
        {
            values[i] = data[i].GetSingle();
            Require(float.IsFinite(values[i]));
        }
        return values;
    }
}

internal sealed partial class GltfData : IDisposable
{
    internal const string Ext = "EXT_meshopt_compression", Khr = "KHR_meshopt_compression",
        Quant = "KHR_mesh_quantization", Unlit = "KHR_materials_unlit";
    readonly MeshInputs inputs;
    readonly JsonDocument json;
    readonly J root, views, accessors;
    readonly ReadOnlyMemory<byte> chunk;
    readonly Dictionary<int, ReadOnlyMemory<byte>> buffers = [], expanded = [];
    MeshWorker? worker;
    int decoded, accessorBytes;
    internal CancellationToken Token => inputs.Token;
    internal J Root => root;

    internal GltfData(MeshInputs inputs, byte[] bytes, bool binary)
    {
        this.inputs = inputs;
        var text = (ReadOnlyMemory<byte>)bytes;
        if (binary) (text, chunk) = Unpack(text);
        if (text.Span.StartsWith(System.Text.Encoding.UTF8.Preamble)) text = text[3..];
        Count(text.Length, 192 * MiB, 1);
        var parser = new Utf8JsonReader(text.Span, new JsonReaderOptions { MaxDepth = 64 });
        int tokens = 0;
        while (parser.Read())
        {
            if ((++tokens & 32767) == 0) Token.ThrowIfCancellationRequested();
            Require(tokens <= 2_000_000 && (parser.TokenType != JsonTokenType.PropertyName || parser.ValueSpan.Length < 1024), "mesh-limit");
        }
        json = JsonDocument.Parse(text);
        try
        {
            root = json.RootElement;
            Require(root.Field("asset").Value("version") == "2.0", "mesh-format");
            var required = root.Field("extensionsRequired");
            for (int i = 0, n = required.Size(1024); i < n; i++)
                Require(required[i].GetString() is Ext or Khr or Quant or Unlit, "mesh-extension");
            views = root.Field("bufferViews");
            accessors = root.Field("accessors");
            views.Size(131072);
            accessors.Size(131072);
            root.Field("buffers").Size(4096);
        }
        catch { json.Dispose(); throw; }
    }

    static (ReadOnlyMemory<byte>, ReadOnlyMemory<byte>) Unpack(ReadOnlyMemory<byte> data)
    {
        int Int(int offset) => BinaryPrimitives.ReadInt32LittleEndian(data.Span[offset..]);
        Require(data.Length >= 20 && Int(0) == 0x46546c67 && Int(4) == 2 && Int(8) == data.Length);
        ReadOnlyMemory<byte> json = default, bin = default;
        int start = 12;
        while (start < data.Length)
        {
            Require(data.Length - start >= 8);
            int n = Int(start), type = Int(start + 4);
            Require(n > 0 && (n & 3) == 0 && n <= data.Length - start - 8);
            var section = data.Slice(start + 8, n);
            if (start == 12) { Require(type == 0x4e4f534a); json = section; }
            else if (type == 0x004e4942) { Require(bin.IsEmpty); bin = section; }
            else Require(type != 0x4e4f534a);
            start += n + 8;
        }
        return (json, bin);
    }

    internal static byte[] Embedded(string uri, int max, bool image)
    {
        int comma = uri.IndexOf(',');
        Require(comma is > 5 and < 100 && uri.AsSpan(0, comma).EndsWith(";base64", StringComparison.OrdinalIgnoreCase));
        var type = uri[5..comma].ToLowerInvariant();
        Require(image ? type is "image/png;base64" or "image/jpeg;base64" :
            type is "application/octet-stream;base64" or "application/gltf-buffer;base64", "mesh-format");
        Require((long)(uri.Length - comma - 1) <= ((long)max + 2) / 3 * 4, "mesh-limit");
        return Convert.FromBase64String(uri[(comma + 1)..]);
    }

    ReadOnlyMemory<byte> Buffer(int index)
    {
        if (buffers.TryGetValue(index, out var data)) return data;
        var entry = root.Field("buffers").At(index);
        var uri = entry.Value("uri");
        int length = Count(entry.Number("byteLength"), MaxModel, 1);
        if (uri.Length == 0)
        {
            Require(index == 0 && chunk.Length - length is >= 0 and < 4);
            data = chunk[..length];
        }
        else
        {
            decoded = Count(decoded + length, 640 * MiB);
            data = uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase)
                ? Embedded(uri, length, false) : inputs.Buffer(uri);
            Require(data.Length == length);
        }
        return buffers[index] = data;
    }

    ReadOnlyMemory<byte> Raw(J view)
    {
        var data = Buffer(view.Number("buffer"));
        int offset = view.Number("byteOffset", 0), length = view.Number("byteLength");
        Require(offset >= 0 && length > 0 && offset <= data.Length - length);
        return data.Slice(offset, length);
    }

    internal ReadOnlyMemory<byte> View(int index)
    {
        if (expanded.TryGetValue(index, out var data)) return data;
        var view = views.At(index);
        var extensions = view.Field("extensions");
        var compressed = extensions.Field(Khr);
        bool modern = compressed.Defined();
        if (!modern) compressed = extensions.Field(Ext);
        if (!compressed.Defined()) return Raw(view);
        int stride = Count(compressed.Number("byteStride"), 256, 1);
        int n = Count(compressed.Number("count"), MaxTriangles * 3, 1);
        int length = Count(view.Number("byteLength"), MaxModel, 1);
        Require((long)stride * n == length && view.Number("byteStride", stride) == stride, "mesh-codec");
        int offset = view.Number("byteOffset", 0);
        int total = root.Field("buffers").At(view.Number("buffer")).Number("byteLength");
        Require(offset >= 0 && total >= length && offset <= total - length);
        int mode = compressed.Value("mode") switch
        {
            "ATTRIBUTES" => 0, "TRIANGLES" => 1, "INDICES" => 2, _ => throw new MediaException("mesh-codec")
        };
        int filter = compressed.Value("filter", "NONE") switch
        {
            "NONE" => 0, "OCTAHEDRAL" => 1, "QUATERNION" => 2, "EXPONENTIAL" => 3,
            "COLOR" when modern => 4, _ => throw new MediaException("mesh-codec")
        };
        Require(mode == 0 ? stride % 4 == 0 : filter == 0 && stride is 2 or 4 && (mode == 2 || n % 3 == 0), "mesh-codec");
        decoded = Count(decoded + length, 640 * MiB);
        worker ??= new MeshWorker(Token);
        return expanded[index] = worker.Codec(false, mode, stride, n, filter, Raw(compressed));
    }

    public void Dispose()
    {
        worker?.Dispose();
        json.Dispose();
    }
}
