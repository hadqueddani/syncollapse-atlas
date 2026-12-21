using System.Text.Json.Serialization;

namespace Atlas.Engineering;

public enum EvidenceQuality { Insufficient, Low, Medium, High, Confirmed }
public enum ResourceType { Texture, Audio, Mesh, RenderTexture, Video, Animation, Other }
public enum DataOrigin { Editor, Sidecar, FileHeader, Assumption }

public sealed record VideoSpec(int Width,int Height,double Seconds,long BitRate);
public sealed record ResourceSpec(string Kind,string Path,string Guid,string ObjectId,long SourceBytes,long Modified,long MetaModified,
    string Use="",string Importer="",string Override="",long? ImportedBytes=null,long? NativeBytes=null,
    TextureSpec? Texture=null, AudioSpec? Audio=null, GeometrySpec? Mesh=null, RenderSpec? Render=null,
    VideoSpec? Video=null,long? AnimationBytes=null,bool? SourceAlpha=null, bool? AlphaUsed=null, string MetaHash="",
    string SourceHash="",string Bundle="",string ActualFormat="",int? SourceWidth=null,int? SourceHeight=null,
    string Platform="", DataOrigin Origin=DataOrigin.Editor, string Note="",bool Synthetic=false)
{
    [JsonIgnore] public string Key => Path+"#"+ObjectId;
    [JsonIgnore] public ResourceType Type => Texture!=null ? ResourceType.Texture : Audio!=null ? ResourceType.Audio :
        Mesh!=null ? ResourceType.Mesh : Render!=null ? ResourceType.RenderTexture :
        Video!=null ? ResourceType.Video : AnimationBytes.HasValue || Use=="AnimationClip" ? ResourceType.Animation : ResourceType.Other;
    [JsonIgnore] public TextureSpec? GraphicsTexture=>Texture!=null && ActualFormat.Length>0?Texture with {Format=ActualFormat}:Texture;

    internal ResourceSpec Checked()
    {
        Guard.Require(Kind=="resource" && new[]{Texture!=null,Audio!=null,Mesh!=null,Render!=null,Video!=null}.Count(b=>b)<=1);
        Guard.Hex(Guid,32); Guard.Hex(MetaHash,64); Guard.Hex(SourceHash,64);
        Guard.Text(ObjectId,160,true); Guard.Text(Use,128); Guard.Text(Importer,128); Guard.Text(Override,256);
        Guard.Text(Bundle,512); Guard.Text(ActualFormat,128); Guard.Text(Platform,128);
        Guard.Bytes(SourceBytes,ImportedBytes,NativeBytes,AnimationBytes,SourceWidth,SourceHeight);
        Guard.Require(Modified>=0 && MetaModified>=0 && Modified<=DateTime.MaxValue.Ticks && MetaModified<=DateTime.MaxValue.Ticks);
        if (Texture!=null)
        {
            TextureCalculator.Compute(Texture);
            if(ActualFormat.Length>0)TextureCalculator.Compute(GraphicsTexture!);
        }
        if (Audio!=null) AudioCalculator.Compute(Audio);
        if (Mesh!=null) GeometryCalculator.Compute(Mesh);
        if (Render!=null)
        {
            if (Render.Color==null) throw new EngineeringException("geometry");
            TextureCalculator.Render(Render);
        }
        if (Video!=null) Guard.Require(Video.Width>0 && Video.Height>0 && Video.Seconds>=0 && Video.BitRate>=0);
        return this with { Path=Guard.Path(Path,true),Guid=Guid.ToLowerInvariant(),Note="",Origin=DataOrigin.Editor };
    }
}

public sealed record MemoryEstimate(ResourceSpec Resource,string Profile,long? Packed,long? Cpu,long? Gpu,long? Resident,
    EvidenceQuality Confidence,string Method,string[] Limits,FormatSupport Compatibility,
    long? Decoded=null,long? Animation=null,long? Preloaded=null);

public sealed record Simulation(int Maximum=0,string Format="",bool? Mipmaps=null,bool? Readable=null,
    int Channels=0,int Frequency=0,LoadPolicy Load=LoadPolicy.Unknown,int PcmBits=0);

