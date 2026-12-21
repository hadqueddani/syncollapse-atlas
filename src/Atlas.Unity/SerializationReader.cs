using System.Buffers;
using System.Text;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Atlas.Core;
using Atlas.Infrastructure;

namespace Atlas.Unity;

public sealed record AssetEvidence(string? Guid, IReadOnlyCollection<string> References, string? Issue = null, string? Hash = null);

/// <summary>Extract only explicit Unity GUID fields. A complete graph is impossible from text alone.</summary>
public sealed partial class SerializationReader
{
    [GeneratedRegex(@"(?m)^guid:[ \t]*([0-9a-fA-F]{32})[ \t]*\r?$", RegexOptions.CultureInvariant)]
    private static partial Regex MetaGuid();

    [GeneratedRegex(@"(?:^|[\s,{])guid:[ \t]{0,12}([0-9a-fA-F]{32})(?=[\s,}]|$)", RegexOptions.CultureInvariant)]
    private static partial Regex ReferenceGuid();

    const int Chunk = 32 * 1024, Overlap = 96, MaxEdges = 100_000;
    public AssetEvidence Read(string root, Entry entry, CancellationToken ct)
    {
        var key = entry.Relative;
        if (AssetRules.OriginOf(key) != Origin.Source) return new(null, []);
        bool meta = key.EndsWith(".meta", StringComparison.OrdinalIgnoreCase);
        if (!meta && !AssetRules.CanSerialize(key)) return new(null, []);
        ct.ThrowIfCancellationRequested();
        try
        {
            string path = SafeFileSystem.Child(root, key);
            AssetEvidence result;
            if (meta)
            {
                string header = Streams.Text(path, 8192);
                string id = MetaGuid().Match(header).Groups[1].Value.ToLowerInvariant();
                result = id.Length == 0 ? new(null, [], "invalidMeta") : new(id, []);
            }
            else result = ReadYaml(path, ct);
            SafeFileSystem.RequireUnchanged(root, entry);
            return result;
        }
        catch (Exception ex) when (SafeFileSystem.Recoverable(ex))
        {
            return new(null, [], ex is UnauthorizedAccessException ? "access" : "unreadable");
        }
    }

    static AssetEvidence ReadYaml(string path, CancellationToken ct)
    {
        using var stream = Streams.Read(path, shared: true);
        // The scanner already consumes these bytes. Reuse the hash only after a full
        // serialized read. Binary, unsupported or truncated reads remain uncached.
        using var sha = SHA256.Create();
        using var hashing = new CryptoStream(stream, sha, CryptoStreamMode.Read);
        using var source = new StreamReader(hashing, Encoding.UTF8, true, 16384);
        var buffer = ArrayPool<char>.Shared.Rent(Chunk + Overlap);
        var refs = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            int carry = 0;
            bool first = true;
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                int read = source.ReadBlock(buffer, carry, Chunk);
                if (read == 0) break;
                int length = read + carry;
                var data = buffer.AsSpan(0, length);
                if (data.Contains('\0')) return new(null, [], "binary");
                if (first && !data.TrimStart().StartsWith("%YAML") && !data.TrimStart().StartsWith("--- !u!"))
                    return new(null, [], "unsupported");
                first = false;
                foreach (var match in ReferenceGuid().EnumerateMatches(data))
                {
                    if (match.Index + match.Length == length && read == Chunk && !source.EndOfStream) continue;
                    var id = data.Slice(match.Index + match.Length - 32, 32).ToString().ToLowerInvariant();
                    if (AssetRules.IsBuiltIn(id)) continue;
                    refs.Add(id);
                    if (refs.Count >= MaxEdges) return new(null, refs, "referenceLimit");
                }
                carry = Math.Min(length, Overlap);
                data[^carry..].CopyTo(buffer);
            }
            return new(null, refs, Hash:hashing.HasFlushedFinalBlock && sha.Hash is {} digest ? Convert.ToHexStringLower(digest) : null);
        }
        finally { ArrayPool<char>.Shared.Return(buffer, true); }
    }
}
