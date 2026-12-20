using Atlas.Infrastructure;
using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Atlas.Optimizer;

/// <summary>Scan GIF blocks without decompressing frames. Delays are measured in centiseconds.</summary>
public sealed record GifTiming(int Frames,int Loops,int LastDelay,string DelaysSha256)
{
    internal static GifTiming Read(string file,CancellationToken ct)
    {
        using var input=Streams.Read(file);
        using var timing=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> bytes=stackalloc byte[255];
        int Byte()
        {
            int value=input.ReadByte();
            return value<0?throw new MediaException("corrupt"):value;
        }
        void Palette(int flags)
        {
            if((flags&128)!=0)input.Seek(6L<<(flags&7),SeekOrigin.Current);
        }
        void SubBlocks()
        {
            Span<byte> buffer=stackalloc byte[255];
            while(Byte() is >0 and var n)
            {
                ct.ThrowIfCancellationRequested();
                input.ReadExactly(buffer[..n]);
            }
        }
        input.ReadExactly(bytes[..13]);
        if(!bytes[..6].SequenceEqual("GIF87a"u8) && !bytes[..6].SequenceEqual("GIF89a"u8))
            throw new MediaException("corrupt");
        Palette(bytes[10]);
        int frames=0,loops=-1,delay=0,last=0;
        while(true)
        {
            ct.ThrowIfCancellationRequested();
            switch(Byte())
            {
                case 0x3B:
                    if(frames==0)throw new MediaException("corrupt");
                    return new(frames,loops,last,Convert.ToHexStringLower(timing.GetHashAndReset()));
                case 0x2C:
                    input.ReadExactly(bytes[..9]);
                    Palette(bytes[8]);
                    _=Byte(); // minimum LZW code size
                    SubBlocks();
                    BinaryPrimitives.WriteUInt16LittleEndian(bytes,(ushort)delay);
                    timing.AppendData(bytes[..2]);
                    frames=checked(frames+1);
                    last=delay;
                    delay=0;
                    break;
                case 0x21:
                    int kind=Byte(),count=Byte();
                    if(count==0)break;
                    input.ReadExactly(bytes[..count]);
                    if(kind==0xF9 && count==4)
                        delay=BinaryPrimitives.ReadUInt16LittleEndian(bytes[1..]);
                    if(kind==0xFF && count==11 && (bytes[..11].SequenceEqual("NETSCAPE2.0"u8) ||
                        bytes[..11].SequenceEqual("ANIMEXTS1.0"u8)))
                    {
                        if(Byte()!=3 || Byte()!=1)throw new MediaException("animated");
                        input.ReadExactly(bytes[..2]);
                        loops=BinaryPrimitives.ReadUInt16LittleEndian(bytes);
                    }
                    SubBlocks();
                    break;
                default: throw new MediaException("corrupt");
            }
        }
    }
}