public sealed record Scenario(MemoryEstimate Before,MemoryEstimate After,string[] Risks)
{
    public long? CpuSaving => Before.Cpu-After.Cpu;
    public long? GpuSaving => Before.Gpu-After.Gpu;
    public double? CpuPercent => Before.Cpu>0 ? CpuSaving*100d/Before.Cpu : null;
    public double? GpuPercent => Before.Gpu>0 ? GpuSaving*100d/Before.Gpu : null;
}

public sealed record MemoryTotals(long Source,long? Imported,long? Packed,long? Cpu,long? Gpu,int CpuKnown,int GpuKnown,
    int Count,int SourceCount)
{
    internal static long? Known(IEnumerable<long?> parts)
    {
        long? sum=null;
        foreach (var x in parts) if (x.HasValue) sum=checked((sum??0)+x.Value);
        return sum;
    }

    public static MemoryTotals Of(IEnumerable<MemoryEstimate> records)
    {
        var items=records as IReadOnlyCollection<MemoryEstimate> ?? records.ToArray();
        var sources=items.DistinctBy(m=>m.Resource.Path).ToArray();
        return new(sources.Sum(x=>x.Resource.SourceBytes),Known(sources.Select(x=>x.Resource.ImportedBytes)),
            Known(sources.Select(x=>x.Packed)),Known(items.Select(x=>x.Cpu)),Known(items.Select(x=>x.Gpu)),
            items.Count(x=>x.Cpu.HasValue),items.Count(x=>x.Gpu.HasValue),items.Count,sources.Length);
    }
}

public static class MemoryEstimator
{
    public static MemoryEstimate Estimate(ResourceSpec input,PlatformProfile profile,long? packed=null)
    {
        long? cpu=null,gpu=null,resident=null,decoded=null,animation=input.AnimationBytes,preloaded=null;
        string method="unknown";
        List<string> limits=[];
        var compatibility=FormatSupport.Unknown;
        var quality=input.Origin switch
        {
            DataOrigin.Editor => EvidenceQuality.High, DataOrigin.Sidecar => EvidenceQuality.Medium,
            _ => EvidenceQuality.Low
        };
        if (input.Note.Length>0) limits.Add(input.Note);
        if (input.Synthetic) limits.Add("synthetic");
        if (input.Platform.Length>0 && !profile.Matches(input.Platform))
        {
            limits.Add("platformMismatch");
            quality=EvidenceQuality.Low;
        }
        if (input.Texture is TextureSpec texture)
        {
            method="pixelBlocks";
            compatibility=profile.Compatibility(texture);
            var pixels=TextureCalculator.Compute(texture);
            var graphics=input.ActualFormat.Length>0?TextureCalculator.Compute(input.GraphicsTexture!):pixels;
            cpu=pixels?.Cpu;
            gpu=graphics?.Full;
            resident=graphics?.Resident;
            if (texture.Streaming) limits.Add("streamed");
            if (texture.Readable) limits.Add("cpuCopy");
            if (input.ActualFormat.Length>0 && (pixels?.Full!=graphics?.Full || input.ActualFormat!=texture.Format))
                limits.Add("graphicsFormat");
            if (texture.Format=="RGB24" && input.ActualFormat.Length==0) limits.Add("rgbExpansion");
            if (pixels==null || graphics==null)
            {
                limits.Add("formatUnknown");
                if(graphics==null)compatibility=FormatSupport.Unknown;
                quality=EvidenceQuality.Insufficient;
            }
            if (compatibility!=FormatSupport.Typical) limits.Add("checkFormat");
            limits.Add("driver");
        }
        else if (input.Render is RenderSpec rt)
        {
            method="surface";
            compatibility=profile.Compatibility(rt.Color);
            gpu=TextureCalculator.Render(rt);
            if (gpu==null) limits.Add("formatUnknown");
            if (rt.DepthFormat is "D32_SFloat_S8_UInt" or "Depth32Stencil8")limits.Add("depthPacking");
            if (rt.Temporary) limits.Add("temporary");
            limits.Add("driver");
        }
        else if (input.Audio is AudioSpec clip)
        {
            var sizes=AudioCalculator.Compute(clip);
            cpu=sizes.Loaded; decoded=sizes.Decoded; preloaded=sizes.Preloaded;
            method=clip.Load switch
            {
                LoadPolicy.DecompressOnLoad=>"pcm", LoadPolicy.Streaming=>"stream",
                LoadPolicy.CompressedInMemory=>"encoded", _=>"unknown"
            };
            if (clip.BufferBytes==null) limits.Add("buffers");
            if (clip.Load==LoadPolicy.DecompressOnLoad)
            {
                limits.Add("representation");
                if(quality>EvidenceQuality.Medium)quality=EvidenceQuality.Medium;
            }
            if (clip.Load==LoadPolicy.CompressedInMemory && clip.EncodedPayload==null) limits.Add("missingPayload");
            if (clip.Music || clip.TimingCritical) limits.Add("latency");
        }
        else if (input.Mesh is GeometrySpec mesh)
        {
            var sizes=GeometryCalculator.Compute(mesh);
            method="stride"; gpu=sizes.Buffers; cpu=sizes.Cpu; animation??=sizes.Animation;
            limits.Add("meshOverhead");
            if (mesh.BlendShapes>0 && mesh.BlendBytes==null) limits.Add("blendData");
        }
        else if (animation!=null) { method="animation"; cpu=animation; }
        else limits.Add("dataMissing");
        if (cpu==null && gpu==null) quality=EvidenceQuality.Insufficient;
        if (profile.Unified) limits.Add("unified");
        return new(input,profile.Name,packed,cpu,gpu,resident,quality,method,[..limits.Distinct()],compatibility,decoded,animation,preloaded);
    }

