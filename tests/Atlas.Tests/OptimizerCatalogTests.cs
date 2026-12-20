using Atlas.Core;
using Atlas.Infrastructure;
using Atlas.Optimizer;
using SkiaSharp;

namespace Atlas.Tests;

internal sealed class MediaLab : IDisposable
{
    public readonly Fixture Fixture=new Fixture().Unity();
    public readonly LocalState State;
    public readonly MediaStore Db;
    public readonly ToolProcess Runner=new();
    public readonly MediaCatalog Catalog;
    public readonly MediaProbe Probe;
    public MediaLab()
    {
        State=new(Fixture.State);
        Db=new(State);
        Probe=new(Runner);
        Catalog=new(Db,Probe,State);
    }
    public static CancellationToken Token=>TestContext.Current.CancellationToken;
    public string Png(string key="Assets/Arte/Brújula 東京.png",int w=190,int h=98,bool alpha=true,int seed=0)
    {
        var path=Fixture.Put(key,"");
        using var bitmap=new SKBitmap(new SKImageInfo(w,h,SKColorType.Bgra8888,alpha?SKAlphaType.Unpremul:SKAlphaType.Opaque));
        var bytes=bitmap.GetPixelSpan();
        for(int i=0;i<bytes.Length;i+=4)
        {
            int x=i/4%w,y=i/4/w;
            bytes[i]=(byte)(x+seed);
            bytes[i+1]=(byte)(y+seed);
            bytes[i+2]=(byte)((x*y+seed)%255);
            bytes[i+3]=(byte)(alpha?x%234+21:255);
        }
        using var file=File.Create(path);
        using var pixmap=bitmap.PeekPixels();
        Assert.True(pixmap.Encode(file,new SKPngEncoderOptions(SKPngEncoderFilterFlags.None,1)));
        return path;
    }
    public static ToolPair? Tools()
    {
        string? configured=Environment.GetEnvironmentVariable("ATLAS_TEST_FFMPEG");
        var pair=ToolPair.Resolve(configured);
        Assert.SkipUnless(pair!=null,"MediaKit or ATLAS_TEST_FFMPEG with matching ffprobe is required.");
        return pair;
    }
    public async Task Generate(string path,params string[] args)
    {
        var pair=Tools()!;
        var result=await Runner.RunAsync(pair.FFmpeg,["-loglevel","error","-nostdin","-n","-filter_threads","1",..args,"-threads","2",path],Token,TimeSpan.FromSeconds(45));
        Assert.True(result.ExitCode==0,result.Diagnostic);
    }
    public void Dispose()=>Fixture.Dispose();
}

public sealed class OptimizerCatalogTests
{
    [Fact]
    public async Task NativeMetadataScopesDuplicatesAndIncrementalResults()
    {
        using var lab=new MediaLab();
        var f=lab.Fixture;
        string first=lab.Png();
        f.Put("Assets/Arte/Brújula 東京.png.meta","fileFormatVersion: 2\nguid: 4444333322221111aaaabbbbccccdddd\nTextureImporter:\n  textureType: 1\n  sRGBTexture: 0");
        lab.Png("Assets/Tex/glass_mask.png");
        lab.Png("Library/Generated.png");
        lab.Png("Build/Preview.png");
        lab.Png("Packages/embed/asset.png");
        f.Put("Assets/bad.jpg","not a valid jpeg file");
        f.Put("Assets/skip.cs.meta","test");
        var limits=new MediaSettings(TextureLimit:128);
        async Task<ImportResult> Load(bool force=false)=>await lab.Catalog.AnalyzeAsync([f.Project],Capabilities.Native(),limits,
            MediaLab.Token,refresh:force,assetsOnly:true);
        var data=await Load();
        Assert.Equal(2,data.Files.Count);
        Assert.Single(data.Problems);
        Assert.Equal(0,data.Reused);
        var texture=data.Files.Single(x=>x.Path==first);
        Assert.Equal(TextureUse.Normal,texture.Texture);
        Assert.Equal(Location.Assets,texture.Unity.Location);
        Assert.Equal("4444333322221111aaaabbbbccccdddd",texture.Unity.Guid);
        Assert.Contains("textureType",texture.Unity.Importer);
        Assert.True(texture.Info.Alpha);
        Assert.Equal(190,texture.Info.Width);
        var hashes=MediaCatalog.Duplicates(data.Files);
        Assert.Equal(2,hashes[texture.Sha256]);
        Assert.Equal(TextureUse.Mask,data.Files.Single(x=>x.Path!=first).Texture);
        Assert.Contains(Alert.Oversized,MediaCatalog.Recommend(texture,limits,2));
        Assert.Equal(2,(await Load()).Reused);
        f.Put("Assets/Arte/Brújula 東京.png.meta","guid: 4444333322221111aaaabbbbccccdddd\nTextureImporter:\n  sRGBTexture: 0");
        var updated=await Load();
        Assert.Equal(1,updated.Reused);
        Assert.Equal(TextureUse.Linear,updated.Files.Single(x=>x.Path==first).Texture);
        Assert.Equal(0,(await Load(true)).Reused);
        Assert.Equal(Location.Build,(await ProjectPaths.InspectAsync(Path.Combine(f.Project,"Build/Preview.png"),MediaLab.Token)).Location);
        Assert.Equal(Location.Packages,(await ProjectPaths.InspectAsync(Path.Combine(f.Project,"Packages/embed/asset.png"),MediaLab.Token)).Location);
        Assert.Equal(Location.Library,ProjectPaths.Classify("Library/Artifacts/tmp.wav"));
        Assert.Equal(Location.ProjectSettings,ProjectPaths.Classify("ProjectSettings/x.png"));
        Assert.Equal(Location.Temp,ProjectPaths.Classify("Temp/log.wav"));
    }

