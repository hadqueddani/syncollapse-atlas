using System.Text.RegularExpressions;
using Atlas.Infrastructure;

namespace Atlas.Optimizer;

public sealed record Capabilities(ToolPair? Tools, string Version, HashSet<string> Encoders, HashSet<string> Decoders,
    HashSet<string> Muxers, string[] ActiveHardware, string? Issue=null)
{
    public static Capabilities Native(string? issue=null) => new(null,"SkiaSharp",[],[],[],[],issue);
    public string? Cpu(string codec) => Formats.Software(codec).FirstOrDefault(Encoders.Contains);
    public string? Gpu(string codec) => Formats.Hardware(codec).FirstOrDefault(ActiveHardware.Contains);
    public bool Supports(string format) => Formats.Category(format) switch
    {
        Family.Image when format is "jpg" or "webp" or "png"=>true,
        Family.Image => Encoders.Contains(Formats.ImageEncoder(format)) && Muxers.Contains(format is "avif" or "gif" ? format : "image2"),
        Family.Audio => Encoders.Contains(Formats.SoundEncoder(format)) && Muxers.Contains(format switch
        { "m4a"=>"ipod", "aac"=>"adts",_=>format }),
        Family.Video => Muxers.Contains(format=="mkv"?"matroska":format) && Formats.Codecs(format).Any(c=>Cpu(c)!=null || Gpu(c)!=null),
        _=>false
    };
    public string[] Available(Family family) => Formats.Outputs(family).Where(Supports).ToArray();
    public string[] VideoOptions(string format) => Formats.Codecs(format).Where(c=>Cpu(c)!=null || Gpu(c)!=null).ToArray();
    public string RequireTool() => Tools?.FFmpeg ?? throw new MediaException("engine");
}

public sealed class EngineDiscovery(ToolProcess tools)
{
    public async Task<Capabilities> SelectAsync(string? configured,CancellationToken ct,string? application=null)
    {
        ct.ThrowIfCancellationRequested();
        bool custom=!string.IsNullOrWhiteSpace(configured);
        var pair=ToolPair.Preferred(configured,application);
        if(custom && pair is {Bundled:false})
        {
            try {return await DetectAsync(pair,ct).ConfigureAwait(false);}
            catch(Exception e) when(e is MediaException or IOException or TimeoutException or System.ComponentModel.Win32Exception)
            {
                pair=ToolPair.Resolve(null,application);
            }
        }
        if(pair==null)return Capabilities.Native("engine");
        var engine=await DetectAsync(pair,ct).ConfigureAwait(false);
        return custom?engine with {Issue="default-tool"}:engine;
    }

    public async Task<Capabilities> DetectAsync(ToolPair? pair,CancellationToken ct)
    {
        if(pair==null) return Capabilities.Native();
        async Task<string> Query(string exe,string argument)
        {
            var result=await tools.RunAsync(exe,["-hide_banner",argument],ct,TimeSpan.FromSeconds(12)).ConfigureAwait(false);
            result.Require("engine");
            return result.Text;
        }
        static HashSet<string> Names(string table)
        {
            var names=new HashSet<string>(StringComparer.Ordinal);
            foreach(var line in table.Split('\n'))
            {
                var match=Regex.Match(line,@"^\s*[A-Z.]{1,8}\s+([a-zA-Z0-9_,.-]+)\s+");
                if(match.Success) foreach(var name in match.Groups[1].Value.Split(',')) names.Add(name);
            }
            return names;
        }
        var version=(await Query(pair.FFmpeg,"-version")).Split('\n')[0].Trim().Split(' ').ElementAtOrDefault(2);
        if(version==null || !(await Query(pair.FFprobe,"-version")).StartsWith("ffprobe version ", StringComparison.Ordinal))
            throw new MediaException("engine");
        var offered=Names(await Query(pair.FFmpeg,"-encoders"));
        var decoders=Names(await Query(pair.FFmpeg,"-decoders"));
        var muxers=Names(await Query(pair.FFmpeg,"-muxers"));
        var audio=Formats.Outputs(Family.Audio).Select(Formats.SoundEncoder)
            .Concat(["pcm_s24le","pcm_s32le","pcm_f32le","pcm_f64le"]).ToHashSet();
        var images=Formats.Outputs(Family.Image).Select(Formats.ImageEncoder).ToHashSet();
        var hardware=Formats.VideoCodecs.SelectMany(Formats.Hardware).ToArray();
        var candidates=audio.Concat(images).Concat(Formats.VideoCodecs.SelectMany(Formats.Software)).Concat(hardware)
            .Distinct().Where(offered.Contains).ToArray();
        var verified=new HashSet<string>(StringComparer.Ordinal);
        await Parallel.ForEachAsync(candidates,new ParallelOptions{MaxDegreeOfParallelism=2,CancellationToken=ct},async (name,token) =>
        {
            bool sound=audio.Contains(name);
            List<string> args=["-nostdin","-hide_banner","-loglevel","error","-threads","1","-filter_threads","1","-f","lavfi","-i",
                sound ? "anullsrc=r=48000:cl=stereo" : "color=black:s=320x256:r=24","-frames:"+(sound?"a":"v"),"1",
                sound?"-c:a":"-c:v",name,"-threads","1"];
            if(name=="libaom-av1") args.AddRange(["-cpu-used","8"]);
            if(name=="libsvtav1") args.AddRange(["-preset","12","-svtav1-params","lp=2"]);
            if(name=="libx265") args.AddRange(["-x265-params","pools=none:frame-threads=1"]);
            if(name=="libkvazaar") args.AddRange(["-kvazaar-params","threads=1,preset=ultrafast"]);
            if(name=="libopenh264") args.AddRange(["-b:v","500k"]);
            if(name.EndsWith("_mf",StringComparison.Ordinal)) args.AddRange(["-hw_encoding","0"]);
            args.AddRange(["-f","null","-"]);
            try
            {
                var result=await tools.RunAsync(pair.FFmpeg,args,token,TimeSpan.FromSeconds(15));
                if(result.ExitCode==0) lock(verified) verified.Add(name);
            }
            catch(TimeoutException){ /* A timed out hardware driver is unavailable for this session. */ }
        });
        return new(pair,"FFmpeg "+version,verified,decoders,muxers,hardware.Where(verified.Contains).ToArray());
    }
}
