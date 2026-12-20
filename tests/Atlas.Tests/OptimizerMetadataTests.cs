using System.Buffers.Binary;
using Atlas.Optimizer;

namespace Atlas.Tests;

public sealed class OptimizerMetadataTests
{
    static CancellationToken Ct=>MediaLab.Token;
    static byte[] Chunk(string key,byte[] data)
    {
        byte[] content=[0,0,0,0,..System.Text.Encoding.ASCII.GetBytes(key),..data,0,0,0,0];
        BinaryPrimitives.WriteInt32BigEndian(content,data.Length);
        uint crc=uint.MaxValue;
        for(int i=4;i<content.Length-4;i++)
        {
            crc^=content[i];
            for(int j=0;j<8;j++)crc=(crc&1)==1?(crc>>1)^0xedb88320:crc>>1;
        }
        BinaryPrimitives.WriteUInt32BigEndian(content.AsSpan(content.Length-4),~crc);
        return content;
    }
    [Theory]
    [InlineData("png")]
    [InlineData("jpg")]
    [InlineData("webp")]
    public void MetadataRemovalIsOptInForTheSameFormat(string format)
    {
        using var lab=new MediaLab();
        var png=lab.Png(alpha:false);
        var dir=lab.Fixture.Destination;
        var path=Path.Combine(dir,"Tags."+format);
        var options=new Recipe(Family.Image,format);
        NativeImages.Encode(png,path,options,500000,Ct);
        byte[] raw=File.ReadAllBytes(path);
        var tag="Example\0AtlasTestTag"u8.ToArray();
        if(format=="png")
            raw=[..raw[..33],..Chunk("tEXt",tag),..(Count(raw,"sRGB"u8.ToArray())==0?Chunk("sRGB",[0]):Array.Empty<byte>()),..raw[33..]];
        else if(format=="jpg")
            raw=[..raw[..2],255,254,0,(byte)(tag.Length+2),..tag,..raw[2..]];
        else
        {
            byte[] flags=[.. "VP8X"u8.ToArray(),10,0,0,0,4,0,0,0,189,0,0,97,0,0];
            if(raw.AsSpan(12,4).SequenceEqual("VP8X"u8)){flags=[];raw[20]|=4;}
            raw=[..raw[..12],..flags,..raw[12..],.. "XMP "u8.ToArray(),(byte)tag.Length,0,0,0,..tag];
            if(tag.Length%2!=0)raw=[..raw,0];
            BinaryPrimitives.WriteInt32LittleEndian(raw.AsSpan(4),raw.Length-8);
        }
        File.WriteAllBytes(path,raw);
        foreach(bool strip in new[]{false,true})
        {
            var dest=Path.Combine(dir,$"TagTest{strip}.{format}");
            NativeImages.Encode(path,dest,options with {Strip=strip},500000,Ct);
            Assert.Equal(!strip,File.ReadAllBytes(dest).AsSpan().IndexOf(tag)>=0);
            Assert.Equal(190,NativeImages.Inspect(dest,format).Width);
            if(format=="png")Assert.Equal(1,Count(File.ReadAllBytes(dest),"sRGB"u8.ToArray()));
        }
    }
    static int Count(byte[] data,byte[] token)=>Enumerable.Range(0,data.Length-token.Length+1).Count(i=>
        data.AsSpan(i,token.Length).SequenceEqual(token));
    [Fact]
    public async Task LoadMeterMeasuresItsOwnProcess()
    {
        using var lab=new MediaLab();
        using var monitor=new ResourceMeter(lab.Runner);
        await Task.Delay(180,Ct);
        var stats=monitor.Sample();
        Assert.True(stats.Memory>0);
        Assert.InRange(stats.Cpu,0,100);
        if(stats.Gpu.HasValue)Assert.InRange(stats.Gpu.Value,0,100);
    }
}
