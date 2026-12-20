using Atlas.Core;
using NAudio.Wave;
using SkiaSharp;

namespace Atlas.Infrastructure;

public sealed record Preview(string? Text = null, byte[]? Png = null, string? Format = null, bool Playable = false,
    bool Truncated = false, string? Meta = null);

public sealed class PreviewService
{
    readonly SemaphoreSlim decoders = new(2, 2);
    public static bool ImageType(string ext) => ext is ".jpg" or ".jpeg" or ".png" or ".bmp" or ".gif" or ".webp";
    public static bool TextType(IndexEntry entry) => entry.Kind is AssetKind.Script or AssetKind.Shader or AssetKind.Metadata ||
        AssetRules.CanSerialize(entry.Path) || entry.Extension is ".json" or ".txt" or ".md" or ".yaml" or ".yml"
            or ".uxml" or ".uss" or ".xml" or ".csv" or ".ini" or ".log" or ".config" or ".shaderlab" or ".toml"
            or ".svg" or ".gitignore" or ".gitattributes" or ".asmdef" or ".asmref" or ".cg" or ".ts" or ".py" or ".lua";

    public async Task<Preview> ReadAsync(string root, IndexEntry row, CancellationToken ct, int maxEdge = 640, bool thumbnail = false)
    {
        await decoders.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                var anchor = SafeFileSystem.Root(root);
                var path = SafeFileSystem.Child(anchor, row.Path);
                var expected = new Entry(row.Path, row.Bytes, row.ModifiedUtc);
                SafeFileSystem.RequireUnchanged(anchor, expected);
                string? meta = null;
                if (!thumbnail && !row.IsMetadata && row.Origin == Origin.Source)
                {
                    var sidecar = SafeFileSystem.Child(anchor, row.Path + ".meta");
                    if (File.Exists(sidecar))
                    {
                        try { meta = Streams.Text(sidecar, 16384); }
                        catch (Exception ex) when (SafeFileSystem.Recoverable(ex)) { }
                    }
                }
                if (ImageType(row.Extension))
                {
                    if (row.Bytes > (thumbnail ? 16 : 96) * Units.MiB) return new Preview(Meta: meta);
                    return Image(path, Math.Clamp(maxEdge, 32, 1536), thumbnail, ct) with { Meta = meta };
                }
                if (thumbnail) return new Preview();
                if (row.Extension is ".wav" or ".mp3" && OperatingSystem.IsWindows())
                {
                    string format = row.Extension[1..].ToUpperInvariant();
                    bool playable = row.Bytes is > 0 and < 268435456;
                    if (row.Extension == ".wav" && playable)
                    {
                        using var wav = new WaveFileReader(path);
                        var wave = wav.WaveFormat;
                        format = $"{wave.SampleRate:N0} Hz  ·  {wave.BitsPerSample} bit  ·  {wave.Channels} ch  ·  {wav.TotalTime:mm\\:ss}";
                        playable = wave.Channels is 1 or 2 && wave.SampleRate is >= 8000 and <= 192000 &&
                            wave.Encoding is WaveFormatEncoding.Pcm or WaveFormatEncoding.IeeeFloat;
                    }
                    return new Preview(Format: format, Playable: playable, Meta: meta);
                }
                if (TextType(row))
                {
                    try
                    {
                        string text = Streams.Text(path, 32769);
                        bool truncated = text.Length > 32768;
                        return new Preview(Text: truncated ? text[..32768] : text, Truncated: truncated, Meta: meta);
                    }
                    catch (InvalidDataException) { }
                }
                return new Preview(Meta: meta);
            }, ct).ConfigureAwait(false);
        }
        finally { decoders.Release(); }
    }

    static Preview Image(string path, int maxEdge, bool thumbnail, CancellationToken ct)
    {
        using var stream = Streams.Read(path, shared: true);
        using var codec = SKCodec.Create(stream);
        if (codec == null) return new();
        var info = codec.Info;
        string format = $"{info.Width:N0} × {info.Height:N0} px  ·  {codec.EncodedFormat}";
        if (info.Width < 1 || info.Height < 1 || info.Width > 32768 || info.Height > 32768) return new(Format: format);
        float scale = Math.Min(1f, (float)maxEdge / Math.Max(info.Width, info.Height));
        var size = codec.GetScaledDimensions(scale);
        if ((long)size.Width * size.Height > (thumbnail ? 5_000_000 : 24_000_000)) return new(Format: format);
        ct.ThrowIfCancellationRequested();
        using var source = SKBitmap.Decode(codec, new SKImageInfo(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
        if (source == null) return new(Format: format);
        ct.ThrowIfCancellationRequested();
        var target = new SKSizeI(Math.Max(1, (int)(info.Width * scale)), Math.Max(1, (int)(info.Height * scale)));
        using var reduced = source.Resize(target, new SKSamplingOptions(SKFilterMode.Linear));
        if (reduced == null) return new(Format: format);
        using var data = reduced.Encode(SKEncodedImageFormat.Png, 95);
        return new(Png: data?.ToArray(), Format: format);
    }
}

public sealed class AudioPreview : IDisposable
{
    readonly object gate = new();
    WaveOutEvent? output;
    WaveStream? source;
    long generation;

    public Task PlayAsync(string root, IndexEntry row, CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        var current = Interlocked.Increment(ref generation);
        return Task.Run(() =>
        {
            if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
            var anchor = SafeFileSystem.Root(root);
            SafeFileSystem.RequireUnchanged(anchor, new(row.Path, row.Bytes, row.ModifiedUtc));
            if (row.Bytes > 256 * Units.MiB) throw new InvalidDataException("Audio preview exceeds 256 MiB.");
            var path = SafeFileSystem.Child(anchor, row.Path);
            WaveStream stream = row.Extension switch
            {
                ".wav" => new WaveFileReader(path),
                ".mp3" => new Mp3FileReaderBase(path, format => OperatingSystem.IsWindows() ? new AcmMp3FrameDecompressor(format) : throw new PlatformNotSupportedException()),
                _ => throw new InvalidDataException("Unsupported audio codec.")
            };
            lock (gate)
            {
                if (ct.IsCancellationRequested || current != generation) { stream.Dispose(); return; }
                Release();
                source = stream;
                try
                {
                    output = new WaveOutEvent { DesiredLatency = 150 };
                    output.Init(source);
                    output.Play();
                }
                catch { Release(); throw; }
            }
        }, ct);
    }

    public bool Playing { get { lock (gate) return OperatingSystem.IsWindows() && output?.PlaybackState == PlaybackState.Playing; } }
    public void Stop() { Interlocked.Increment(ref generation); lock (gate) Release(); }
    void Release()
    {
        if (!OperatingSystem.IsWindows()) return;
        output?.Stop();
        output?.Dispose();
        output = null;
        source?.Dispose();
        source = null;
    }
    public void Dispose() => Stop();
}
