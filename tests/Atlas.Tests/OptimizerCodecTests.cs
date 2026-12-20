using Atlas.Infrastructure;
using Atlas.Optimizer;
using Xunit;

namespace Atlas.Tests;

public sealed class OptimizerCodecTests(ITestOutputHelper log)
{
    static CancellationToken Ct=>MediaLab.Token;
    readonly MediaSettings settings=new(Threads:2);
    async Task<MediaResult> Encode(MediaLab lab,string path,Capabilities caps,Recipe r,string suffix="")
    {
        var found=await lab.Catalog.AnalyzeAsync([path],caps,settings,Ct);
        Assert.True(found.Files.Count==1,"Input: "+Path.GetFileName(path)+" "+found.Problems.FirstOrDefault()?.Code);
        var input=found.Files.Single();
        var sourceHash=await Streams.HashAsync(path,Ct);
        MediaRules.Validate(input,r,OutputMode.External,caps,settings);
        var job=MediaJob.New(input,new("Encoder test",r));
        var encoder=new MediaEncoder(lab.Runner,lab.Probe,new(lab.Runner));
        var temp=Path.Combine(lab.Fixture.Destination,"Salida 春 "+suffix+Guid.NewGuid().ToString("N")+"."+r.Format);
        try
        {
            var result=await encoder.ProduceAsync(job,temp,settings,caps,(_,_)=>{},Ct);
            Assert.True(result.Bytes>0);
            Assert.Equal(sourceHash,await Streams.HashAsync(path,Ct));
            Assert.Equal(result.Sha256,await Streams.HashAsync(temp,Ct));
            Assert.Equal(r.Format,result.Info.Format);
            Assert.Equal(0,lab.Runner.Active);
            log.WriteLine($"{r.Format} {result.Encoder} {result.Bytes} B {result.Info.Description} · {result.ElapsedMs} ms");
            return result;
        }
        catch(Exception ex)
        {
            log.WriteLine("Error "+ex.GetType()+" "+ex.Message);
            if(File.Exists(temp))
            {
                var info=await lab.Runner.RunAsync(caps.RequireTool(),["-hide_banner","-v","info","-i",temp,"-f","null","-"],Ct);
                log.WriteLine(info.Diagnostic);
            }
            else if(input.Info.Family!=Family.Image || !MediaRules.Native(input,r))
            {
                var name=input.Info.Family switch
                {
                    Family.Audio=>EncodeCommand.AudioEncoder(input.Info,r.Format),
                    Family.Image=>Formats.ImageEncoder(r.Format),
                    _=>caps.Cpu(r.Codec)!
                };
                var args=EncodeCommand.Create(input,r,name,temp,2);
                log.WriteLine(string.Join(" ",args));
                var diagnosis=await lab.Runner.RunAsync(caps.RequireTool(),args,Ct);
                log.WriteLine(diagnosis.Diagnostic);
            }
            throw;
        }
    }
    async Task<Capabilities> Discover(MediaLab lab)
    {
        var caps=await new EngineDiscovery(lab.Runner).DetectAsync(MediaLab.Tools(),Ct);
        log.WriteLine("Active "+string.Join(" ",caps.Encoders.Order()));
        log.WriteLine("Outputs "+string.Join(" ",Enum.GetValues<Family>().SelectMany(caps.Available)));
        return caps;
    }

    [Fact]
    public async Task ImageFormatsRoundTrip()
    {
        using var lab=new MediaLab();
        var caps=await Discover(lab);
        string input=lab.Png(alpha:false);
        List<string> errors=[];
        foreach(string ext in Formats.Outputs(Family.Image))
        {
            try
            {
                var output=await Encode(lab,input,caps,new(Family.Image,ext,MaxEdge:128,Strip:true,FlattenAlpha:true,KeepProfile:false));
                Assert.Equal(128,output.Info.Width);
                if(ext is "tga" or "bmp" or "tiff" or "avif" or "webp" or "gif")
                    await Encode(lab,output.Path,caps,new(Family.Image,"png",MaxEdge:96,Strip:true,KeepProfile:false));
            }
            catch(Exception e){errors.Add(ext+" "+e.Message);}
        }
        Assert.True(errors.Count==0,string.Join('\n',errors));
    }

