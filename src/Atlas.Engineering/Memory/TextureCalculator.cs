using System.Numerics;
using System.Text.Json.Serialization;

namespace Atlas.Engineering;

public sealed record TextureSpec(int Width,int Height,string Format,bool Mipmaps=false,bool Readable=false,
    int Layers=1,int Depth=1,bool Cube=false,int Maximum=0,int MipCount=0,bool Streaming=false,
    int? FirstResident=null, int RowAlignment=1);

public sealed record RenderSpec(TextureSpec Color, string DepthFormat="", int Samples=1, bool Resolve=false,
    bool Temporary=false, string Camera="");

public readonly record struct PixelBlock(int X, int Y, int Bytes, int Channels, int MinBlocks=1)
{
    public double BitsPerPixel => 8d*Bytes/(X*Y);
    public bool Compressed => X>1 || Y>1;
}
public sealed record TextureLevel(int Level,int Width,int Height,int Depth,long Bytes);
public sealed record TextureSize(int Width,int Height,PixelBlock Block,TextureLevel[] Levels,long Full,long? Resident,long Cpu);

public static class TextureCalculator
{
    static readonly Dictionary<string,PixelBlock> Table = BuildTable();
    public static readonly string[] Formats =
    [
        "RGBA32","ARGB32","RGB24","R8","R16","RG16","RGBAHalf","RGBAFloat",
        "BC1","BC3","BC4","BC5","BC6H","BC7","ETC_RGB4","ETC2_RGB","ETC2_RGBA1","ETC2_RGBA8",
        "ASTC_4x4","ASTC_5x5","ASTC_6x6","ASTC_8x8","ASTC_10x10","ASTC_12x12",
        "PVRTC_RGB2","PVRTC_RGBA2","PVRTC_RGB4","PVRTC_RGBA4"
    ];

    static Dictionary<string,PixelBlock> BuildTable()
    {
        Dictionary<string,PixelBlock> table = new(StringComparer.OrdinalIgnoreCase);
        void Add(PixelBlock block, params string[] names) { foreach (string name in names) table.Add(name,block); }
        Add(new(1,1,1,1),"R8","Alpha8","S8");
        Add(new(1,1,2,1),"R16","RHalf","D16");
        Add(new(1,1,2,2),"RG16","R8G8");
        Add(new(1,1,2,3),"RGB565","R5G6B5","B5G6R5");
        Add(new(1,1,2,4),"RGBA4444","ARGB4444","R4G4B4A4","B4G4R4A4");
        Add(new(1,1,3,3),"RGB24","R8G8B8","B8G8R8");
        Add(new(1,1,3,1),"D24");
        Add(new(1,1,4,1),"RFloat","R32","D32","D24_UNorm_S8_UInt","Depth24Stencil8");
        Add(new(1,1,8,1),"D32_SFloat_S8_UInt","Depth32Stencil8");
        Add(new(1,1,4,2),"RGHalf","RG32","R16G16");
        Add(new(1,1,4,3),"B10G11R11_UFloatPack32","RGB9e5Float","RGB111110Float");
        Add(new(1,1,4,4),"ARGB32","RGBA32","BGRA32","R8G8B8A8","B8G8R8A8","A2B10G10R10_UNormPack32");
        Add(new(1,1,6,3),"RGB48","R16G16B16");
        Add(new(1,1,8,2),"RGFloat","R32G32");
        Add(new(1,1,8,4),"RGBAHalf","ARGBHalf","RGBA64","R16G16B16A16");
        Add(new(1,1,12,3),"R32G32B32");
        Add(new(1,1,16,4),"RGBAFloat","ARGBFloat","R32G32B32A32");
        Add(new(4,4,8,3),"DXT1","BC1","DXT1Crunched","RGB_DXT1","ETC","ETC_RGB4","ETC_RGB4Crunched",
            "RGB_ETC","RGB_ETC2","ETC2_RGB","ETC_RGB4_3DS");
        Add(new(4,4,8,4),"RGBA_DXT1","DXT1A","ETC2_RGBA1","RGB_A1_ETC2");
        Add(new(4,4,16,4),"BC2","DXT3","RGBA_DXT3","BC3","DXT5","DXT5Crunched","RGBA_DXT5","BC7","RGBA_BC7",
            "ETC2_RGBA8","ETC2_RGBA8Crunched","RGBA_ETC2");
        Add(new(4,4,8,1),"BC4","R_BC4","EAC_R","EAC_R_SIGNED","R_EAC");
        Add(new(4,4,16,2),"BC5","RG_BC5","EAC_RG","EAC_RG_SIGNED","RG_EAC");
        Add(new(4,4,16,3),"BC6H","RGB_BC6H");
        Add(new(8,4,8,3,2),"PVRTC_RGB2","RGB_PVRTC_2Bpp");
        Add(new(8,4,8,4,2),"PVRTC_RGBA2","RGBA_PVRTC_2Bpp");
        Add(new(4,4,8,3,2),"PVRTC_RGB4","RGB_PVRTC_4Bpp");
        Add(new(4,4,8,4,2),"PVRTC_RGBA4","RGBA_PVRTC_4Bpp");
        foreach (int size in new[]{4,5,6,8,10,12})
        {
            string dim=$"{size}x{size}";
            Add(new(size,size,16,4),"ASTC_"+dim,"ASTC_HDR_"+dim,"ASTC_RGBA_"+dim,"RGBA_ASTC"+dim,"RGBA_ASTC_"+dim);
            Add(new(size,size,16,3),"ASTC_RGB_"+dim);
        }
        return table;
    }

