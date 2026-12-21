using System.Text.Json;
using Atlas.Core;
using Atlas.Infrastructure;

namespace Atlas.Engineering;

public enum Rule
{
    TextureSize, TextureEncoding, TextureReadable, SpriteMipmaps, NormalMap, AlphaChannel,
    AudioSize, LongAudio, ShortStream, HighSampleRate, DuplicateAudio, VideoRate, VideoSize,
    Duplicate, NoReferences, MeshDensity, MeshReadable, RepeatedDependency, IdenticalBundles,
    ExternalDependency, ShaderVariants, BuildRegression, BuildLimit, MemoryLimit, ShaderCache,
    TemporaryFile, Inconsistent, BackupStatus, GitChanges, SessionGrowth, DuplicateOutput,
    FramePressure, GeometryReview
}
public enum Risk { Low, Moderate, High, Unknown }
public enum Effort { Low, Moderate, High }
public enum Impact { None, Potential, Likely }
public enum Execution { Information, Manual, LocalReview, EditorReview }
public enum OrderMetric { Priority, Source, Local, Build, Cpu, Gpu, Cost, Quality, Risk, Confidence, Path, Category }
public enum ChangeAction { None, Quarantine, TextureLimit, TextureEncoding, DisableMips, AudioLoad, AudioFrequency, MeshCompression }

public sealed record Weights(int Source=12,int Local=12,int Build=18,int Cpu=16,int Gpu=16,
    int Cost=4,int Quality=8,int Risk=10,int Confidence=12)
{
    internal int[] Values()=>[Source,Local,Build,Cpu,Gpu,Cost,Quality,Risk,Confidence];
}

public sealed record OptimizationProfile(string Name,DeviceFamily Platform=DeviceFamily.Windows,int TextureLimit=2048,
    string TextureFormat="BC7",int AudioMiB=16,int MusicSeconds=30,int SampleRate=48000,
    int VideoWidth=1920,int VideoHeight=1080,int VideoMbps=24,int Vertices=150000,int Variants=10000,
    int RegressionKiB=1024,bool ProtectTiming=true,bool IncludeOrphans=true,bool CleanupOnly=false,
    bool PreserveQuality=false,Weights? Priorities=null,Rule[]? Disabled=null,int Version=1,string Schema="atlas.profile")
{
    [System.Text.Json.Serialization.JsonIgnore] public Weights Ranking => Priorities??new Weights();
    public bool Includes(Rule rule) =>
        (!CleanupOnly || rule is Rule.TemporaryFile or Rule.ShaderCache) && (IncludeOrphans || rule!=Rule.NoReferences) &&
        Disabled?.Contains(rule)!=true;

    public static OptimizationProfile[] Defaults =>
    [
        new("Balanced"),
        new("Maximum Quality",TextureLimit:8192,TextureFormat:"RGBA32",AudioMiB:64,VideoWidth:3840,VideoHeight:2160,
            VideoMbps:80,Vertices:400000,PreserveQuality:true,Priorities:new(Quality:45,Risk:28)),
        new("Maximum Compression",TextureLimit:1024,TextureFormat:"BC3",AudioMiB:4,MusicSeconds:12,SampleRate:32000,
            VideoMbps:6,Vertices:75000,Priorities:new(Source:35,Build:42,Quality:5)),
        new("Low-End Hardware",TextureLimit:1024,TextureFormat:"BC3",AudioMiB:6,MusicSeconds:15,SampleRate:44100,
            VideoWidth:1280,VideoHeight:720,VideoMbps:8,Vertices:42000,Variants:2000,Priorities:new(Cpu:32,Gpu:32,Cost:12)),
        new("Mobile",DeviceFamily.Android,1024,"ASTC_6x6",6,18,44100,1280,720,8,60000,3000,
            Priorities:new(Build:26,Cpu:27,Gpu:27)),
        new("Desktop",TextureLimit:4096,AudioMiB:32,VideoWidth:2560,VideoHeight:1440,VideoMbps:40,
            Vertices:250000,Priorities:new(Gpu:28,Quality:20)),
        new("Web",DeviceFamily.Web,1024,"ETC2_RGBA8",5,16,44100,1280,720,6,48000,2500,256,
            Priorities:new(Build:36,Cpu:28,Cost:15)),
        new("Reduce Build Size",TextureLimit:2048,AudioMiB:8,RegressionKiB:64,Priorities:new(Build:58,Source:16,Local:2)),
        new("Reduce Memory Usage",TextureLimit:1024,AudioMiB:8,MusicSeconds:15,Priorities:new(Cpu:48,Gpu:48,Build:4)),
        new("Safe Cleanup",IncludeOrphans:false,CleanupOnly:true,PreserveQuality:true,Priorities:new(Local:50,Risk:30)),
        new("Custom",Priorities:new())
    ];

    public OptimizationProfile Validate()
    {
        Guard.Require(Version==1 && Schema=="atlas.profile","schema");
        Guard.Text(Name,80,true);
        Guard.Text(TextureFormat,80,true);
        Guard.Require(Enum.IsDefined(Platform) && TextureLimit is >=32 and <=16384 && System.Numerics.BitOperations.IsPow2(TextureLimit)
            && TextureCalculator.Formats.Contains(TextureFormat) && AudioMiB is >0 and <=1048576 &&
            MusicSeconds is >0 and <=86400 && SampleRate is >=8000 and <=192000 && VideoWidth is >=64 and <=32768 &&
            VideoHeight is >=64 and <=32768 && VideoMbps is >0 and <=10000 && Vertices>0 && Variants>0 && RegressionKiB>=0
            && Ranking.Values().All(x=>x is >=0 and <=100) && Ranking.Values().Sum()>0 &&
            (Disabled==null || Disabled.Length<=Enum.GetValues<Rule>().Length && Disabled.All(Enum.IsDefined)),"profile");
        return this;
    }

    public static OptimizationProfile Import(string file)
    {
        try
        {
            using var stream=Streams.Read(SafeFileSystem.ExistingFile(file));
            Guard.Require(stream.Length<=64*1024,"profile");
            using var doc=JsonDocument.Parse(stream,new JsonDocumentOptions { MaxDepth=8,AllowDuplicateProperties=false });
            Guard.Require(doc.RootElement.ValueKind==JsonValueKind.Object && doc.RootElement.TryGetProperty("schema",out _) &&
                doc.RootElement.TryGetProperty("version",out _),"schema");
            return Exchange.Decode<OptimizationProfile>(doc.RootElement).Validate();
        }
        catch (JsonException ex) { throw new EngineeringException("profile",ex); }
    }

    public string Export(string directory)
    {
        Validate();
        var path=SafeFileSystem.Child(SafeFileSystem.Root(directory),"Atlas-profile-"+Guid.NewGuid().ToString("N")[..10]+".json");
        using var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        JsonSerializer.Serialize(file,this,new JsonSerializerOptions(Exchange.Json){WriteIndented=true});
        file.Flush(true);
        return path;
    }
}