    [Fact]
    public async Task AudioFormatsAndWaveform()
    {
        using var lab=new MediaLab();
        var caps=await Discover(lab);
        string input=Path.Combine(lab.Fixture.Project,"Ritmo.wav");
        await lab.Generate(input,"-f","lavfi","-i","sine=duration=1.25:sample_rate=44100","-af","apad=pad_dur=0.7","-ac","2");
        List<string> errors=[];
        foreach(string ext in Formats.Outputs(Family.Audio))
        {
            try
            {
                var output=await Encode(lab,input,caps,new(Family.Audio,ext));
                Assert.Equal(2,output.Info.Channels);
                Assert.Equal(ext=="opus"?48000:44100,output.Info.SampleRate);
                Assert.NotNull(output.Audio);
                if(ext is "wav" or "flac")Assert.Equal(64,output.PcmSha256?.Length);
                else Assert.Null(output.PcmSha256);
                Assert.InRange(output.Audio.TrailingSeconds,.55,.85);
                Assert.InRange(output.Audio.PeakDb,-30,-12);
            }
            catch(Exception e){errors.Add(ext+" "+e.Message);}
        }
        var normalized=await Encode(lab,input,caps,new(Family.Audio,"wav",Channels:ChannelMode.Mono,SampleRate:32000,Normalize:true));
        Assert.Equal(1,normalized.Info.Channels);
        Assert.Null(normalized.PcmSha256);
        Assert.Equal(32000,normalized.Info.SampleRate);
        Assert.True(errors.Count==0,string.Join('\n',errors));
    }

    [Fact]
    public async Task LosslessAudioVerifiesSamplesAcrossBitDepths()
    {
        using var lab=new MediaLab();
        var caps=await Discover(lab);
        foreach(var codec in new[]{"pcm_s16le","pcm_s24le","pcm_s32le","pcm_f32le","pcm_f64le"})
        {
            string input=Path.Combine(lab.Fixture.Project,codec+".wav");
            await lab.Generate(input,"-f","lavfi","-i","sine=duration=0.54:sample_rate=48000","-c:a",codec);
            var wav=await Encode(lab,input,caps,new(Family.Audio,"wav"));
            Assert.Equal(codec,wav.Info.Codec);
            Assert.Equal(64,wav.PcmSha256?.Length);
            if(codec is "pcm_s16le" or "pcm_s24le")
            {
                var flac=await Encode(lab,input,caps,new(Family.Audio,"flac"));
                Assert.Equal(wav.PcmSha256,flac.PcmSha256);
                var restored=await Encode(lab,flac.Path,caps,new(Family.Audio,"wav"));
                Assert.Equal(flac.PcmSha256,restored.PcmSha256);
                Assert.Equal(codec,restored.Info.Codec);
            }
        }
    }

    [Fact]
    public async Task AnimatedGifConservesFramesAndTimingAndCannotBeFlattenedSilently()
    {
        using var lab=new MediaLab();
        var caps=await Discover(lab);
        string input=Path.Combine(lab.Fixture.Project,"Animado.gif");
        await lab.Generate(input,"-f","lavfi","-i","testsrc2=size=160x80:rate=10:duration=1.2","-loop","3","-final_delay","38");
        var src=Assert.Single((await lab.Catalog.AnalyzeAsync([input],caps,settings,Ct)).Files);
        Assert.Equal(12,src.Info.Frames);
        Assert.Equal("animated",Assert.Throws<MediaException>(()=>MediaRules.Validate(src,new(Family.Image,"png"),
            OutputMode.External,caps,settings)).Code);
        var gif=await Encode(lab,input,caps,new(Family.Image,"gif",MaxEdge:128));
        Assert.Equal(src.Info.Frames,gif.Info.Frames);
        Assert.Equal(src.Info.Duration,gif.Info.Duration,2);
        Assert.Equal(128,gif.Info.Width);
        Assert.Equal(3,gif.Info.Timeline!.Loops);
        Assert.Equal(38,gif.Info.Timeline.LastDelay);
        Assert.Equal(src.Info.Timeline,gif.Info.Timeline);
        var transparent=Assert.Single((await lab.Catalog.AnalyzeAsync([lab.Png()],caps,settings,Ct)).Files);
        Assert.Equal("alpha",Assert.Throws<MediaException>(()=>MediaRules.Validate(transparent,new(Family.Image,"gif"),
            OutputMode.External,caps,settings)).Code);
    }

    internal static async Task<string> Movie(MediaLab lab)
    {
        var input=Path.Combine(lab.Fixture.Project,"Vídeo 春.mkv");
        await lab.Generate(input,"-f","lavfi","-i","testsrc2=s=320x256:r=24:duration=0.75",
            "-f","lavfi","-i","sine=frequency=880:duration=0.75:sample_rate=48000","-c:v","ffv1","-c:a","pcm_s16le");
        return input;
    }