    [Fact]
    public async Task QueueAndProfileRoundTripInSeparateSqliteDatabase()
    {
        using var lab=new MediaLab();
        var file=lab.Png();
        var input=Assert.Single((await lab.Catalog.AnalyzeAsync([file,file],Capabilities.Native(),new(),MediaLab.Token)).Files);
        var preset=new Preset("Prueba",new(Family.Image,"webp",Quality:81));
        var job=MediaJob.New(input,preset);
        lab.Db.Save(job);
        lab.Db.Save(preset);
        lab.Db.Save(new MediaSettings(3,3,Mode:OutputMode.Replace));
        var db=new MediaStore(lab.State);
        Assert.Equal(job,Assert.Single(db.Pending()));
        Assert.Equal(preset,Assert.Single(db.Custom()));
        Assert.Equal(3,db.Settings().Workers);
        Assert.Equal(OutputMode.External,db.Settings().Mode);
        Assert.Throws<MediaException>(()=>db.Save(preset with{ Options=preset.Options with{Format="../../x"}}));
        Assert.All(Presets.BuiltIn,p=>p.Validate());
        db.RemovePending([job.Id]);
        Assert.Empty(db.Pending());
        Assert.True(File.Exists(file));
    }

    [Fact]
    public async Task ImagesEncodeIndependentlyOfSystemTools()
    {
        using var lab=new MediaLab();
        var path=lab.Png();
        var info=NativeImages.Inspect(path,"png");
        foreach(var ext in new[]{"png","jpg","webp"})
        {
            var target=Path.Combine(lab.Fixture.Destination,"atlas."+ext);
            var r=new Recipe(Family.Image,ext,Quality:91,MaxEdge:ext=="png"?0:100,FlattenAlpha:ext=="jpg");
            NativeImages.Encode(path,target,r,2000000,MediaLab.Token);
            var result=NativeImages.Inspect(target,ext);
            Assert.Equal(ext=="png"?190:100,result.Width);
            Assert.Equal(ext!="jpg",result.Alpha);
            if(ext=="png")Assert.True(NativeImages.Verify(path,target,info,result,2000000,MediaLab.Token).Identical);
        }
        using var locked=File.Open(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
        var batch=await lab.Catalog.AnalyzeAsync([path],Capabilities.Native(),new(),MediaLab.Token);
        Assert.Empty(batch.Files);
        Assert.Single(batch.Problems);
    }

    [Fact]
    public async Task RealCapabilityProbeAndPcmInspection()
    {
        using var lab=new MediaLab();
        var caps=await new EngineDiscovery(lab.Runner).DetectAsync(MediaLab.Tools(),MediaLab.Token);
        Assert.Contains("flac",caps.Encoders);
        Assert.Contains("pcm_s16le",caps.Encoders);
        Assert.Contains("wav",caps.Available(Family.Audio));
        Assert.Contains("mp4",caps.Available(Family.Video));
        Assert.Contains("libvpx-vp9",caps.Encoders);
        string path=Path.Combine(lab.Fixture.Destination,"Luz á 東京.wav");
        await lab.Generate(path,"-f","lavfi","-i","sine=frequency=440:duration=0.8:sample_rate=44100","-ac","2");
        var info=await lab.Probe.InspectAsync(path,caps,MediaLab.Token);
        Assert.Equal(Family.Audio,info.Family);
        Assert.Equal(2,info.Channels);
        Assert.Equal(44100,info.SampleRate);
        Assert.InRange(info.Duration,.799,.801);
        Assert.Equal(0,lab.Runner.Active);
    }
}
