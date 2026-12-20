using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Atlas.Core;

namespace Atlas.Optimizer;

public enum Family { Image, Audio, Video }
public enum Location { External, Assets, Packages, ProjectSettings, Library, Temp, Build, Generated, ProjectRoot }
public enum TextureUse { Color, Normal, Mask, Linear, Hdr, Precise, Animated }
public enum OutputMode { External, Sibling, Replace }
public enum MediaStatus { Ready, Running, Publishing, Complete, Failed, Cancelled, Interrupted }
public enum RateControl { Quality, Bitrate, TargetSize }
public enum DeviceChoice { Auto, Cpu, Hardware }
public enum Speed { Fast, Balanced, Slow }
public enum ChannelMode { Original, Mono, Stereo }
public enum VideoAudio { Auto, Copy, AAC, Opus, MP3, Remove }
public enum Alert
{
    Large, Oversized, Png, Pcm, HighRate, Duplicate, Special, Alpha, Profile, Metadata,
    Timing, Layers, Transcode, References, Protected, Lossy, Reduce, FrameRate, Channels, SampleRate,
    Hdr, Cover, Rebuilt, Orientation, ImportSettings, ExtraAudio, Clip, Unverified
}

public static class MediaJson
{
    public static readonly JsonSerializerOptions Data = Options(false);
    public static readonly JsonSerializerOptions Pretty = Options(true);
    static JsonSerializerOptions Options(bool pretty) => new()
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 24, WriteIndented = pretty, PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(allowIntegerValues:false) }
    };
    public static string Pack<T>(T value) => JsonSerializer.Serialize(value,Data);
    public static T Read<T>(string data) => JsonSerializer.Deserialize<T>(data,Data)
        ?? throw new InvalidDataException("Empty document.");
}

public sealed class MediaException(string code, string detail = "", Exception? inner = null)
    : Exception(code,inner)
{
    public string Code { get; } = code;
    public string Detail { get; } = detail;
    public static string Reason(Exception ex) => ex switch
    {
        MediaException e => e.Code,
        OperationCanceledException => "cancelled",
        UnauthorizedAccessException => "access",
        FileNotFoundException or DirectoryNotFoundException => "missing",
        InvalidDataException or ArgumentException or NotSupportedException => "unsafe",
        JsonException => "bad-data",
        IOException => "io",
        TimeoutException => "timeout",
        OutOfMemoryException => "limit",
        _ => "unexpected"
    };
}

public sealed record LocationInfo(string? Root, Location Location, string? Guid = null, string? MetaHash = null,
    string? Importer = null, TextureUse Hint = TextureUse.Color)
{
    [JsonIgnore] public bool Protected => Location is not (Location.External or Location.Assets);
}

public sealed record MediaInfo(Family Family, string Format, string Codec, int Width = 0, int Height = 0,
    double Duration = 0, double Fps = 0, long BitRate = 0, int SampleRate = 0, int Channels = 0,
    int Depth = 0, string? AudioCodec = null, string? Pixels = null, bool Alpha = false,
    string? ColorSpace = null, bool Profile = false, bool Hdr = false, int Frames = 0,
    int AudioTracks = 0, int OtherTracks = 0, bool Rotated = false, string? ChannelLayout = null,
    bool Metadata = false, int VisualTracks = 0, GifTiming? Timeline = null)
{
    [JsonIgnore] public long PixelsCount => (long)Width * Height;
    [JsonIgnore] public string Geometry => Width > 0 ? $"{Width} × {Height}" : "";
    [JsonIgnore] public string Clock => Duration > 0 ? TimeSpan.FromSeconds(Math.Min(1e9,Duration)).ToString(
        Duration >= 3600 ? @"hh\:mm\:ss\.fff" : @"mm\:ss\.fff", CultureInfo.InvariantCulture) : "";
    [JsonIgnore] public string Description => string.Join("  ·  ", new[]
    {
        Format.ToUpperInvariant(), Codec, Geometry, Fps>0 ? $"{Fps:0.###} fps" : "", Clock,
        SampleRate>0 ? $"{SampleRate:N0} Hz" : "", Channels>0 ? $"{Channels} ch" : "",
        Depth>0 ? $"{Depth} bit" : "", Alpha ? "α" : "", Profile ? "ICC" : "",
        BitRate>0 ? $"{BitRate/1000d:0.#} kb/s" : ""
    }.Where(s=>s.Length>0));
}

public sealed record MediaInput(string Path, long Size, long Modified, string Sha256, MediaInfo Info, LocationInfo Unity)
{
    [JsonIgnore] public string Name => System.IO.Path.GetFileName(Path);
    [JsonIgnore] public TextureUse Texture => Info.Hdr ? TextureUse.Hdr :
        Info.Family != Family.Image ? TextureUse.Color : Info.Frames>1 ? TextureUse.Animated :
        Info.Depth>8 ? TextureUse.Precise : Unity.Hint;
}

