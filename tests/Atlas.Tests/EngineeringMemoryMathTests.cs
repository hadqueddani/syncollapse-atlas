using Atlas.Engineering;

namespace Atlas.Tests;

public class EngineeringMemoryMathTests
{
    [Theory]
    [InlineData("RGBA32",4096,4096,67108864)]
    [InlineData("RGBA32",2048,2048,16777216)]
    [InlineData("ARGB32",4,4,64)]
    [InlineData("R8",7,3,21)]
    [InlineData("R16",7,3,42)]
    [InlineData("RG16",7,3,42)]
    [InlineData("RGB24",7,3,63)]
    [InlineData("RGBAHalf",7,3,168)]
    [InlineData("RGBAFloat",7,3,336)]
    [InlineData("R16G16B16A16_SFloat",8,8,512)]
    [InlineData("BC1",5,7,32)]
    [InlineData("BC3",5,7,64)]
    [InlineData("BC4",1,1,8)]
    [InlineData("BC5",4,5,32)]
    [InlineData("BC6H",4,4,16)]
    [InlineData("BC7",8,4,32)]
    [InlineData("RGB_DXT1_SRGB",5,7,32)]
    [InlineData("DXT5Crunched",6,8,64)]
    [InlineData("ETC_RGB4",3,4,8)]
    [InlineData("ETC2_RGB",7,5,32)]
    [InlineData("ETC2_RGBA1",8,8,32)]
    [InlineData("ETC2_RGBA8",8,8,64)]
    [InlineData("ASTC_4x4",8,8,64)]
    [InlineData("ASTC_5x5",11,7,96)]
    [InlineData("ASTC_HDR_6x6",13,7,96)]
    [InlineData("ASTC_8x8",9,7,32)]
    [InlineData("ASTC_10x10",11,7,32)]
    [InlineData("ASTC_12x12",11,7,16)]
    [InlineData("PVRTC_RGB2",4,1,32)]
    [InlineData("PVRTC_RGBA2",32,32,256)]
    [InlineData("PVRTC_RGB4",1,1,32)]
    [InlineData("PVRTC_RGBA4",16,16,128)]
    public void BlockPayloads(string fmt,int w,int h,long expected)
    {
        var size=TextureCalculator.Compute(new(w,h,fmt))!;
        Assert.Equal(expected,size.Full);
        Assert.Equal(expected,size.Resident);
        Assert.Equal(0,size.Cpu);
    }

    [Fact]
    public void EachLevelHasItsOwnMinimumAlignmentAndResidentState()
    {
        var spec = new TextureSpec(5,7,"BC1",true,true,Layers:2,Streaming:true);
        var size=TextureCalculator.Compute(spec)!;
        Assert.Equal([64L,16,16],size.Levels.Select(x=>x.Bytes));
        Assert.Equal(96L,size.Full);
        Assert.Equal(size.Full,size.Cpu);
        Assert.Null(size.Resident);
        Assert.Equal(32,TextureCalculator.Compute(spec with {FirstResident=1})!.Resident);
        Assert.Equal(64L,TextureCalculator.Compute(new(3,4,"RGB24",RowAlignment:8))!.Full);
        Assert.Equal(128L,TextureCalculator.Compute(new(8,8,"PVRTC_RGB4",true))!.Full);
    }

    [Fact]
    public void ArraysKeepTheirLayerCountAndVolumesShrink()
    {
        Assert.Equal(21L*6*3,TextureCalculator.Compute(new(4,4,"R8",true,Layers:3,Cube:true))!.Full);
        Assert.Equal(64+8+1,TextureCalculator.Compute(new(4,4,"R8",true,Depth:4))!.Full);
        Assert.Equal(64,TextureCalculator.Compute(new(16,8,"RG16",Maximum:8))!.Full);
        Assert.Null(TextureCalculator.Compute(new(32,32,"Ambiguous ETC2")));
        Assert.Throws<EngineeringException>(()=>TextureCalculator.Compute(new(4,2,"BC1",Cube:true)));
        Assert.Throws<EngineeringException>(()=>TextureCalculator.Compute(new(4,2,"BC1",Layers:2,Depth:2)));
        Assert.Throws<EngineeringException>(()=>TextureCalculator.Compute(new(4,2,"BC1",RowAlignment:3)));
    }

