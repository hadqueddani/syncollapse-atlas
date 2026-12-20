using System.Diagnostics;
using System.Globalization;
using Atlas.Core;
using Atlas.Infrastructure;

namespace Atlas.Optimizer;

public sealed class MediaEncoder(ToolProcess tools,MediaProbe probe,MediaViews views)
{
    public async Task<MediaResult> ProduceAsync(MediaJob job,string temp,MediaSettings settings,Capabilities caps,
        Action<int,string> progress,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var owned=new StagingFile(temp);
        return await ProduceAsync(job,owned,settings,caps,progress,ct);
    }

    internal async Task<MediaResult> ProduceAsync(MediaJob job,StagingFile owned,MediaSettings settings,Capabilities caps,
        Action<int,string> progress,CancellationToken ct)
    {
        var temp=owned.Path;
        var watch=Stopwatch.StartNew();
        var source=job.Source;
        var settingsForFile=job.Options;
        var info=source.Info;
        string encoder;
        bool fallback=false;
        long limit=settings.MaxPixelsMi*Units.MiB;
        double? psnr=null;
        bool same=false;
        SoundAnalysis? sound=null;
        string? metric=null,pcm=null;
        var engine=caps.Version;
        var native=MediaRules.Native(source,settingsForFile);
        if(native)
        {
            engine="SkiaSharp 3.119.4";
            encoder=settingsForFile.Format;
            progress(15,"encoding");
            NativeImages.Encode(source.Path,owned.Writer,settingsForFile,limit,ct);
        }
        else
        {
            var cpu=info.Family==Family.Video ? caps.Cpu(settingsForFile.Codec):null;
            var gpu=info.Family==Family.Video && settingsForFile.Device!=DeviceChoice.Cpu ? caps.Gpu(settingsForFile.Codec):null;
            encoder=info.Family switch
            {
                Family.Video=>gpu??cpu??throw new MediaException("unavailable"),
                Family.Audio=>EncodeCommand.AudioEncoder(info,settingsForFile.Format),
                _=>Formats.ImageEncoder(settingsForFile.Format)
            };
            async Task Encode(string name)
            {
                progress(8,"encoding");
                owned.RequireOwned();
                var args=EncodeCommand.Reserved(source,settingsForFile,name,owned,settings.Threads);
                var response=await tools.RunAsync(caps.RequireTool(),args,ct,progress:line=>
                {
                    if(info.Duration>0 && line.StartsWith("out_time_us=",StringComparison.Ordinal) &&
                        long.TryParse(line.AsSpan(12),NumberStyles.Integer,CultureInfo.InvariantCulture,out long us))
                        progress(8+(int)Math.Clamp(60*us/(1e6*info.Duration),0,60),"encoding");
                });
                response.Require("encode");
            }
            try{await Encode(encoder);}
            catch (MediaException e) when(gpu!=null && cpu!=null && settingsForFile.Device==DeviceChoice.Auto &&
                e.Code is "encode" or "unsupported" or "unavailable")
            {
                ct.ThrowIfCancellationRequested();
                owned.RequireOwned();
                owned.Writer.SetLength(0);
                fallback=true;
                encoder=cpu;
                await Encode(cpu);
            }
        }
        ct.ThrowIfCancellationRequested();
        owned.RequireOwned();
        owned.Dispose();
        progress(70,"verifying");
        var staged=SafeFileSystem.ExistingFile(temp);
        await using var guard=Streams.Read(staged);
        if(owned.Identity!=StagingFile.Identify(guard.SafeFileHandle))throw new MediaException("unsafe");
        if(guard.Length==0)throw new MediaException("empty");
        var output=await probe.InspectAsync(staged,caps,ct);
        CheckOutput(info,output,settingsForFile);
        if(native)
        {
            (psnr,same)=NativeImages.Verify(source.Path,temp,info,output,limit,ct);
            if(info.Width==output.Width && info.Height==output.Height)
            {
                metric="BGRA8 · all pixels";
                if(!same && (source.Texture is TextureUse.Mask or TextureUse.Normal or TextureUse.Linear ||
                    settingsForFile.Lossless && settingsForFile.Format=="png" && !settingsForFile.FlattenAlpha && settingsForFile.KeepProfile))
                    throw new MediaException("lossless");
            }
        }
        else
        {
            // Lossless PCM transfers are verified by decoding and comparing every sample, independently of container tags.
            if(info.Family==Family.Audio && settingsForFile.Format is "wav" or "flac" &&
                !settingsForFile.Normalize && settingsForFile.Channels==ChannelMode.Original &&
                info.SampleRate==output.SampleRate && (info.Codec is "alac" or "flac" ||
                info.Codec.StartsWith("pcm_",StringComparison.Ordinal)))
            {
                var format=info.Codec.StartsWith("pcm_f",StringComparison.Ordinal)?"pcm_f64le":"pcm_s32le";
                pcm=await PcmDigestAsync(source.Path,info,format,caps,ct);
                if(pcm!=await PcmDigestAsync(staged,output,format,caps,ct))throw new MediaException("lossless");
                metric="PCM · "+format+" · SHA-256";
            }
            else await DecodeAsync(staged,output,caps,settings.Threads,ct);
            if(info.Family!=Family.Audio)
            {
                try
                {
                    double position=info.Family==Family.Video ? Math.Max(0,Math.Min(info.Duration,output.Duration)*.5) : 0;
                    var edge=Math.Min(512,Math.Max(output.Width,output.Height));
                    var before=await views.FrameAsync(source.Path,info,caps,position,edge,ct);
                    var after=await views.FrameAsync(staged,output,caps,position,edge,ct);
                    if(before.Width==after.Width && before.Height==after.Height)
                    {
                        (psnr,same)=NativeImages.Compare(before.Bgra,after.Bgra,ct);
                        metric=FormattableString.Invariant($"BGRA8 · {before.Width}x{before.Height} · t={position:0.###}s");
                    }
                }
                catch(Exception ex) when(ex is IOException or MediaException or TimeoutException)
                { /* A sampled comparison is optional. The full decode above is mandatory. */ }
            }
        }
        progress(88,"measuring");
        if(info.Family==Family.Audio)
            sound=(await views.WaveAsync(staged,output,caps,ct)).Statistics;
        string hash=await Streams.HashAsync(staged,ct);
        return new(temp,guard.Length,hash,output,watch.ElapsedMilliseconds,encoder,Fallback:fallback,
            Psnr:psnr,IdenticalPixels:same,Audio:sound,Metric:metric,Engine:engine,PcmSha256:pcm);
    }