    public static Scenario Simulate(MemoryEstimate before, PlatformProfile profile, Simulation options)
    {
        var resource=before.Resource;
        List<string> risks=[];
        if (resource.Texture is TextureSpec tex)
        {
            bool resize=options.Maximum>0 && Math.Max(tex.Width,tex.Height)>options.Maximum;
            var projected=tex with
            {
                Maximum=options.Maximum>0?options.Maximum:tex.Maximum,
                Format=options.Format.Length>0?options.Format:tex.Format,
                Mipmaps=options.Mipmaps??tex.Mipmaps, Readable=options.Readable??tex.Readable,
                MipCount=resize || options.Mipmaps!=null ? 0:tex.MipCount,
                FirstResident=resize || options.Mipmaps!=null ? null:tex.FirstResident
            };
            if (resize) risks.Add("resolution");
            if (projected.Format!=tex.Format) risks.Add("compression");
            if (!projected.Mipmaps && tex.Mipmaps) risks.Add("aliasing");
            if (!projected.Readable && tex.Readable) risks.Add("cpuAccess");
            if (profile.Compatibility(projected)!=FormatSupport.Typical) risks.Add("checkFormat");
            resource=resource with { Texture=projected,ActualFormat=projected.Format==tex.Format?resource.ActualFormat:"" };
        }
        else if (resource.Audio is AudioSpec sound)
        {
            var clip=AudioCalculator.Project(sound,options.Channels,options.Frequency,options.Load,options.PcmBits);
            if (clip.Channels!=sound.Channels) risks.Add("stereo");
            if (clip.Frequency<sound.Frequency || clip.Bits<sound.Bits) risks.Add("bandwidth");
            if (clip.Load!=sound.Load || clip.Music || clip.TimingCritical) risks.Add("latency");
            resource=resource with { Audio=clip };
        }
        else if (resource.Mesh is GeometrySpec mesh && options.Readable.HasValue)
        {
            if (!options.Readable.Value && mesh.Readable) risks.Add("cpuAccess");
            resource=resource with { Mesh=mesh with {Readable=options.Readable.Value} };
        }
        else risks.Add("noTransform");
        var after=Estimate(resource with {NativeBytes=null, ImportedBytes=null,Origin=DataOrigin.Assumption},profile);
        return new(before,after,[..risks]);
    }
}
