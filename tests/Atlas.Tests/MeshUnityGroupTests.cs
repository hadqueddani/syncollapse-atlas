using Atlas.Optimizer;
using Atlas.Optimizer.Geometry;
using Syncollapse.Atlas;

namespace Atlas.Tests;

public sealed class MeshUnityGroupTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;
    sealed class Counter : AtlasLodData.IConsumer
    {
        public int Images,Surfaces,Parts;
        public void Start(AtlasLodData.Overview row)=>Assert.Equal(4,row.Thresholds.Length);
        public void Texture(int i,AtlasLodData.Image image)
        {
            Assert.Equal(Images++,i);
            Assert.Equal(image.Width*image.Height*4,image.Rgba.Length);
        }
        public void Surface(int i,AtlasLodData.Material material)
        {
            Assert.Equal(Surfaces++,i);
            Assert.InRange(material.BaseMap,-1,Images-1);
        }
        public void Geometry(int level,int i,AtlasLodData.Part part)
        {
            Assert.Equal(part.Count*AtlasLodData.Stride(part.Channels),part.Data.Length);
            Assert.All(part.Indices,x=>Assert.InRange(x,0,part.Count-1));
            Parts++;
        }
    }

    [Theory]
    [InlineData(GeometryFormat.Glb)]
    [InlineData(GeometryFormat.Gltf)]
    [InlineData(GeometryFormat.Obj)]
    public async Task OptionalCompanionAssetRoundTripsAndRejectsMalformedRecords(GeometryFormat format)
    {
        using var f=new Fixture();
        var engine=new GeometryEngine();
        var source=await engine.InspectAsync(MeshImportTests.WriteMaterial(f),Ct);
        var recipe=MeshRecipe.For(GeometryPreset.LodGeneration) with {UnityGroup=true,Format=format};
        var folder=Path.Combine(f.Destination,"Lods");
        var output=await MeshExportTests.Writer(f).ExportAsync(source,recipe,folder,Ct);
        var item=Assert.Single(output.Files,x=>x.Name.EndsWith(".atlaslod"));
        var bytes=File.ReadAllBytes(Path.Combine(folder,item.Name));
        var counter=new Counter();
        var parsed=AtlasLodData.Read(new MemoryStream(bytes,false),counter,Ct);
        Assert.Equal(parsed.Parts*4,counter.Parts);
        Assert.Equal(1,counter.Images);
        Assert.Equal(recipe.Levels.Select(x=>x.Transition),parsed.Thresholds);
        Assert.Equal(output.Levels.Select(x=>x.Triangles),parsed.Triangles);
        Assert.Equal(output.Levels.Select(x=>x.Vertices),parsed.Vertices);
        void Reject(int offset,int value,bool sign)
        {
            var changed=(byte[])bytes.Clone();
            BitConverter.GetBytes(value).CopyTo(changed,offset);
            using var altered=new MemoryStream(changed,false);
            if(sign)AtlasLodData.Signature(altered,changed.Length-32,Ct).CopyTo(changed,changed.Length-32);
            Assert.Throws<InvalidDataException>(()=>AtlasLodData.Read(altered,null,Ct));
        }
        Reject(12,0,false);
        Reject(8,99999999,true);
        Reject(20,int.MaxValue,true);
        Reject(32,BitConverter.SingleToInt32Bits(.92f),true);
        Reject(bytes.Length-36,int.MaxValue,true);
        using var stop=new CancellationTokenSource();
        stop.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(()=>AtlasLodData.Read(new MemoryStream(bytes,false),null,stop.Token));
    }

    [Fact]
    public async Task SampleLodsContainOneSharedTextureAndIndependentMeshLevels()
    {
        using var f=new Fixture();
        var engine=new GeometryEngine();
        var source=await engine.InspectAsync(Path.Combine(SampleTests.Sample,"Assets/Harbor/Markers/Breakwater.obj"),Ct);
        var recipe=MeshRecipe.For(GeometryPreset.LodGeneration) with {UnityGroup=true,Quantize=true,Compress=true};
        var folder=Path.Combine(f.Destination,"Harbor");
        var output=await MeshExportTests.Writer(f).ExportAsync(source,recipe,folder,Ct);
        using var stream=File.OpenRead(Path.Combine(folder,"Model.atlaslod"));
        var parsed=AtlasLodData.Read(stream,null,Ct);
        Assert.Equal(1,parsed.Images);
        Assert.Equal(17,parsed.Parts);
        Assert.Equal(36248,parsed.Triangles[0]);
        Assert.True(parsed.Triangles[3]<parsed.Triangles[1]);
        if(Environment.GetEnvironmentVariable("ATLAS_CAPTURE") is { Length: >0 } home)
            foreach(var file in output.Files) File.Copy(Path.Combine(folder,file.Name),Path.Combine(home,file.Name),true);
    }
}