    internal async Task<string> PcmDigestAsync(string path,MediaInfo audio,string codec,Capabilities caps,CancellationToken ct)
    {
        var result=await tools.RunAsync(caps.RequireTool(),
            ["-v","error","-nostdin","-xerror","-max_alloc","536870912","-threads","1","-filter_threads","1",
                ..LocalInput.Read(path,audio),"-map","0:a:0","-threads","1","-c:a",codec,
                "-f","hash","-hash","sha256","pipe:1"],ct,maximum:256);
        result.Require("verify");
        var value=result.Text.Trim();
        if(!value.StartsWith("SHA256=",StringComparison.OrdinalIgnoreCase) || value.Length!=71 ||
            !value[7..].All(char.IsAsciiHexDigit) || value[7..].Equals(
                Convert.ToHexString(System.Security.Cryptography.SHA256.HashData([])),StringComparison.OrdinalIgnoreCase))
            throw new MediaException("verify");
        return value[7..].ToLowerInvariant();
    }

    public async Task DecodeAsync(string staged,MediaInfo media,Capabilities caps,int threads,CancellationToken ct)
    {
        bool wrote=false;
        List<string> args=["-v","error","-nostdin","-xerror","-max_alloc","536870912","-threads",
            Math.Clamp(threads,1,8).ToString(CultureInfo.InvariantCulture),"-filter_threads","1","-progress","pipe:1",
            ..LocalInput.Read(staged,media)];
        if(media.Family!=Family.Audio)args.AddRange(["-map","0:V:0"]);
        if(media.AudioTracks>0)args.AddRange(["-map","0:a:0"]);
        args.AddRange(["-threads","1","-f","null","-"]);
        var check=await tools.RunAsync(caps.RequireTool(),args,ct,progress:line=>
        {
            if((line.StartsWith("frame=",StringComparison.Ordinal)&&long.TryParse(line.AsSpan(6),out long n)&&n>0) ||
                (media.Family==Family.Audio && line.StartsWith("out_time_us=",StringComparison.Ordinal) &&
                long.TryParse(line.AsSpan(12),out long us) && us>0))wrote=true;
        });
        check.Require("verify");
        if(!wrote) throw new MediaException("verify");
    }

    public static void CheckOutput(MediaInfo source,MediaInfo output,Recipe options)
    {
        if(source.Family!=output.Family || options.Format!=output.Format)throw new MediaException("mismatch");
        if(source.Family!=Family.Audio)
        {
            bool even=source.Family==Family.Video && options.Codec is not ("QTRLE" or "FFV1");
            var (w,h)=NativeImages.Fit(source.Width,source.Height,options.MaxEdge,even);
            if(output.Width!=w || output.Height!=h || output.Frames<1 && source.Family==Family.Image)
                throw new MediaException("geometry");
            if(source.Alpha && !options.FlattenAlpha && !output.Alpha)throw new MediaException("alpha");
            if(source.Profile && options.KeepProfile && !output.Profile)throw new MediaException("profile");
            if(source.Family==Family.Video && output.Codec!=Formats.VideoId(options.Codec))throw new MediaException("mismatch");
            if(source.Family==Family.Image && source.Frames>1 && (output.Frames!=source.Frames ||
                source.Timeline!=output.Timeline))throw new MediaException("animated");
            if(source.Depth>8 && output.Depth<source.Depth)throw new MediaException("precision");
            if(source.Family==Family.Video && options.Fps>0 && Math.Abs(output.Fps-(double)options.Fps)>.1)
                throw new MediaException("fps");
        }
        if(source.Family==Family.Video && options.Sound==VideoAudio.Remove)
        {
            if(output.AudioTracks!=0)throw new MediaException("tracks");
        }
        else if(source.AudioTracks>0 && (output.AudioTracks!=1 || output.Channels!=(options.Channels switch
            {ChannelMode.Stereo=>2,ChannelMode.Mono=>1,_=>source.Channels}) || output.SampleRate!=MediaRules.Rate(source,options)))
            throw new MediaException("channels");
        if(output.AudioTracks>0)
        {
            var expected=MediaRules.AudioFormat(options) switch
            {
                "copy"=>source.AudioCodec, "wav"=>EncodeCommand.AudioEncoder(source,"wav"), "ogg"=>"vorbis",
                "m4a"=>"aac", var name=>name
            };
            if(output.AudioCodec!=expected)throw new MediaException("mismatch");
        }
        if(source.Duration>0)
        {
            double tolerance=source.Family==Family.Video ? Math.Max(.15,2/Math.Max(1,output.Fps)) :
                options.Format is "wav" or "flac" ? .015 : Math.Max(.12,2048d/Math.Max(8000,output.SampleRate));
            if(output.Duration<=0 || Math.Abs(source.Duration-output.Duration)>tolerance)
                throw new MediaException("duration");
        }
    }
}
