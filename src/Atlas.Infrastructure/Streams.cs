using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Atlas.Core;

namespace Atlas.Infrastructure;

public static class Streams
{
    const int BufferSize = 128 * 1024;

    public static FileStream Read(string path, bool asynchronous = false, bool shared = false) =>
        new(path, FileMode.Open, FileAccess.Read, shared ? FileShare.ReadWrite | FileShare.Delete : FileShare.Read,
            16384, FileOptions.SequentialScan | (asynchronous ? FileOptions.Asynchronous : 0));

    public static string Text(string path, int limit = 65536, bool requireAll = false)
    {
        using var stream = Read(path, shared: true);
        if (requireAll && stream.Length > limit) throw new InvalidDataException("Document exceeds the read limit.");
        using var reader = new StreamReader(stream, Encoding.UTF8, true, 4096);
        var buffer = ArrayPool<char>.Shared.Rent(limit);
        try
        {
            int used = reader.ReadBlock(buffer, 0, limit);
            var span = buffer.AsSpan(0, used);
            if (span.Contains('\0')) throw new InvalidDataException("Binary data cannot be displayed as text.");
            return new string(span);
        }
        finally { ArrayPool<char>.Shared.Return(buffer, true); }
    }

    public static async Task<string> HashAsync(string path, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        await using var stream = Read(path, true);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, ct));
    }

    public static async Task<(string Hash, long Size)> CopyNewAsync(string source, string destination,
        CancellationToken ct, Action<long>? report = null)
    {
        ct.ThrowIfCancellationRequested();
        await using var input = Read(source, true);
        await using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            16384, FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
        try
        {
            int read;
            long total = 0;
            while ((read = await input.ReadAsync(buffer.AsMemory(0, BufferSize), ct)) > 0)
            {
                await output.WriteAsync(buffer.AsMemory(0, read), ct);
                hash.AppendData(buffer, 0, read);
                total += read;
                report?.Invoke(total);
            }
            await output.FlushAsync(ct);
            output.Flush(true);
            return (Convert.ToHexStringLower(hash.GetHashAndReset()), total);
        }
        finally { ArrayPool<byte>.Shared.Return(buffer, true); }
    }

    public static void AtomicJson<T>(string path, T data, bool replace = false)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".pending";
        using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, data);
            stream.Flush(true);
        }
        File.Move(temp, path, replace);
    }

    public static T ReadJson<T>(string path, long max = 4 * Units.MiB)
    {
        using var stream = Read(path);
        if (stream.Length > max) throw new InvalidDataException("Document exceeds the read limit.");
        return JsonSerializer.Deserialize<T>(stream) ?? throw new InvalidDataException("Invalid document.");
    }
}
