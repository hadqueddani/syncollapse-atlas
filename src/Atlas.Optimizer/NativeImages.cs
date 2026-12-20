using System.Buffers.Binary;
using Atlas.Core;
using Atlas.Infrastructure;
using SkiaSharp;

namespace Atlas.Optimizer;

public sealed record Frame(byte[] Bgra, int Width, int Height);

public static class NativeImages
{
    public static bool CanRead(string format)=>format is "png" or "jpg" or "bmp" or "webp" or "gif";
    public static bool CanWrite(string format)=>format is "png" or "jpg" or "webp";
    public static bool CanConvert(MediaInfo input, Recipe recipe) =>
        input.Family==Family.Image && CanRead(input.Format) && CanWrite(recipe.Format) &&
        input.Frames<=1 && !input.Rotated && input.Depth<=8 && !input.Hdr;

    public static MediaInfo Inspect(string path,string format)
    {
        using var file=Streams.Read(path);
        using var codec=SKCodec.Create(file) ?? throw new MediaException("corrupt");
        var raw=codec.Info;
        var real=codec.EncodedFormat switch
        {
            SKEncodedImageFormat.Png=>"png", SKEncodedImageFormat.Jpeg=>"jpg",
            SKEncodedImageFormat.Bmp=>"bmp", SKEncodedImageFormat.Gif=>"gif",
            SKEncodedImageFormat.Webp=>"webp",_=>"unknown"
        };
        if(real!=format) throw new MediaException("mismatch");
        int depth=8;
        int frames=1;
        bool icc=false,metadata=false;
        bool high=raw.ColorType is SKColorType.RgbaF16 or SKColorType.RgbaF32;
        if (format=="png")
        {
            using var header=Streams.Read(path);
            header.Position=8;
            Span<byte> h=stackalloc byte[8];
            for(int i=0;i<16384 && header.Position<header.Length;i++)
            {
                header.ReadExactly(h);
                long n=BinaryPrimitives.ReadUInt32BigEndian(h);
                long end=checked(header.Position+n+4);
                if(end>header.Length)throw new MediaException("corrupt");
                string tag=System.Text.Encoding.ASCII.GetString(h[4..]);
                if(tag=="IHDR" && n==13)
                {
                    header.Position+=8;
                    depth=header.ReadByte();
                }
                if(tag=="acTL" && n==8)
                {
                    header.ReadExactly(h);
                    frames=Math.Max(2,BinaryPrimitives.ReadInt32BigEndian(h));
                }
                if(tag=="iCCP")icc=true;
                if(tag=="cICP")high=true;
                if(tag is "eXIf" or "tEXt" or "iTXt" or "zTXt")metadata=true;
                if(tag=="IEND")break;
                header.Position=end;
            }
        }
        if(format is "jpg" or "webp")
        {
            using var sample=Streams.Read(path);
            var bytes=new byte[Math.Min(sample.Length,128*1024)];
            sample.ReadExactly(bytes);
            icc=bytes.AsSpan().IndexOf("ICC_PROFILE"u8)>=0 || bytes.AsSpan().IndexOf("ICCP"u8)>=0;
            metadata=bytes.AsSpan().IndexOf("Exif"u8)>=0 || bytes.AsSpan().IndexOf("EXIF"u8)>=0 ||
                bytes.AsSpan().IndexOf("XMP"u8)>=0 || bytes.AsSpan().IndexOf("http://ns.adobe.com"u8)>=0;
        }
        if(format is "webp" or "gif") frames=Math.Max(1,codec.FrameCount);
        using var color=raw.ColorSpace;
        icc |= color!=null && !color.IsSrgb;
        return new(Family.Image,format,real,raw.Width,raw.Height,Depth:depth,
            Pixels:raw.ColorType.ToString(),Alpha:raw.AlphaType!=SKAlphaType.Opaque,
            ColorSpace:color==null? null : color.IsSrgb ? "sRGB":"ICC",Profile:icc,Hdr:high,Frames:frames,
            Rotated:codec.EncodedOrigin!=SKEncodedOrigin.TopLeft,Metadata:metadata,VisualTracks:1);
    }

    public static (int W,int H) Fit(int w,int h,int edge,bool even=false)
    {
        double ratio=edge==0 ? 1 : Math.Min(1,(double)edge/Math.Max(w,h));
        int Dim(int x) => even ? Math.Max(2,(int)Math.Round(x*ratio/2)*2) : Math.Max(1,(int)Math.Round(x*ratio));
        return (Dim(w),Dim(h));
    }

