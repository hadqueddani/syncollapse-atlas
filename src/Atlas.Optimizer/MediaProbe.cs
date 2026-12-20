using System.Globalization;
using System.Text.Json;
using Atlas.Infrastructure;

namespace Atlas.Optimizer;

public static class LocalInput
{
    // Explicit demuxers prevent following playlists or interpreting a literal filename as a sequence.
    public static string[] Arguments(string path,string format,bool webmAlpha=false)
    {
        string demuxer=format switch
        {
            "png"=>"png_pipe","jpg"=>"jpeg_pipe","tiff"=>"tiff_pipe","bmp"=>"bmp_pipe","exr"=>"exr_pipe",
            "webp"=>"webp_pipe","hdr"=>"hdr_pipe","tga"=>"image2","avif" or "m4a" or "mov" or "mp4"=>"mov",
            "opus" or "ogg"=>"ogg","mkv" or "webm"=>"matroska",
            "gif" or "apng" or "aiff" or "wav" or "flac" or "mp3" or "aac" or "avi"=>format,
            _=>throw new MediaException("format")
        };
        List<string> args=["-protocol_whitelist","file","-f",demuxer];
        if(demuxer=="gif")args.AddRange(["-min_delay","0","-ignore_loop","1"]);
        if(demuxer=="image2")args.AddRange(["-pattern_type","none"]);
        if(demuxer=="mov")args.AddRange(["-enable_drefs","0","-use_absolute_path","0"]);
        if(webmAlpha) args.AddRange(["-c:v","libvpx-vp9"]);
        args.AddRange(["-i",SafeFileSystem.ExistingFile(path)]);
        return args.ToArray();
    }
    public static string[] Read(string path,MediaInfo info) =>
        Arguments(path,info.Format,info.Alpha && info.Codec=="vp9" && info.Format is "webm" or "mkv");
}