    [Fact]
    public async Task CpuVideoMatrixAndTiming()
    {
        using var lab=new MediaLab();
        var caps=await Discover(lab);
        var input=await Movie(lab);
        List<string> errors=[];
        (string codec,string format)[] cases=[("H.264","mp4"),("H.265","mov"),("VP8","webm"),("VP9","webm"),
            ("AV1","mkv"),("FFV1","avi"),("QTRLE","mov")];
        foreach(var (codec,format) in cases)
        {
            try
            {
                var result=await Encode(lab,input,caps,new(Family.Video,format,Codec:codec,Speed:Speed.Fast,Device:DeviceChoice.Cpu));
                Assert.Equal(320,result.Info.Width);
                Assert.Equal(1,result.Info.AudioTracks);
                Assert.InRange(result.Info.Duration,.69,.90);
                Assert.Equal(Formats.VideoId(codec),result.Info.Codec);
                Assert.NotNull(result.Metric);
            }
            catch(Exception e){errors.Add(codec+" "+format+" "+e.Message);}
        }
        var scaled=await Encode(lab,input,caps,new(Family.Video,"mp4",MaxEdge:240,Fps:30,Device:DeviceChoice.Cpu,
            Rate:RateControl.TargetSize,TargetMiB:1,Sound:VideoAudio.Remove));
        Assert.Equal(240,scaled.Info.Width);
        Assert.Equal(0,scaled.Info.AudioTracks);
        Assert.True(errors.Count==0,string.Join('\n',errors));
    }

    [Fact]
    public async Task AutomaticVideoCompletesWithoutHardwareAndRetriesWhenAnEncoderDisappears()
    {
        using var lab=new MediaLab();
        var caps=await Discover(lab);
        var video=await Movie(lab);
        var cpuOnly=caps with {ActiveHardware=[]};
        var settings=new Recipe(Family.Video,"mp4",Rate:RateControl.Bitrate,VideoKbps:1200);
        var cpu=await Encode(lab,video,cpuOnly,settings);
        Assert.Equal(cpuOnly.Cpu("H.264"),cpu.Encoder);
        Assert.False(cpu.Fallback);
        var input=Assert.Single((await lab.Catalog.AnalyzeAsync([video],caps,new(),Ct)).Files);
        Assert.Equal("hardware",Assert.Throws<MediaException>(()=>MediaRules.Validate(input,
            settings with {Device=DeviceChoice.Hardware},OutputMode.External,cpuOnly,new())).Code);
        // Stale capability entry. Invoke the real binary with a genuinely absent encoder.
        var missing=Formats.Hardware("H.264").FirstOrDefault(name=>!caps.Encoders.Contains(name));
        if(missing==null)return;
        var stale=caps with {ActiveHardware=[missing]};
        var retried=await Encode(lab,video,stale,settings);
        Assert.True(retried.Fallback);
        Assert.Equal(cpu.Encoder,retried.Encoder);
        Assert.Equal(0,lab.Runner.Active);
    }

    [Fact]
    public async Task VideoAlphaAndHardwareWhenPresent()
    {
        using var lab=new MediaLab();
        var caps=await Discover(lab);
        var path=Path.Combine(lab.Fixture.Project,"Alpha.mov");
        await lab.Generate(path,"-f","lavfi","-i","color=red@0.4:s=320x256:duration=0.6,format=argb","-c:v","qtrle");
        var input=Assert.Single((await lab.Catalog.AnalyzeAsync([path],caps,settings,Ct)).Files);
        Assert.True(input.Info.Alpha);
        Assert.Throws<MediaException>(()=>MediaRules.Validate(input,new(Family.Video,"mp4"),OutputMode.External,caps,settings));
        var alpha=await Encode(lab,path,caps,new(Family.Video,"webm",Codec:"VP9",Speed:Speed.Fast));
        Assert.True(alpha.Info.Alpha);
        var rgba=await new MediaViews(lab.Runner).FrameAsync(alpha.Path,alpha.Info,caps,0,128,Ct);
        Assert.InRange(rgba.Bgra[3],(byte)97,(byte)107);
        foreach(string codec in new[]{"H.264","H.265","AV1"}.Where(c=>caps.Gpu(c)!=null))
        {
            var video=await Encode(lab,path,caps,new(Family.Video,"mp4",Codec:codec,Device:DeviceChoice.Hardware,FlattenAlpha:true,Speed:Speed.Fast));
            Assert.Contains(video.Encoder,caps.ActiveHardware);
            Assert.False(video.Fallback);
        }
    }
}