    static SKBitmap Decode(string path,long limit,CancellationToken ct,bool preserveColor=true, int sample=0)
    {
        ct.ThrowIfCancellationRequested();
        using var input=Streams.Read(path);
        using var codec=SKCodec.Create(input) ?? throw new MediaException("corrupt");
        var info=codec.Info;
        var size=sample==0 ? info.Size : codec.GetScaledDimensions(Math.Min(1f,(float)sample/Math.Max(info.Width,info.Height)));
        if(size.Width<1 || size.Height<1 || (long)size.Width*size.Height>limit)throw new MediaException("limit");
        using var color=info.ColorSpace;
        using var srgb=SKColorSpace.CreateSrgb();
        var target=new SKImageInfo(size.Width,size.Height,SKColorType.Bgra8888,
            info.AlphaType==SKAlphaType.Opaque?SKAlphaType.Opaque:SKAlphaType.Unpremul,preserveColor?color:srgb);
        var pixels=new SKBitmap();
        try
        {
            if(!pixels.TryAllocPixels(target) || codec.GetPixels(target,pixels.GetPixels())!=SKCodecResult.Success)
                throw new MediaException("corrupt");
            ct.ThrowIfCancellationRequested();
            return pixels;
        }
        catch { pixels.Dispose();throw; }
    }

    public static void Encode(string path, string temp, Recipe recipe,long limit,CancellationToken ct)
    {
        using var target=new FileStream(temp,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,65536,FileOptions.SequentialScan);
        Encode(path,target,recipe,limit,ct);
    }

    internal static void Encode(string path,FileStream output,Recipe recipe,long limit,CancellationToken ct)
    {
        using var raw=Decode(path,limit,ct,recipe.KeepProfile);
        var (w,h)=Fit(raw.Width,raw.Height,recipe.MaxEdge);
        using var resized=w==raw.Width && h==raw.Height ? null:raw.Resize(new SKSizeI(w,h),new SKSamplingOptions(SKFilterMode.Linear))
            ?? throw new MediaException("encode");
        var data=resized??raw;
        if (recipe.FlattenAlpha && data.AlphaType!=SKAlphaType.Opaque)
        {
            var bytes=data.GetPixelSpan();
            for(int i=0;i<bytes.Length;i+=4)
            {
                // Composite on a neutral black background only when the user has requested it.
                for(int c=i;c<i+3;c++) bytes[c]=(byte)((bytes[c]*bytes[i+3]+127)/255);
                bytes[i+3]=255;
            }
            data.NotifyPixelsChanged();
        }
        ct.ThrowIfCancellationRequested();
        var tags=ImageTags.Read(path,recipe,ct);
        using var map=tags.HasColor?new SKPixmap(data.Info.WithColorSpace(null),data.GetPixels(),data.RowBytes):data.PeekPixels();
        bool ok=recipe.Format switch
        {
            "png"=>map.Encode(output,new SKPngEncoderOptions(SKPngEncoderFilterFlags.AllFilters,recipe.Compression)),
            "webp"=>map.Encode(output,new SKWebpEncoderOptions(recipe.Lossless?SKWebpEncoderCompression.Lossless:
                SKWebpEncoderCompression.Lossy,recipe.Quality)),
            "jpg"=>map.Encode(output,SKEncodedImageFormat.Jpeg,recipe.Quality),
            _=>false
        };
        if(!ok)throw new MediaException("encode");
        tags.Restore(output,recipe.Format,w,h,!recipe.FlattenAlpha && data.AlphaType!=SKAlphaType.Opaque,ct);
        output.Flush(true);
        ct.ThrowIfCancellationRequested();
    }

    public static Frame Preview(string path,int edge,long limit,CancellationToken ct)
    {
        using var raw=Decode(path,limit,ct,false,edge);
        var (w,h)=Fit(raw.Width,raw.Height,edge);
        using var resized=raw.Resize(new SKSizeI(w,h),new SKSamplingOptions(SKFilterMode.Linear))
            ?? throw new MediaException("corrupt");
        return new(resized.GetPixelSpan().ToArray(),w,h);
    }

    public static (double? Psnr,bool Identical) Verify(string source,string output,MediaInfo original,
        MediaInfo result,long limit,CancellationToken ct)
    {
        using var after=Decode(output,limit,ct);
        if(original.Width!=result.Width || original.Height!=result.Height)return (null,false);
        using var before=Decode(source,limit,ct);
        return Compare(before.GetPixelSpan(),after.GetPixelSpan(),ct);
    }

    public static (double? Psnr,bool Identical) Compare(ReadOnlySpan<byte> a,ReadOnlySpan<byte> b,CancellationToken ct)
    {
        if(a.Length!=b.Length || a.Length==0)return (null,false);
        long sum=0;
        for(int i=0;i<a.Length;i++)
        {
            if((i&0xffff)==0)ct.ThrowIfCancellationRequested();
            int d=a[i]-b[i]; sum+=(long)d*d;
        }
        return sum==0 ? (null,true) : (Math.Round(10*Math.Log10(65025d*a.Length/sum),3),false);
    }
}