    [Fact]
    public void MsaaIncludesDepthAndAnOptionalSingleSampleResolve()
    {
        var spec=new RenderSpec(new(4,4,"RGBA32",true),"D24_UNorm_S8_UInt",4,true,true,"Harbor");
        Assert.Equal(128*4+84,TextureCalculator.Render(spec));
        Assert.Equal(128*4,TextureCalculator.Render(spec with {Resolve=false}));
        Assert.Null(TextureCalculator.Render(spec with {DepthFormat="unavailable"}));
    }

    [Fact]
    public void AudioChangesNeverUseSourceBitrateToEstimateStreamingOrCompressedPayload()
    {
        var a=new AudioSpec(48000L*120,48000,2,16,LoadPolicy.DecompressOnLoad,"Vorbis",false);
        Assert.Equal(23040000,AudioCalculator.Compute(a).Loaded);
        Assert.Equal(0,AudioCalculator.Compute(a).Preloaded);
        Assert.Null(AudioCalculator.Compute(a with { Load=LoadPolicy.CompressedInMemory }).Loaded);
        Assert.Null(AudioCalculator.Compute(a with { Load=LoadPolicy.Streaming }).Loaded);
        Assert.Equal(128,AudioCalculator.Compute(a with { Load=LoadPolicy.Streaming,BufferBytes=128 }).Loaded);
        Assert.Equal(230,AudioCalculator.Compute(a with { Load=LoadPolicy.CompressedInMemory,EncodedPayload=210,BufferBytes=20 }).Loaded);
        var mono=AudioCalculator.Project(a,1,24000,LoadPolicy.DecompressOnLoad);
        Assert.Equal(120d,mono.Seconds);
        Assert.Equal(5760000,AudioCalculator.Compute(mono).Loaded);
        Assert.Null(AudioCalculator.Project(a with { EncodedPayload=400 },1,0,LoadPolicy.CompressedInMemory).EncodedPayload);
    }

    [Fact]
    public void MeshStrideIncludesPaddingAndAttributesAreNotCountedTwice()
    {
        GeometrySpec mesh=new(120,60,16,[16,8],true,
            [new("Position","Float32",3,0),new("Color","UNorm8",4,0,12),new("UV0","Float16",2,1)],
            3,180,800,32);
        var size=GeometryCalculator.Compute(mesh);
        Assert.Equal(1440,size.ByAttribute["Position"]);
        Assert.Equal(480,size.ByAttribute["UV0"]);
        Assert.Equal(120*24,size.VertexBytes);
        Assert.Equal(120*24+120+180+32,size.Buffers);
        Assert.Equal(size.Buffers,size.Cpu);
        Assert.Equal(800,size.Animation);
        Assert.Equal(240,GeometryCalculator.Compute(mesh with { IndexBits=32 }).IndexBytes);
        Assert.Equal(0,GeometryCalculator.Compute(mesh with { Readable=false }).Cpu);
        Assert.Throws<EngineeringException>(()=>GeometryCalculator.Compute(mesh with { Strides=[8] }));
    }

    [Fact]
    public void PlatformConstraintsArePerProfile()
    {
        Assert.Equal(6,PlatformProfile.Defaults.Length);
        var test=new PlatformProfile("Demo phone",DeviceFamily.Android,12000,23000,true,["RGBA32","ASTC_5x5"],1024);
        test.Validate();
        Assert.Equal(FormatSupport.Typical,test.Compatibility(new(1024,1024,"ASTC_5x5")));
        Assert.Equal(FormatSupport.UnsupportedByProfile,test.Compatibility(new(1024,1024,"BC1")));
        Assert.Equal(FormatSupport.UnsupportedByProfile,test.Compatibility(new(2048,2048,"RGBA32")));
        Assert.Equal(FormatSupport.Unknown,test.Compatibility(new(32,32,"etc2-maybe")));
        Assert.Equal("Android",test.ImportTarget);
        Assert.True(test.Matches("Android"));
        Assert.False(test.Matches("WebGL"));
    }
}