    public static PixelBlock? Format(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (Table.TryGetValue(value,out var spec)) return spec;
        int suffix = value.LastIndexOf('_');
        if (suffix>0 && value[(suffix+1)..].ToUpperInvariant() is "UNORM" or "SNORM" or "SFLOAT" or "UFLOAT" or "SRGB" or "UINT" or "SINT"
            && Table.TryGetValue(value[..suffix],out spec)) return spec;
        return null;
    }

    public static TextureSize? Compute(TextureSpec input)
    {
        Validate(input);
        if (Format(input.Format) is not PixelBlock block) return null;
        checked
        {
            int w=input.Width,h=input.Height,d=input.Depth;
            if (input.Maximum>0 && Math.Max(w,h)>input.Maximum)
            {
                int max=Math.Max(w,h);
                w=Math.Max(1,(int)((w*(long)input.Maximum+max/2)/max));
                h=Math.Max(1,(int)((h*(long)input.Maximum+max/2)/max));
            }
            int width=w,height=h;
            int possible=BitOperations.Log2((uint)Math.Max(Math.Max(w,h),d))+1;
            int count=!input.Mipmaps?1:input.MipCount>0 ? Math.Min(possible,input.MipCount) : possible;
            Guard.Require(input.FirstResident is null || input.FirstResident < count,"geometry");
            TextureLevel[] levels=new TextureLevel[count];
            long total=0,resident=0;
            for(int level=0;level<count;level++)
            {
                long blocksX=Math.Max(block.MinBlocks,(w+block.X-1)/block.X);
                long blocksY=Math.Max(block.MinBlocks,(h+block.Y-1)/block.Y);
                long pitch=(blocksX*block.Bytes+input.RowAlignment-1)/input.RowAlignment*input.RowAlignment;
                long bytes=pitch*blocksY*d*input.Layers*(input.Cube?6L:1L);
                levels[level]=new(level,w,h,d,bytes);
                total+=bytes;
                if (level>=(input.FirstResident??0)) resident+=bytes;
                w=Math.Max(1,w/2); h=Math.Max(1,h/2); d=Math.Max(1,d/2);
            }
            return new(width,height,block,levels,total,input.Streaming && !input.FirstResident.HasValue?null:resident,
                input.Readable?total:0);
        }
    }

    internal static void Validate(TextureSpec spec)
    {
        Guard.Text(spec.Format,96,true);
        Guard.Require(spec.Width is >= 1 and <= 131072 && spec.Height is >= 1 and <= 131072 &&
            spec.Depth is >= 1 and <= 16384 && spec.Layers is >= 1 and <= 65536 &&
            spec.Maximum is >=0 and <=131072 && spec.MipCount is >=0 and <=32 && spec.FirstResident is null or >=0 and <32 &&
            spec.RowAlignment is >=1 and <=65536 && BitOperations.IsPow2(spec.RowAlignment) &&
            (spec.Depth==1 || !spec.Cube && spec.Layers==1) && (!spec.Cube || spec.Width==spec.Height),"geometry");
    }

    public static long? Render(RenderSpec input)
    {
        Guard.Require(input.Samples is 1 or 2 or 4 or 8 or 16, "geometry");
        Guard.Text(input.DepthFormat,96);
        Guard.Text(input.Camera,256);
        Validate(input.Color);
        bool depthOnly=input.Color.Format=="None";
        long depth=0;
        if (input.DepthFormat is not ("" or "None"))
        {
            // "Depth" alone is an API request, not a reported depth/stencil representation.
            if (input.DepthFormat is not ("S8" or "S8_UInt" or "D16" or "D16_UNorm" or "D24" or "D24_UNorm" or
                "D32" or "D32_SFloat" or "D24_UNorm_S8_UInt" or "Depth24Stencil8" or "D32_SFloat_S8_UInt" or "Depth32Stencil8"))
                return null;
            depth=Compute(input.Color with { Format=input.DepthFormat,Mipmaps=false,FirstResident=null })!.Full;
        }
        if(depthOnly)return depth==0?null:checked(depth*input.Samples);
        var color=Compute(input.Color);
        if (color==null) return null;
        // Multisampled surfaces use the base level. A separate single-sample resolve may hold a mip chain.
        return checked(input.Samples==1 ? color.Full+depth : (color.Levels[0].Bytes+depth)*input.Samples+
            (input.Resolve ? color.Full : 0));
    }
}
