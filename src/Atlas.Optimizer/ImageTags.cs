using System.Buffers.Binary;
using Atlas.Core;
using Atlas.Infrastructure;

namespace Atlas.Optimizer;

/// <summary>Carry selected ancillary data when recompressing the same still format. No pixel buffers are duplicated.</summary>
internal sealed class ImageTags
{
    readonly MemoryStream color=new(),tags=new();
    int webpFeatures;
    public bool HasColor=>color.Length!=0;
    public bool HasTags=>tags.Length!=0;
    public static ImageTags Read(string path,Recipe recipe,CancellationToken ct)
    {
        var result=new ImageTags();
        if(Formats.Suffix(path)!=recipe.Format || recipe.Strip && !recipe.KeepProfile)return result;
        using var source=Streams.Read(path);
        var header=new byte[16];
        void Save(MemoryStream output,long start,long count)
        {
            if(count+result.tags.Length+result.color.Length>8*Units.MiB)throw new MediaException("metadata-limit");
            source.Position=start;
            int offset=(int)output.Length;
            output.SetLength(offset+count);
            source.ReadExactly(output.GetBuffer().AsSpan(offset,(int)count));
        }
        var name=recipe.Format;
        source.Position=name switch { "png"=>8, "jpg"=>2, "webp"=>12, _=>source.Length };
        for(int chunks=0;source.Position<source.Length;chunks++)
        {
            ct.ThrowIfCancellationRequested();
            if(chunks>=65536)throw new MediaException("limit");
            long begin=source.Position;
            if(name=="jpg")
            {
                if(source.ReadByte()!=255)throw new MediaException("corrupt");
                int id;
                do { id=source.ReadByte(); } while(id==255);
                if(id is 0xda or 0xd9)break;
                if(id<0)throw new MediaException("corrupt");
                if(id==1 || id is >=0xd0 and <=0xd7)continue;
                begin=source.Position-2;
                source.ReadExactly(header.AsSpan(0,2));
                long n=BinaryPrimitives.ReadUInt16BigEndian(header);
                if(n<2 || begin+n+2>source.Length)throw new MediaException("corrupt");
                if(id==0xe2 && n>=16 && recipe.KeepProfile)
                {
                    source.ReadExactly(header.AsSpan(0,12));
                    if(header.AsSpan(0,12).SequenceEqual("ICC_PROFILE\0"u8))Save(result.color,begin,n+2);
                }
                if(!recipe.Strip && id is 0xe1 or 0xed or 0xfe)Save(result.tags,begin,n+2);
                source.Position=begin+n+2;
            }
            else
            {
                source.ReadExactly(header.AsSpan(0,8));
                string key=System.Text.Encoding.ASCII.GetString(header,name=="png"?4:0,4);
                if(key=="IEND")break;
                long size=name=="png"?(long)BinaryPrimitives.ReadUInt32BigEndian(header)+12:
                    (long)BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(4))+8;
                if(name=="webp")size+=size&1;
                if(begin+size>source.Length)throw new MediaException("corrupt");
                if(name=="png")
                {
                    if(recipe.KeepProfile && key is "iCCP" or "sRGB" or "gAMA" or "cHRM")Save(result.color,begin,size);
                    if(!recipe.Strip && key is "eXIf" or "tEXt" or "zTXt" or "iTXt" or "tIME" or "pHYs")
                        Save(result.tags,begin,size);
                }
                else
                {
                    if(recipe.KeepProfile && key=="ICCP"){Save(result.color,begin,size);result.webpFeatures|=32;}
                    if(!recipe.Strip && key is "EXIF" or "XMP ")
                    {
                        Save(result.tags,begin,size);
                        result.webpFeatures|=key=="EXIF"?8:4;
                    }
                }
                source.Position=begin+size;
            }
        }
        return result;
    }

    public void Restore(FileStream output,string format,int width,int height,bool alpha,CancellationToken ct)
    {
        if(!HasColor && !HasTags)return;
        if(format!="webp")
        {
            Insert(output,format=="png"?33:2,[..color.ToArray(),..tags.ToArray()],ct);
            return;
        }
        Span<byte> header=stackalloc byte[21];
        output.Position=0;
        output.ReadExactly(header);
        bool extended=header.Slice(12,4).SequenceEqual("VP8X"u8);
        int flags=webpFeatures|(alpha?16:0);
        if(extended)
        {
            output.Position=20;
            output.WriteByte((byte)(header[20]|flags));
        }
        else
        {
            byte[] vp8x=new byte[18];
            "VP8X"u8.CopyTo(vp8x);
            vp8x[4]=10;
            vp8x[8]=(byte)flags;
            BinaryPrimitives.WriteInt32LittleEndian(vp8x.AsSpan(12),width-1);
            vp8x[15]=(byte)(height-1);
            vp8x[16]=(byte)((height-1)>>8);
            vp8x[17]=(byte)((height-1)>>16);
            Insert(output,12,vp8x,ct);
        }
        if(HasColor)Insert(output,30,color.ToArray(),ct);
        output.Position=output.Length;
        tags.WriteTo(output);
        output.Position=4;
        BinaryPrimitives.WriteUInt32LittleEndian(header,checked((uint)(output.Length-8)));
        output.Write(header[..4]);
    }

    // The destination is our private, unverified staging file and still held exclusively.
    static void Insert(FileStream output,int offset,byte[] payload,CancellationToken ct)
    {
        var buffer=new byte[64*1024];
        long end=output.Length;
        if(end<offset)throw new MediaException("encode");
        output.SetLength(end+payload.Length);
        while(end>offset)
        {
            ct.ThrowIfCancellationRequested();
            int size=(int)Math.Min(buffer.Length,end-offset);
            end-=size;
            output.Position=end;
            output.ReadExactly(buffer.AsSpan(0,size));
            output.Position=end+payload.Length;
            output.Write(buffer,0,size);
        }
        output.Position=offset;
        output.Write(payload);
    }
}
