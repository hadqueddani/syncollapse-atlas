using System.Text.Json;
using System.Text.Json.Serialization;
using Atlas.Core;
using Atlas.Infrastructure;

namespace Atlas.Engineering;

public sealed class EngineeringException(string code, Exception? inner = null) : IOException(code, inner)
{
    public string Code { get; } = code;
}

public enum EvidenceKind { Build, Inventory, Session, Performance }
public sealed record CaptureHeader(
    string Schema, int Version, string Kind, long Utc, string Platform, string Origin,
    string Unity = "", string Label = "", string Configuration = "", string Options = "",
    long? OutputBytes = null, long? InstalledBytes = null, long? DownloadBytes = null, long? DurationMs = null,
    bool Detailed = false, string Result = "", bool Synthetic = false, string Project = "", string BuildId = "", PerformanceDevice? Device = null)
{
    [JsonIgnore] public EvidenceKind Family => Schema switch
    {
        "atlas.build" => EvidenceKind.Build, "atlas.inventory" => EvidenceKind.Inventory,
        "atlas.session" => EvidenceKind.Session, "atlas.performance" => EvidenceKind.Performance, _ => throw new EngineeringException("schema")
    };

    internal void Check()
    {
        if (Kind != "header" || Version != 1) throw new EngineeringException("schema");
        Guard.Require(Utc > 0 && Utc <= DateTime.MaxValue.Ticks);
        Guard.Text(Platform, 96, true);
        Guard.Text(Origin, 40, true);
        Guard.Text(Unity, 96);
        Guard.Text(Label, 250);
        Guard.Text(Options, 2048);
        Guard.Text(Configuration, 128);
        Guard.Text(Result, 96);
        Guard.Text(Project, 255);
        Guard.Text(BuildId, 96);
        Guard.Bytes(OutputBytes, InstalledBytes, DownloadBytes, DurationMs);
        Guard.Require((Family==EvidenceKind.Performance)==(Device!=null),"schema");
        Device?.Validate();
        Guard.Require(Family switch
        {
            EvidenceKind.Build => Origin is "Unity" or "Folder" or "Bundles" or "Addressables",
            EvidenceKind.Inventory => Origin == "AssetDatabase",
            _ => Origin is "Editor" or "DevelopmentPlayer"
        });
    }
}

public sealed record Capture(long Id, long Project, CaptureHeader Header, int Count, int Issues, string Digest);
internal sealed record EndRecord(string Kind, int Count, int Issues = 0);

internal static class Guard
{
    public static void Require(bool ok, string code = "invalid")
    {
        if (!ok) throw new EngineeringException(code);
    }

    public static void Text(string? value, int max, bool required = false)
    {
        Require(value != null && value.Length <= max && (!required || !string.IsNullOrWhiteSpace(value))
            && !value.Any(c => char.IsControl(c) || c is >= '\u202a' and <= '\u202e' or >= '\u2066' and <= '\u2069'));
    }

    public static string Path(string? key, bool asset = false)
    {
        Text(key, 8192, true);
        var path = RelativePath.Validate(key);
        Require(!asset || path.StartsWith("Assets/", StringComparison.Ordinal) || path.StartsWith("Packages/", StringComparison.Ordinal));
        return path;
    }

    public static void Bytes(params ReadOnlySpan<long?> values)
    {
        foreach (var n in values) Require(n is null or >= 0 and <= 9_007_199_254_740_991);
    }

    public static void Hex(string? value, int length)
    {
        Require(value != null && (value.Length == 0 || value.Length == length && value.All(char.IsAsciiHexDigit)));
    }
}

internal static class Exchange
{
    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, MaxDepth = 24,
        AllowDuplicateProperties = false, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(null, false) }
    };
    public static string Pack<T>(T value) => JsonSerializer.Serialize(value, Json);
    // Missing measurements must not deserialize as a numeric zero. Keep the historical store reader compatible.
    static readonly JsonSerializerOptions External = new(Json) { RespectRequiredConstructorParameters=true };
    public static T Decode<T>(JsonElement row) => row.Deserialize<T>(External) ?? throw new EngineeringException("invalid");
    public static T Read<T>(string raw) => JsonSerializer.Deserialize<T>(raw, Json) ?? throw new EngineeringException("invalid");

    // Cap each JSON record before the serializer allocates an entire element. Syntax is validated separately.
    public sealed class LimitedInput(Stream input) : Stream
    {
        int depth, length;
        bool quoted, escaped;
        void Check(ReadOnlySpan<byte> bytes)
        {
            foreach (var b in bytes)
            {
                if (++length > 2 * Units.MiB) throw new EngineeringException("largeReport");
                if (quoted)
                {
                    if (escaped) escaped = false;
                    else if (b == '\\') escaped = true;
                    else if (b == '"') quoted = false;
                }
                else if (b == '"') quoted = true;
                else if (b is (byte)'[' or (byte)'{') depth++;
                else if (b is (byte)']' or (byte)'}') depth--;
                else if (depth == 1 && b == ',') length = 0;
            }
        }
        public override int Read(byte[] buffer, int offset, int count)
        {
            var size = input.Read(buffer, offset, count);
            Check(buffer.AsSpan(offset, size));
            return size;
        }
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            int size = await input.ReadAsync(buffer,ct).ConfigureAwait(false);
            Check(buffer.Span[..size]);
            return size;
        }
        public override bool CanRead => true;
        public override long Position { get => input.Position; set => throw new NotSupportedException(); }
        public override long Length => input.Length;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Flush() { }
    }
}
