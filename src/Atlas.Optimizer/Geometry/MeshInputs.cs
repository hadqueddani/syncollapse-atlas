using System.Security.Cryptography;
using Atlas.Core;
using Atlas.Infrastructure;
using SkiaSharp;
using static Atlas.Optimizer.Geometry.MeshLimits;

namespace Atlas.Optimizer.Geometry;

internal sealed class MeshInputs(string path, CancellationToken ct, IGeometryContent? content = null)
{
    readonly string root = content != null ? "" : SafeFileSystem.Root(Path.GetDirectoryName(path)!);
    readonly Dictionary<string, MeshFile> files = new(RelativePath.Comparer);
    readonly Dictionary<string, MeshImage> images = new(RelativePath.Comparer);
    int textureBytes, bytesRead;
    internal CancellationToken Token => ct;
    internal string Stem => Path.GetFileNameWithoutExtension(path);
    internal int MissingLibraries { get; set; }
    internal bool OtherPrimitives { get; set; }

    internal MeshAsset Finish(MeshPart[] parts, MeshMaterial[] materials, MeshTexture[] textures, MeshFeatures features)
    {
        Require(parts.Length > 0, "mesh-empty");
        Count(parts.Length, MaxParts);
        Count(materials.Length, MaxParts);
        Count(textures.Length, MaxTextures);
        int vertices = 0, triangles = 0;
        foreach (var part in parts)
        {
            vertices = Count(vertices + part.Vertices.Length, MaxVertices);
            triangles = Count(triangles + part.Triangles, MaxTriangles);
            Validate(part, materials.Length, ct);
        }
        foreach (var material in materials)
            foreach (var map in material.Maps)
                Require((uint)map.Texture < (uint)textures.Length && (uint)map.Coordinates < 4, "mesh-index");
        return new(path, files.Values.ToArray(), parts, materials, textures, features with
        {
            OtherPrimitives = OtherPrimitives || features.OtherPrimitives,
            MissingLibraries = MissingLibraries,
            SourcePoints = features.SourcePoints > 0 ? features.SourcePoints : vertices
        });
    }

    internal byte[] Main() => Read(Path.GetFileName(path), MaxModel);

    // Do not ask a format decoder to resolve URLs or search a user's disks for missing files.
    internal static string Key(string relative, bool uri = false)
    {
        Require(relative.Length is > 0 and <= 4096, "mesh-path");
        var key = (uri ? Uri.UnescapeDataString(relative) : relative).Replace('\\', '/');
        while (key.StartsWith("./", StringComparison.Ordinal)) key = key[2..];
        try
        {
            key = RelativePath.Validate(key);
            Require(!key.Split('/').Any(p => p.StartsWith('.') || p.EndsWith(".meta", StringComparison.OrdinalIgnoreCase)),
                "mesh-path");
            return key;
        }
        catch (InvalidDataException ex) { throw new MediaException("mesh-path", "", ex); }
    }

    internal byte[] Buffer(string uri)
    {
        var key = Key(uri, true);
        Require(Path.GetExtension(key).Equals(".bin", StringComparison.OrdinalIgnoreCase), "mesh-path");
        return Read(key, MaxModel);
    }

    internal byte[] Read(string key, int max)
    {
        ct.ThrowIfCancellationRequested();
        if (content != null)
        {
            // All geometry decoders run on the bounded worker, including synchronous format callbacks.
            int limit = Math.Min(max,768*MiB-bytesRead);
            Require(limit >= 0 && files.Count < MaxTextures+128,"mesh-limit");
            var blob = content.ReadAsync(Key(key),limit,ct).ConfigureAwait(false).GetAwaiter().GetResult();
            ct.ThrowIfCancellationRequested();
            Count(blob.Data.Length,limit);
            bytesRead += blob.Data.Length;
            var record = new MeshFile(key,blob.Data.Length,blob.Modified,blob.Sha256);
            if (files.TryGetValue(key,out var version) && version != record) throw new MediaException("changed");
            files[key] = record;
            return blob.Data;
        }
        var full = SafeFileSystem.Child(root, key);
        using var stream = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.SequentialScan);
        Require(stream.Length <= max && stream.Length + bytesRead <= 768 * MiB && files.Count < MaxTextures + 128, "mesh-limit");
        int length = (int)stream.Length;
        bytesRead += length;
        var bytes = GC.AllocateUninitializedArray<byte>(length);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (int i = 0; i < length;)
        {
            ct.ThrowIfCancellationRequested();
            var block = bytes.AsSpan(i, Math.Min(MiB, length - i));
            stream.ReadExactly(block);
            hash.AppendData(block);
            i += block.Length;
        }
        var file = new MeshFile(key, length, File.GetLastWriteTimeUtc(full).Ticks, Convert.ToHexStringLower(hash.GetHashAndReset()));
        if (files.TryGetValue(key, out var prior) && prior != file) throw new MediaException("changed");
        files[key] = file;
        return bytes;
    }

    internal static MeshImage Missing(string name) => new(Label(Path.GetFileName(name), "Image"), "", [], 0, 0);

    internal MeshImage ImageFile(string relative, bool uri = false)
    {
        if (string.IsNullOrWhiteSpace(relative)) return Missing(relative);
        var key = Key(relative, uri);
        if (Path.GetExtension(key).ToLowerInvariant() is not (".png" or ".jpg" or ".jpeg")) return Missing(key);
        if (images.TryGetValue(key, out var image)) return image;
        try { image = Image(key, Read(key, MaxTexture)); }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { image = Missing(key); }
        return images[key] = image;
    }

    internal MeshImage Image(string name, byte[] data)
    {
        Count(data.Length, MaxTexture);
        textureBytes = Count(textureBytes + data.Length, MaxTexturesBytes);
        string mime = "";
        if (data.Length >= 8 && data[0] == 137 && data.AsSpan(1, 7).SequenceEqual("PNG\r\n\x1a\n"u8)) mime = "image/png";
        else if (data.Length >= 3 && data[0] == 255 && data[1] == 216 && data[2] == 255) mime = "image/jpeg";
        if (mime == "") return Missing(name);
        using var ms = new MemoryStream(data, false);
        using var codec = SKCodec.Create(ms);
        if (codec == null) return Missing(name);
        int width = codec.Info.Width, height = codec.Info.Height;
        Require(width is > 0 and <= 16384 && height is > 0 and <= 16384 && (long)width * height <= 67108864, "mesh-limit");
        return new(Label(Path.GetFileName(name), "Image"), mime, data, width, height);
    }
}