public sealed record MediaSettings(int Workers = 2, int Threads = 2, int FileLimitMiB = 50,
    int TextureLimit = 4096, int VideoLimitKbps = 18000, int ReserveMiB = 128,
    OutputMode Mode = OutputMode.External, string Destination = "", int MaxPixelsMi = 64)
{
    public MediaSettings Validated() => this with
    {
        Workers = Math.Clamp(Workers,1,6), Threads = Math.Clamp(Threads,1,8),
        FileLimitMiB = Math.Clamp(FileLimitMiB,1,1048576), TextureLimit = Math.Clamp(TextureLimit,64,32768),
        VideoLimitKbps = Math.Clamp(VideoLimitKbps,64,2000000), ReserveMiB = Math.Clamp(ReserveMiB,16,32768),
        MaxPixelsMi = Math.Clamp(MaxPixelsMi,1,128), Destination = Destination?.Trim() ?? "",
        Mode = Mode == OutputMode.Sibling ? Mode : OutputMode.External
    };
}

public sealed record Recipe(Family Family, string Format, int Quality = 90, int MaxEdge = 0,
    bool Lossless = false, bool Strip = false, bool KeepProfile = true, bool FlattenAlpha = false,
    int AudioKbps = 192, int SampleRate = 0, ChannelMode Channels = ChannelMode.Original,
    bool Normalize = false, string Codec = "H.264", RateControl Rate = RateControl.Quality,
    int Crf = 22, int VideoKbps = 6000, int TargetMiB = 100, decimal Fps = 0,
    Speed Speed = Speed.Balanced, VideoAudio Sound = VideoAudio.Auto, bool DropExtras = false,
    DeviceChoice Device = DeviceChoice.Auto, int Compression = 8)
{
    public Recipe Validate()
    {
        if (!Enum.IsDefined(Family) || !Enum.IsDefined(Rate) || !Enum.IsDefined(Channels) ||
            !Enum.IsDefined(Speed) || !Enum.IsDefined(Sound) || !Enum.IsDefined(Device) ||
            !Formats.Outputs(Family).Contains(Format) || !Formats.VideoCodecs.Contains(Codec) ||
            Quality is < 1 or > 100 || MaxEdge is <0 or >32768 or (>0 and < 16) ||
            AudioKbps is <16 or >512 || !Formats.Rates.Contains(SampleRate) ||
            Crf is <0 or >51 || VideoKbps is <32 or >2000000 || TargetMiB is <1 or >1048576 ||
            Fps is <0 or >240 or (>0 and <1) || Compression is <0 or >9)
            throw new MediaException("invalid-preset");
        if (Family == Family.Video && !Formats.Codecs(Format).Contains(Codec))
            throw new MediaException("container");
        if (Lossless && (Family != Family.Image || Format is not ("png" or "webp" or "bmp" or "tiff" or "tga")))
            throw new MediaException("lossless");
        return this;
    }
}

public sealed record Preset(string Name, Recipe Options, int Schema = 1)
{
    public Preset Validate()
    {
        if (Schema != 1 || string.IsNullOrWhiteSpace(Name) || Name.Length > 64 || Name.Any(char.IsControl)
            || Options is null || Name.Trim() != Name) throw new MediaException("invalid-preset");
        Options.Validate();
        return this;
    }
}

public sealed record SoundAnalysis(double Seconds, double SilentSeconds, double FirstSilence, int Gaps,
    double PeakDb, double LeadingSeconds, double TrailingSeconds);
public sealed record MediaResult(string Path, long Bytes, string Sha256, MediaInfo Info, long ElapsedMs, string Encoder,
    string? Backup = null, bool Fallback = false, double? Psnr = null, bool IdenticalPixels = false,
    SoundAnalysis? Audio = null, string? Metric = null, string? Engine = null, string? PcmSha256 = null);

public sealed record MediaJob(string Id, MediaInput Source, Recipe Options, string Preset, long Created,
    int Priority = 0, MediaStatus Status = MediaStatus.Ready, MediaResult? Result = null,
    string? Error = null, string? Detail = null, long Updated = 0, OutputMode Mode = OutputMode.External,
    string? Temp = null, string? Output = null, string? Backup = null, long Elapsed = 0,
    Alert[]? Warnings = null, string? Batch = null, string? Destination = null, string? TempIdentity = null, string? BackupIdentity = null)
{
    [JsonIgnore] public bool Verified => Status == MediaStatus.Complete && Result != null;
    [JsonIgnore] public long? Delta => Verified ? Source.Size-Result!.Bytes : null;
    [JsonIgnore] public double? Reduction => Source.Size > 0 ? Delta*100d/Source.Size : null;
    [JsonIgnore] public string Original => Mode == OutputMode.Replace && Verified ? Result!.Backup! : Source.Path;
    public static MediaJob New(MediaInput source, Preset preset) =>
        new(Guid.NewGuid().ToString("N"),source,preset.Validate().Options,preset.Name,Units.Now,Updated: Units.Now);
}
public sealed record MediaEvent(string Id, int Percent, string Stage, MediaJob? Job = null);
public sealed record ImportProblem(string Path, string Code);
public sealed record ImportResult(IReadOnlyList<MediaInput> Files, IReadOnlyList<ImportProblem> Problems,
    int Reused, int Skipped, int ProblemCount);
public sealed record BatchSummary(int Processed, int Failed, int Cancelled, long Saved, long OutputBytes, int Pending);
public sealed record MediaStats(long Completed, long Before, long After, long Failed)
{
    public long Difference => Before-After;
}
