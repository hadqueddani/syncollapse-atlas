using System.Globalization;
using Atlas.Core;

namespace Atlas.Optimizer;

/// <summary>Only typed fields reach the tool. User presets cannot supply arbitrary switches or filter text.</summary>
public static class EncodeCommand
{
    static string N(int x)=>x.ToString(CultureInfo.InvariantCulture);
    internal static string[] Reserved(MediaInput source,Recipe r,string codec,StagingFile temp,int threads)
    {
        // Only the new, still-open, ID-checked scratch file can receive output from this command.
        temp.RequireOwned();
        return Arguments(source,r,codec,temp.Path,threads,"-y");
    }

    public static string[] Create(MediaInput source,Recipe r,string codec,string temp,int threads)
        => Arguments(source,r,codec,temp,threads,"-n");

    static string[] Arguments(MediaInput source,Recipe r,string codec,string temp,int threads,string policy)
    {
        var m=source.Info;
        string n=N(Math.Clamp(threads,1,8));
        List<string> a=["-nostdin","-hide_banner","-v","error","-xerror",policy,"-max_alloc","536870912",
            "-progress","pipe:1","-nostats","-filter_threads",n,"-filter_complex_threads",n,
            "-threads",n,..LocalInput.Read(source.Path,m)];
        if(r.Strip) a.AddRange(["-map_metadata","-1","-map_chapters","-1"]);
        else a.AddRange(["-map_metadata","0"]);
        string muxer;
        if(m.Family==Family.Image)
        {
            a.AddRange(["-map","0:V:0","-an","-c:v",codec,"-threads:v",n]);
            var filters=new List<string>();
            var (w,h)=NativeImages.Fit(m.Width,m.Height,r.MaxEdge);
            if(w!=m.Width || h!=m.Height)filters.Add($"scale={N(w)}:{N(h)}:flags=lanczos");
            if(m.Frames<=1)a.AddRange(["-frames:v","1"]);
            if(r.Format=="gif")
            {
                if(r.FlattenAlpha)filters.Add("format=rgb24");
                filters.Add("split[p][q];[p]palettegen=reserve_transparent=1:stats_mode=single[palette];[q][palette]paletteuse=new=1:alpha_threshold=128");
                a.AddRange(["-loop",N(m.Timeline?.Loops??-1)]);
                if(m.Timeline is { } t)a.AddRange(["-fps_mode","passthrough","-final_delay",N(t.LastDelay)]);
            }
            if(filters.Count!=0)a.AddRange(["-vf",string.Join(",",filters)]);
            bool alpha=m.Alpha&&!r.FlattenAlpha;
            switch(r.Format)
            {
                case "jpg":a.AddRange(["-q:v",N(2+(100-r.Quality)*29/99),"-pix_fmt","yuvj444p"]);break;
                case "png":a.AddRange(["-pix_fmt",alpha?"rgba":"rgb24","-compression_level",N(r.Compression),"-pred","mixed"]);break;
                case "webp":a.AddRange(["-lossless",r.Lossless?"1":"0","-quality",N(r.Quality),"-pix_fmt",alpha?"bgra":"bgr0"]);break;
                case "avif":a.AddRange(["-still-picture","1","-b:v","0","-crf",N((100-r.Quality)*63/99),
                    "-cpu-used","6","-pix_fmt","yuv444p"]);break;
                case "bmp":a.AddRange(["-pix_fmt","bgr24"]);break;
                case "tiff":a.AddRange(["-pix_fmt",alpha?"rgba":"rgb24","-compression_algo","deflate"]);break;
                case "tga":a.AddRange(["-pix_fmt",alpha?"bgra":"bgr24","-rle","1"]);break;
            }
            muxer=r.Format is "avif" or "gif" ? r.Format:"image2";
            if(muxer=="image2")a.AddRange(["-update","1"]);
        }
        else
        {
            if(m.Family==Family.Video)
            {
                a.AddRange(["-map","0:V:0","-c:v",codec,"-threads:v",n]);
                Video(a,r,m,codec,n);
                if(r.Format is "mp4" or "mov") a.AddRange(["-movflags","+faststart"]);
                if(r.Format is "mp4" or "mov" && r.Codec=="H.265")a.AddRange(["-tag:v","hvc1"]);
            }
            if(m.AudioTracks>0 && MediaRules.AudioFormat(r)!="remove") Audio(a,r,m,n);
            else a.Add("-an");
            if(m.Family==Family.Audio) a.Add("-vn");
            muxer=r.Format switch { "m4a"=>"ipod","aac"=>"adts","mkv"=>"matroska",_=>r.Format };
        }
        a.AddRange(["-f",muxer,temp]);
        return a.ToArray();
    }

    static void Audio(List<string> a, Recipe r,MediaInfo m,string threads)
    {
        string fmt=MediaRules.AudioFormat(r);
        a.AddRange(["-map","0:a:0"]);
        if(fmt=="copy"){a.AddRange(["-c:a","copy"]);return;}
        string encoder=AudioEncoder(m,fmt);
        a.AddRange(["-c:a",encoder,"-threads:a",threads]);
        if(fmt is not ("wav" or "flac"))a.AddRange(["-b:a",N(r.AudioKbps)+"k"]);
        if(fmt=="flac")a.AddRange(["-compression_level",N(r.Compression)]);
        int rate=MediaRules.Rate(m,r);
        if(rate>0)a.AddRange(["-ar",N(rate)]);
        int channels=r.Channels switch{ChannelMode.Mono=>1,ChannelMode.Stereo=>2,_=>m.Channels};
        if(channels>0)a.AddRange(["-ac",N(channels)]);
        if(r.Normalize)a.AddRange(["-af","loudnorm=I=-16:TP=-1.5:LRA=11"]);
    }

