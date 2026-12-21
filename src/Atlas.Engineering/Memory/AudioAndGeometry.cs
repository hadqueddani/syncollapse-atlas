namespace Atlas.Engineering;

public enum LoadPolicy { Unknown, DecompressOnLoad, CompressedInMemory, Streaming }
public sealed record AudioSpec(long Frames, int Frequency, int Channels, int Bits, LoadPolicy Load, string Codec,
    bool? Preload = null, long? EncodedPayload = null, long? BufferBytes = null, bool Music = false, bool TimingCritical = false)
{
    public double Seconds => (double)Frames/Frequency;
}
public sealed record AudioSize(long Decoded,long? Loaded,long? Preloaded,long? Buffers);

public static class AudioCalculator
{
    public static AudioSize Compute(AudioSpec a)
    {
        Guard.Text(a.Codec,96);
        Guard.Require(a.Frames is >=1 and <= 4_000_000_000_000L && a.Frequency is >=1000 and <= 768000 &&
            a.Channels is >=1 and <=128 && a.Bits is 8 or 16 or 24 or 32 or 64 && Enum.IsDefined(a.Load),"geometry");
        Guard.Bytes(a.EncodedPayload,a.BufferBytes);
        long decoded=checked(a.Frames*a.Channels*(a.Bits/8));
        long? loaded = a.Load switch
        {
            LoadPolicy.DecompressOnLoad => checked(decoded+(a.BufferBytes??0)),
            LoadPolicy.CompressedInMemory => checked(a.EncodedPayload+(a.BufferBytes??0)),
            LoadPolicy.Streaming => a.BufferBytes,
            _ => null
        };
        return new(decoded,loaded,a.Preload==true?loaded:a.Preload==false?0:null,a.BufferBytes);
    }

    public static AudioSpec Project(AudioSpec a,int channels,int frequency,LoadPolicy load,int bits=0)
    {
        Compute(a);
        if (frequency==0) frequency=a.Frequency;
        if (channels==0) channels=a.Channels;
        if (bits==0) bits=a.Bits;
        if (load==LoadPolicy.Unknown) load=a.Load;
        bool same=frequency==a.Frequency && channels==a.Channels && bits==a.Bits;
        var result=a with
        {
            Channels=channels, Frequency=frequency, Load=load, Bits=bits,
            Frames=checked((long)Math.Round((decimal)a.Frames*frequency/a.Frequency,MidpointRounding.AwayFromZero)),
            EncodedPayload=same?a.EncodedPayload:null, BufferBytes=same && load==a.Load?a.BufferBytes:null
        };
        Compute(result);
        return result;
    }
}

public sealed record VertexAttribute(string Name, string Format, int Dimension, int Stream, int Offset=0);
public sealed record GeometrySpec(int Vertices,long Indices,int IndexBits,int[] Strides,bool Readable,
    VertexAttribute[]? Attributes=null, int BlendShapes=0,long? BlendBytes=null,long? AnimationBytes=null,
    long? ExtraWeights=null,string Compression="");
public sealed record GeometrySize(long VertexBytes,long IndexBytes,long Buffers,long Cpu,long? Animation,
    Dictionary<string,long> ByAttribute);

public static class GeometryCalculator
{
    public static int Component(string format) => format switch
    {
        "Float32" or "SInt32" or "UInt32" => 4,
        "Float16" or "UNorm16" or "SNorm16" or "UInt16" or "SInt16" => 2,
        "UNorm8" or "SNorm8" or "UInt8" or "SInt8" => 1,
        _ => 0
    };

    public static GeometrySize Compute(GeometrySpec mesh)
    {
        Guard.Require(mesh.Vertices>=0 && mesh.Indices>=0 && mesh.IndexBits is 16 or 32 && mesh.Strides is { Length: >0 and <=16 } &&
            mesh.Strides.All(x=>x is >=0 and <=8192) && mesh.Strides.Any(x=>x>0) && mesh.BlendShapes>=0 &&
            (mesh.Attributes?.Length ?? 0)<=128,"geometry");
        Guard.Text(mesh.Compression,96);
        Guard.Bytes(mesh.BlendBytes,mesh.AnimationBytes,mesh.ExtraWeights);
        Dictionary<string,long> breakdown = [];
        checked
        {
            foreach (var item in mesh.Attributes ?? [])
            {
                if(item is null) throw new EngineeringException("geometry");
                Guard.Text(item.Name,128,true);
                Guard.Text(item.Format,64,true);
                int size=Component(item.Format);
                Guard.Require(item.Dimension is >=1 and <=4 && item.Stream>=0 && item.Stream<mesh.Strides!.Length &&
                    item.Offset>=0 && item.Offset+item.Dimension*size<=mesh.Strides[item.Stream],"geometry");
                if (size>0) breakdown[item.Name]=breakdown.GetValueOrDefault(item.Name)+(long)size*item.Dimension*mesh.Vertices;
            }
            long vertices=(long)mesh.Vertices*mesh.Strides!.Sum();
            long indices=mesh.Indices*(mesh.IndexBits/8);
            long buffers=vertices+indices+(mesh.BlendBytes??0)+(mesh.ExtraWeights??0);
            return new(vertices,indices,buffers,mesh.Readable?buffers:0,mesh.AnimationBytes,breakdown);
        }
    }
}
