using Atlas.Engineering;
using Atlas.Optimizer;
using SkiaSharp;
using static Atlas.Tests.EngineeringBuildTests;
using static Atlas.Tests.AssetIntelligenceTests;

namespace Atlas.Tests;

public class SimilarityTests
{
    static CancellationToken Ct=>TestContext.Current.CancellationToken;
    static void MakeImage(Lab lab,string key,int guid,int size,bool swap=false)
    {
        var file=Asset(lab,key,guid);
        using var bitmap=new SKBitmap(size,size);
        using(var canvas=new SKCanvas(bitmap))
        {
            canvas.Clear(swap?SKColors.Navy:SKColors.Red);
            using var paint=new SKPaint{Color=swap?SKColors.Red:SKColors.Navy};
            canvas.DrawCircle(size/2f,size/2f,size*.31f,paint);
        }
        using var stream=File.Create(Path.Combine(lab.Project.Root,file));
        using var pixels=bitmap.PeekPixels();
        Assert.True(pixels.Encode(stream,new SKPngEncoderOptions(SKPngEncoderFilterFlags.None,2)));
    }
    internal static AssetSimilarity Service(Lab lab,ModelSignature? signature=null)
    {
        var tools=new ToolProcess();
        return new(lab.Catalog,lab.Store,new(lab.Catalog,new()),new(tools),new(tools),tools,signature);
    }

    [Fact]
    public async Task ByteIdentityAndResizedPicturesAreDistinctAndInvalidMediaIsIsolated()
    {
        using var lab=new Lab();
        MakeImage(lab,"First.png",12,256);
        MakeImage(lab,"Same.png",13,256);
        MakeImage(lab,"Small.png",14,128);
        MakeImage(lab,"Negative.png",15,256,true);
        Asset(lab,"Damaged.png",16,"invalid");
        await Analyze(lab);
        var service=Service(lab);
        var exact=await service.FindAsync(lab.Project,new(),Capabilities.Native(),false,Ct);
        Assert.True(Assert.Single(exact.Pairs).Exact);
        var matches=await service.FindAsync(lab.Project,new(),Capabilities.Native(),true,Ct);
        Assert.Contains(matches.Pairs,x=>x is {Exact:true,DifferentGuids:true,Hash.Length:64});
        var resized=Assert.Single(matches.Pairs,x=>x.Kind==SimilarityKind.Resampled);
        Assert.True(resized.Score>.96 && !resized.Exact);
        Assert.DoesNotContain(matches.Pairs,x=>x.A.Contains("Negative") || x.B.Contains("Negative"));
        Assert.Equal("Assets/Damaged.png",Assert.Single(matches.Skipped).Path);
        Assert.True((await service.FindAsync(lab.Project,new(),Capabilities.Native(),true,Ct)).Reused>=3);
    }

    [Fact]
    public async Task ModelsCompareShapeAcrossFilesAndInvalidateCachedExternalBuffers()
    {
        using var lab=new Lab();
        Asset(lab,"Plate.obj",21,MeshImportTests.Quad);
        Asset(lab,"PlateB.obj",22,MeshImportTests.Quad.Replace("o Pier","o Reordered"));
        var scene=MeshGltfTests.Triangle(lab.F);
        var folder=Path.Combine(lab.Project.Root,"Assets");
        var bin=Path.Combine(folder,"harbor pier.bin");
        File.Copy(Path.Combine(lab.Project.Root,"Models","harbor pier.bin"),bin);
        Asset(lab,"Pier.gltf",23,scene.ToJsonString());
        await Analyze(lab);
        var service=Service(lab,new GeometryEvidence(new()).ShapeAsync);
        var result=await service.FindAsync(lab.Project,new(),Capabilities.Native(),true,Ct);
        var pair=Assert.Single(result.Pairs,x=>x.Kind==SimilarityKind.Shape);
        Assert.False(pair.Exact);
        Assert.Equal(1,pair.Score,5);
        Assert.Equal(3,(await service.FindAsync(lab.Project,new(),Capabilities.Native(),true,Ct)).Reused);
        await File.AppendAllTextAsync(bin,"changed",Ct);
        var stale=await service.FindAsync(lab.Project,new(),Capabilities.Native(),true,Ct);
        Assert.Equal(2,stale.Reused);
        Assert.Contains(stale.Skipped,x=>x.Path.EndsWith("Pier.gltf"));
    }

    [Fact]
    public async Task SameSoundDifferentEncodingAndPitchControlUseRealFfmpeg()
    {
        using var lab=new Lab();
        using var media=new MediaLab();
        var caps=new Capabilities(MediaLab.Tools(),"MediaKit",[],[],[],[]);
        string audio=Asset(lab,"Tide.wav",19);
        string path=Path.Combine(lab.Project.Root,audio);
        async Task Tone(string name,string format,string hz)
        {
            string target=Path.Combine(lab.Project.Root,"Assets",name);
            var result=await media.Runner.RunAsync(caps.RequireTool(),["-loglevel","error","-nostdin","-n","-f","lavfi","-i",
                "sine=frequency="+hz+":duration=1.2","-c:a",format,target],Ct,TimeSpan.FromSeconds(20));
            Assert.True(result.ExitCode==0,result.Diagnostic);
        }
        File.Delete(path);
        await Tone("Tide.wav","pcm_s16le","440");
        await Tone("Tide.flac","flac","440");
        await Tone("Far.wav","pcm_s16le","1330");
        await Analyze(lab);
        var matches=await Service(lab).FindAsync(lab.Project,new(),caps,true,Ct);
        Assert.Empty(matches.Skipped);
        var near=Assert.Single(matches.Pairs);
        Assert.Equal(SimilarityKind.Sound,near.Kind);
        Assert.True(near.Score>.97);
        Assert.Contains("Tide",near.A);Assert.Contains("Tide",near.B);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>Service(lab).FindAsync(lab.Project,new(),caps,true,new(true)));
    }
}