    public static string AudioEncoder(MediaInfo m,string format) => format=="wav"? m.Codec switch
    {
        "pcm_f32le" or "pcm_f32be"=>"pcm_f32le","pcm_f64le" or "pcm_f64be"=>"pcm_f64le",
        _ when m.Depth>24=>"pcm_s32le", _ when m.Depth>16=>"pcm_s24le", _=>"pcm_s16le"
    }:Formats.SoundEncoder(format);

    static void Video(List<string> a,Recipe r,MediaInfo m,string codec,string threads)
    {
        bool exact=r.Codec is "FFV1" or "QTRLE";
        bool alpha=m.Alpha && !r.FlattenAlpha;
        var (w,h)=NativeImages.Fit(m.Width,m.Height,r.MaxEdge,!exact);
        var filters=new List<string>();
        if(w!=m.Width||h!=m.Height)filters.Add($"scale={N(w)}:{N(h)}:flags=lanczos");
        if(r.Fps>0)filters.Add("fps="+r.Fps.ToString(CultureInfo.InvariantCulture));
        if(filters.Count>0)a.AddRange(["-vf",string.Join(",",filters)]);
        a.AddRange(["-fps_mode","passthrough"]);
        if(r.Codec=="QTRLE")a.AddRange(["-pix_fmt",alpha?"argb":"rgb24"]);
        else if(r.Codec=="FFV1")
        {
            a.AddRange(["-level","3","-slicecrc","1"]);
            if(alpha)a.AddRange(["-pix_fmt","bgra"]);
        }
        else a.AddRange(["-pix_fmt",alpha?"yuva420p":"yuv420p"]);
        if(exact)return;
        string speed=r.Speed switch { Speed.Fast=>"fast",Speed.Slow=>"slow",_=>"medium" };
        bool cq=r.Rate==RateControl.Quality;
        string qp=N(r.Crf);
        if(!cq)a.AddRange(["-b:v",N(MediaRules.VideoBudget(m,r))+"k"]);
        if(codec is "libx264" or "libx265")
        {
            a.AddRange(["-preset",speed]);
            if(cq)a.AddRange(["-crf",qp]);
            if(codec=="libx265")a.AddRange(["-x265-params",$"pools=none:frame-threads={threads}:log-level=error"]);
        }
        else if(codec=="libopenh264")
        {
            string profile=r.Speed switch {Speed.Fast=>"constrained_baseline",Speed.Slow=>"high",_=>"main"};
            a.AddRange(["-allow_skip_frames","0","-profile:v",profile,"-rc_mode",cq?"quality":"bitrate"]);
            if(cq)
            {
                string bound=N(Math.Clamp(r.Crf,1,51));
                string cap=N((int)Math.Clamp(m.Width*(double)m.Height*Math.Max(m.Fps,24)*.3/1000,512,200000))+"k";
                a.AddRange(["-qmin",bound,"-qmax",bound,"-b:v",cap]);
            }
        }
        else if(codec=="libkvazaar")
        {
            string args=$"preset={speed},threads={threads},owf=1";
            if(cq){a.AddRange(["-b:v","0"]);args+=",qp="+qp;}
            a.AddRange(["-kvazaar-params",args]);
        }
        else if(codec is "libvpx" or "libvpx-vp9" or "libaom-av1")
        {
            if(cq)
            {
                string upper=codec=="libvpx"?N((int)Math.Clamp(m.PixelsCount*Math.Max(24,m.Fps)*.5/1000,256,100000))+"k":"0";
                a.AddRange(["-crf",N(Math.Max(codec=="libvpx"?4:0,r.Crf)),"-b:v",upper]);
            }
            string cpu=r.Speed switch{Speed.Fast=>"8",Speed.Slow=>"2",_=>"5"};
            a.AddRange(["-cpu-used",cpu]);
            if(codec!="libaom-av1")a.AddRange(["-deadline","good"]);
            if(codec!="libvpx")a.AddRange(["-row-mt","1"]);
            if(alpha)a.AddRange(["-auto-alt-ref","0"]);
        }
        else if(codec=="libsvtav1")
        {
            if(cq)a.AddRange(["-crf",qp]);
            a.AddRange(["-preset",r.Speed switch{Speed.Fast=>"12",Speed.Slow=>"4",_=>"8"},"-svtav1-params","lp="+threads]);
        }
        else if(codec.EndsWith("_nvenc",StringComparison.Ordinal))
        {
            a.AddRange(["-preset",r.Speed switch{Speed.Fast=>"p2",Speed.Slow=>"p6",_=>"p4"}]);
            if(cq)a.AddRange(["-rc","constqp","-qp",qp]);
        }
        else if(codec.EndsWith("_qsv",StringComparison.Ordinal))
        {
            a.AddRange(["-preset",speed]);
            if(cq)a.AddRange(["-global_quality",N(Math.Max(1,r.Crf))]);
        }
        else if(codec.EndsWith("_amf",StringComparison.Ordinal))
        {
            a.AddRange(["-quality",r.Speed switch{Speed.Fast=>"speed",Speed.Slow=>"quality",_=>"balanced"}]);
            if(cq)a.AddRange(["-rc","cqp","-qp_i",qp,"-qp_p",qp]);
        }
        else if(codec.EndsWith("_mf",StringComparison.Ordinal))
        {
            a.AddRange(["-hw_encoding","0"]);
            if(cq)a.AddRange(["-rate_control","quality","-quality",N(100-r.Crf*99/51)]);
        }
        else throw new MediaException("unavailable");
    }
}
