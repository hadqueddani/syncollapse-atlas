namespace Atlas.Optimizer;

public static class Formats
{
    public static readonly int[] Rates = [0,8000,11025,12000,16000,22050,24000,32000,44100,48000,88200,96000,176400,192000];
    public static readonly string[] VideoCodecs = ["H.264","H.265","VP8","VP9","AV1","QTRLE","FFV1"];
    public static string[] Codecs(string format) => format switch
    {
        "mp4" => ["H.264","H.265","AV1"],
        "webm" => ["VP8","VP9","AV1"],
        "mov" => ["H.264","H.265","QTRLE"],
        "mkv" => ["H.264","H.265","VP8","VP9","AV1","FFV1"],
        "avi" => ["H.264","FFV1"],
        _ => []
    };
    public static string[] Outputs(Family family) => family switch
    {
        Family.Image => ["png","jpg","webp","avif","bmp","tiff","tga","gif"],
        Family.Audio => ["wav","flac","ogg","mp3","m4a","aac","opus"],
        Family.Video => ["mp4","webm","mov","mkv","avi"],
        _ => []
    };
    public static readonly string[] Extensions = Enum.GetValues<Family>().SelectMany(Outputs)
        .Concat(["jpeg","tif","hdr","exr","apng","aif","aiff","m4v"]).ToArray();
    public static string Suffix(string name) => Path.GetExtension(name).TrimStart('.').ToLowerInvariant() switch
    {
        "tif" => "tiff", "jpeg" => "jpg", "m4v" => "mp4", "aif" => "aiff", var x=>x
    };
    public static Family? Category(string ext) => ext switch
    {
        "png" or "apng" or "jpg" or "webp" or "bmp" or "avif" or "gif" or "tiff" or "tga" or "hdr" or "exr" => Family.Image,
        "wav" or "flac" or "mp3" or "m4a" or "aac" or "opus" or "ogg" or "aiff" => Family.Audio,
        "mp4" or "webm" or "mov" or "mkv" or "avi" => Family.Video,
        _ => null
    };
    public static string ImageEncoder(string ext) => ext switch
    {
        "png"=>"png", "jpg"=>"mjpeg", "webp"=>"libwebp", "avif"=>"libaom-av1", "bmp"=>"bmp",
        "tiff"=>"tiff", "tga"=>"targa", "gif"=>"gif", _=>throw new MediaException("format")
    };
    public static string SoundEncoder(string ext) => ext switch
    {
        "mp3"=>"libmp3lame", "ogg"=>"libvorbis", "m4a" or "aac"=>"aac", "opus"=>"libopus",
        "wav"=>"pcm_s16le","flac"=>"flac",_=>throw new MediaException("format")
    };
    public static string VideoId(string codec) => codec switch
    {
        "H.264"=>"h264","H.265"=>"hevc","AV1"=>"av1","VP8"=>"vp8","VP9"=>"vp9","QTRLE"=>"qtrle","FFV1"=>"ffv1",
        _=>throw new MediaException("format")
    };
    public static string[] Software(string codec) => codec switch
    {
        "H.264"=>["libx264","libopenh264","h264_mf"],"H.265"=>["libx265","libkvazaar","hevc_mf"],
        "AV1"=>["libaom-av1","libsvtav1"],"VP8"=>["libvpx"],"VP9"=>["libvpx-vp9"],
        "QTRLE"=>["qtrle"], "FFV1"=>["ffv1"], _=>[]
    };
    public static string[] Hardware(string codec) => codec is "H.264" or "H.265" or "AV1"
        ? new[]{"nvenc","qsv","amf"}.Select(s=>VideoId(codec)+"_"+s).ToArray() : [];
}

public static class Presets
{
    public static IReadOnlyList<Preset> BuiltIn { get; } = Array.AsReadOnly<Preset>(
    [
        new("Game Textures", new(Family.Image,"png",MaxEdge:2048,Lossless:true)),
        new("UI Images", new(Family.Image,"png",Lossless:true,Compression:9)),
        new("Web Optimized", new(Family.Image,"webp",Quality:82,MaxEdge:1920,Strip:true)),
        new("Game Music", new(Family.Audio,"flac")),
        new("Sound Effects", new(Family.Audio,"wav")),
        new("Voice Lines", new(Family.Audio,"opus",AudioKbps:72,SampleRate:48000,Channels:ChannelMode.Mono)),
        new("Ambience", new(Family.Audio,"ogg",AudioKbps:160)),
        new("Gameplay Recording", new(Family.Video,"mp4",Crf:21,Speed:Speed.Fast)),
        new("Cinematic Video", new(Family.Video,"mkv",Codec:"H.265",Crf:18,Speed:Speed.Slow,AudioKbps:256)),
        new("Maximum Compression", new(Family.Image,"webp",Quality:65,MaxEdge:1536,Strip:true)),
        new("Maximum Compression · Audio", new(Family.Audio,"opus",AudioKbps:80)),
        new("Maximum Compression · Video", new(Family.Video,"webm",Codec:"AV1",Crf:36,Speed:Speed.Slow,AudioKbps:96)),
        new("Lossless Optimization", new(Family.Image,"png",Lossless:true,Compression:9)),
        new("Lossless Optimization · Audio", new(Family.Audio,"flac",Compression:8)),
        new("Lossless Optimization · Video", new(Family.Video,"mkv",Codec:"FFV1",Sound:VideoAudio.Copy,Device:DeviceChoice.Cpu)),
        new("Custom", new(Family.Image,"webp",Quality:90)),
        new("Custom · Audio", new(Family.Audio,"mp3",AudioKbps:192)),
        new("Custom · Video", new(Family.Video,"mp4"))
    ]);
    public static Preset Default(MediaInput media) => media.Info.Family switch
    {
        Family.Audio=>BuiltIn[3],
        Family.Video when media.Info.Alpha=>BuiltIn[7] with { Name="Alpha · MOV", Options=new(Family.Video,"mov",Codec:"QTRLE") },
        Family.Video=>BuiltIn[7],
        _ when media.Info.Frames>1=>new("Animated GIF",new(Family.Image,"gif")),
        _=>BuiltIn[12]
    };
}