public sealed class MediaProbe(ToolProcess tools)
{
    static readonly Dictionary<string,string[]> ImageCodecs=new(StringComparer.Ordinal)
    {
        ["png"]=["png","apng"], ["apng"]=["apng"], ["webp"]=["webp"], ["jpg"]=["mjpeg"],
        ["tiff"]=["tiff"], ["tga"]=["targa"], ["gif"]=["gif"], ["bmp"]=["bmp"], ["avif"]=["av1"],
        ["hdr"]=["hdr"], ["exr"]=["exr"]
    };
    public async Task<MediaInfo> InspectAsync(string file, Capabilities caps, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        string path=SafeFileSystem.ExistingFile(file);
        string ext=Formats.Suffix(path);
        var family=Formats.Category(ext) ?? throw new MediaException("format");
        if(new FileInfo(path).Length<8) throw new MediaException("corrupt");
        if(family==Family.Image && NativeImages.CanRead(ext))
        {
            var info=NativeImages.Inspect(path,ext);
            if(info.Width<=0 || info.Height<=0)throw new MediaException("corrupt");
            if(info.Frames<=1)return info;
            if(ext=="png")ext="apng";
            if(ext=="webp")return info;
        }
        var probe=caps.Tools?.FFprobe ?? throw new MediaException("engine");
        var header=await tools.RunAsync(probe,
            ["-v","error","-max_alloc","536870912","-threads","1","-show_entries",
            "format=format_name,duration,bit_rate:stream=index,codec_type,codec_name,pix_fmt,width,height,color_space,color_transfer,color_primaries,duration,avg_frame_rate,nb_frames,bit_rate,sample_rate,channels,bits_per_sample,bits_per_raw_sample,channel_layout:stream_tags=alpha_mode,ALPHA_MODE,rotate:stream_disposition=attached_pic:stream_side_data=rotation,side_data_type",
            "-of","json",..LocalInput.Arguments(path,ext)],ct,TimeSpan.FromMinutes(2));
        header.Require("corrupt");
        using var doc=JsonDocument.Parse(header.Text);
        if(!doc.RootElement.TryGetProperty("streams",out var streams) || streams.GetArrayLength() is 0 or >128)
            throw new MediaException("corrupt");
        var container=doc.RootElement.GetProperty("format");
        var list=streams.EnumerateArray().ToArray();
        var video=list.Where(x=>Text(x,"codec_type")=="video" && !Attached(x)).ToArray();
        var sound=list.Where(x=>Text(x,"codec_type")=="audio").ToArray();
        var primary=family==Family.Audio ? sound.FirstOrDefault():video.FirstOrDefault();
        string codec=Text(primary,"codec_name");
        if(codec.Length==0 || codec=="unknown" || family==Family.Audio && video.Length>0 ||
            family==Family.Image && !ImageCodecs[ext].Contains(codec) || ext=="opus" && codec!="opus")
            throw new MediaException("mismatch");
        var audio=sound.FirstOrDefault();
        string pix=Text(primary,"pix_fmt");
        double seconds=Number(container,"duration");
        if(seconds<=0)seconds=Number(primary,"duration");
        // ADTS has no reliable duration tag. VBR (especially silence) defeats bitrate-based estimates.
        if(ext=="aac")
        {
            long end=0;
            var measured=await tools.RunAsync(caps.RequireTool(),
                ["-v","error","-nostdin","-xerror","-threads","1","-filter_threads","1","-progress","pipe:1",
                    ..LocalInput.Arguments(path,ext),"-map","0:a:0","-threads","1","-f","null","-"],ct,progress:line=>
            {
                if(line.StartsWith("out_time_us=",StringComparison.Ordinal) &&
                    long.TryParse(line.AsSpan(12),CultureInfo.InvariantCulture,out long us))end=Math.Max(end,us);
            });
            measured.Require("corrupt");
            if(end<=0)throw new MediaException("corrupt");
            seconds=end/1e6;
        }
        if(seconds<0 || seconds>31536000)throw new MediaException("corrupt");
        int w=(int)Number(primary,"width"),h=(int)Number(primary,"height");
        if(family!=Family.Audio && (w<=0 || h<=0 || w>131072 || h>131072))throw new MediaException("corrupt");
        string layout=Text(audio,"channel_layout");
        string transfer=Text(primary,"color_transfer");
        string space=Text(primary,"color_space");
        string primaries=Text(primary,"color_primaries");
        var color=string.Join(" / ",new[]{space,transfer,primaries}.Where(x=>x.Length>0));
        bool hdr=ext is "exr" or "hdr" || transfer is "smpte2084" or "arib-std-b67" || pix.Contains("f32");
        bool alpha=pix is "rgba" or "bgra" or "argb" or "abgr" || pix.StartsWith("yuva",StringComparison.Ordinal) ||
            pix.StartsWith("gbrap",StringComparison.Ordinal) || pix.StartsWith("ya",StringComparison.Ordinal) ||
            pix.StartsWith("rgba",StringComparison.Ordinal) || pix.StartsWith("bgra",StringComparison.Ordinal);
        bool rotated=false;
        if(primary.TryGetProperty("tags",out var tags))
        {
            alpha|=Number(tags,"alpha_mode")==1 || Number(tags,"ALPHA_MODE")==1;
            rotated=Number(tags,"rotate")!=0;
        }
        bool profile=false;
        if(primary.TryGetProperty("side_data_list",out var side))
            foreach(var entry in side.EnumerateArray())
            {
                rotated|=Number(entry,"rotation")!=0;
                profile|=Text(entry,"side_data_type").Contains("ICC",StringComparison.OrdinalIgnoreCase);
            }
        int depth=(int)Math.Max(Number(primary,"bits_per_raw_sample"),Number(primary,"bits_per_sample"));
        if(depth==0 && family!=Family.Audio)
            depth=pix.Contains("16") || pix.Contains("48") || pix.Contains("64")?16:
                pix.Contains("p10")?10:pix.Contains("p12")?12:8;
        var timeline=ext=="gif"?GifTiming.Read(path,ct):null;
        int frames=timeline?.Frames??(int)Number(primary,"nb_frames");
        if(ext is "gif" or "apng" && frames==0)frames=2;
        if(ext=="avif" && video.Length>1)alpha=true;
        if(family==Family.Image && frames<1)frames=1;
        double fps=family==Family.Image && frames<=1?0:Rate(Text(primary,"avg_frame_rate"));
        if(family==Family.Image && frames<=1)seconds=0;
        long bitrate=(long)Number(primary,"bit_rate");
        if(ext=="aac")bitrate=(long)(new FileInfo(path).Length*8d/seconds);
        if(bitrate==0 && seconds>0)bitrate=(long)Number(container,"bit_rate");
        if(bitrate<=0 && seconds>0)bitrate=(long)(new FileInfo(path).Length*8d/seconds);
        return new(family,ext,codec,w,h,seconds,fps,bitrate,(int)Number(audio,"sample_rate"),(int)Number(audio,"channels"),
            depth,Text(audio,"codec_name"),pix,alpha,color,profile,hdr,frames,sound.Length,list.Length-sound.Length-video.Length,
            rotated,layout,VisualTracks:video.Length,Timeline:timeline);
    }

    static bool Attached(JsonElement item) => item.TryGetProperty("disposition",out var d) && Number(d,"attached_pic")==1;
    static string Text(JsonElement item,string key)=>item.ValueKind==JsonValueKind.Object &&
        item.TryGetProperty(key,out var v) ? v.ToString() : "";
    static double Number(JsonElement item,string key)=>double.TryParse(Text(item,key),CultureInfo.InvariantCulture,out var n)
        && double.IsFinite(n) ? n : 0;
    static double Rate(string value)
    {
        var split=value.Split('/');
        if(split.Length==2 && double.TryParse(split[0],CultureInfo.InvariantCulture,out double a) &&
           double.TryParse(split[1],CultureInfo.InvariantCulture,out double b) && b>0 && a>0 && a/b<100000)
            return a/b;
        return 0;
    }
}
