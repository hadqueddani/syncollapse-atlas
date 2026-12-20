using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using Atlas.Core;
using Atlas.Infrastructure;

namespace Atlas.Backups;

public sealed record BackupOptions(bool Incremental=false, bool IncludeCaches=false, bool IncludeGit=true);
public sealed record ArchiveInfo(string Key, string ProjectName, string UnityVersion, long Utc, BackupOptions Options,
    long Bytes, int Files, int Folders, long ArchiveBytes, int Reused, string Digest, IReadOnlyList<string> RequiredPacks);

internal sealed record Payload(Entry Item, Guid Owner, long Offset, string Hash);
internal sealed record ArchiveBook(ArchiveInfo Info, List<Payload> Rows);
internal sealed record Envelope(Guid Id,long Start,string Digest);

internal sealed class ContentPipe : IDisposable
{
    readonly byte[] buffer=ArrayPool<byte>.Shared.Rent(128*1024);
    readonly IncrementalHash hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

    public string Copy(Stream input, long size, Stream? output, CancellationToken ct, Action<long>? progress=null)
    {
        long done=0;
        while (done<size)
        {
            ct.ThrowIfCancellationRequested();
            int n=input.Read(buffer,0,(int)Math.Min(buffer.Length,size-done));
            if (n==0) throw new InvalidDataException("Truncated backup data or a changed source file.");
            hash.AppendData(buffer,0,n);
            output?.Write(buffer,0,n);
            done+=n;
            progress?.Invoke(done);
        }
        ct.ThrowIfCancellationRequested();
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    public void Dispose() { hash.Dispose(); ArrayPool<byte>.Shared.Return(buffer,true); }
}

/// <summary>Local v1 packs. Little-endian lengths, bounded UTF-8 fields, uncompressed extents and a trailing hashed manifest.</summary>
internal static class ArchiveFormat
{
    static readonly byte[] Magic = "SYNATLS1"u8.ToArray();
    static readonly byte[] Footer = "ATLSEND1"u8.ToArray();
    static readonly Encoding Utf8 = new UTF8Encoding(false,true);
    public const int HeaderBytes=24;
    const int FooterBytes=48;
    public const int MaxRows=2_000_000;
    const long MaxIndex=384*Units.MiB;
    const int MaxVolumes=4096;

    public static void Begin(FileStream output, Guid id)
    {
        output.Write(Magic);
        output.Write(id.ToByteArray());
    }

    static void WriteText(BinaryWriter writer,string value)
    {
        var bytes=Utf8.GetBytes(value);
        if (bytes.Length>128000) throw new InvalidDataException("Archive field exceeds the size limit.");
        writer.Write(bytes.Length);
        writer.Write(bytes);
    }

    static string Text(BinaryReader reader,int limit=128000)
    {
        int size=reader.ReadInt32();
        if (size<0 || size>limit) throw new InvalidDataException("Invalid backup field length.");
        return Utf8.GetString(Bytes(reader,size));
    }

    static byte[] Bytes(BinaryReader reader,int n)
    {
        var data=reader.ReadBytes(n);
        if (data.Length!=n) throw new InvalidDataException("Truncated archive.");
        return data;
    }

    public static string Finish(FileStream output,Project project,Guid id,long utc,BackupOptions options,
        List<Payload> rows,CancellationToken ct)
    {
        long start=output.Position;
        using var sha=SHA256.Create();
        using (var hashed=new CryptoStream(output,sha,CryptoStreamMode.Write,true))
        using (var writer=new BinaryWriter(hashed,Utf8,true))
        {
            writer.Write(id.ToByteArray());
            writer.Write(utc);
            writer.Write((byte)((options.Incremental?1:0)|(options.IncludeCaches?2:0)|(options.IncludeGit?4:0)));
            WriteText(writer,project.Name);
            WriteText(writer,project.Info.Version);
            writer.Write(rows.Count);
            foreach (var row in rows)
            {
                ct.ThrowIfCancellationRequested();
                writer.Write(row.Item.Directory);
                WriteText(writer,row.Item.Relative);
                writer.Write(row.Item.Utc);
                if (row.Item.Directory) continue;
                writer.Write(row.Item.Bytes);
                writer.Write(row.Owner.ToByteArray());
                writer.Write(row.Offset);
                writer.Write(Convert.FromHexString(row.Hash));
            }
            writer.Flush();
            hashed.FlushFinalBlock();
        }
        if (output.Position-start>MaxIndex) throw new InvalidDataException("Manifest exceeds the v1 storage limit.");
        using var trailer=new BinaryWriter(output,Utf8,true);
        trailer.Write(start);
        trailer.Write(sha.Hash!);
        trailer.Write(Footer);
        trailer.Flush();
        output.Flush(true);
        return Convert.ToHexStringLower(sha.Hash!);
    }

    public static Envelope Header(Stream input)
    {
        if (input.Length<HeaderBytes+FooterBytes+37) throw new InvalidDataException("Incomplete or unsupported backup.");
        using var reader=new BinaryReader(input,Utf8,true);
        input.Position=0;
        if (!Bytes(reader,8).SequenceEqual(Magic)) throw new InvalidDataException("Unsupported backup format.");
        var id=new Guid(Bytes(reader,16));
        input.Position=input.Length-FooterBytes;
        long start=reader.ReadInt64();
        var hash=Convert.ToHexStringLower(Bytes(reader,32));
        if (id==Guid.Empty || !Bytes(reader,8).SequenceEqual(Footer) || start<HeaderBytes || start>input.Length-FooterBytes-37 ||
            input.Length-FooterBytes-start>MaxIndex) throw new InvalidDataException("Incomplete or invalid backup manifest.");
        return new(id,start,hash);
    }

    public static ArchiveBook Read(string path,string? expected,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var input=Streams.Read(SafeFileSystem.ExistingFile(path));
        using var pipe=new ContentPipe();
        var header=Header(input);
        if (expected is {Length:>0} && header.Digest!=expected) throw new InvalidDataException("The backup does not match the local receipt.");
        long end=input.Length-FooterBytes;
        input.Position=header.Start;
        if (pipe.Copy(input,end-header.Start,null,ct)!=header.Digest) throw new InvalidDataException("Manifest integrity check failed.");
        input.Position=header.Start;
        using var reader=new BinaryReader(input,Utf8,true);
        if (new Guid(Bytes(reader,16))!=header.Id) throw new InvalidDataException("Inconsistent backup ID.");
        long utc=Timestamp(reader.ReadInt64());
        byte flags=reader.ReadByte();
        if (flags>7) throw new InvalidDataException("Unrecognized archive flags.");
        var options=new BackupOptions((flags&1)!=0,(flags&2)!=0,(flags&4)!=0);
        string name=RelativePath.ValidateName(Text(reader,1024));
        string version=Text(reader,255);
        if (version.Any(char.IsControl)) throw new InvalidDataException("Invalid editor version.");
        int count=reader.ReadInt32();
        if (count is <1 or >MaxRows || count>(end-input.Position)/14)
            throw new InvalidDataException("Invalid manifest count.");
        var index=new List<Payload>(Math.Min(count,50000));
        var names=new Dictionary<string,bool>(RelativePath.Comparer);
        var owners=new HashSet<Guid>();
        int files=0, reused=0;
        long total=0;
        for (int i=0;i<count;i++)
        {
            ct.ThrowIfCancellationRequested();
            byte kind=reader.ReadByte();
            string pathKey=Text(reader);
            if (kind>1 || pathKey!=RelativePath.Validate(pathKey) || !names.TryAdd(pathKey,kind!=0))
                throw new InvalidDataException("Ambiguous or invalid backup path.");
            string parent=RelativePath.Parent(pathKey);
            if (parent!="" && !names.GetValueOrDefault(parent)) throw new InvalidDataException("Missing parent directory in manifest.");
            long modified=Timestamp(reader.ReadInt64());
            if (kind!=0)
            {
                index.Add(new(new(pathKey,0,modified,true),Guid.Empty,0,""));
                continue;
            }
            long size=reader.ReadInt64();
            Guid owner=new(Bytes(reader,16));
            long offset=reader.ReadInt64();
            string hash=Convert.ToHexStringLower(Bytes(reader,32));
            if (size<0 || total>long.MaxValue-size || offset<HeaderBytes || offset>long.MaxValue-size || owner==Guid.Empty ||
                (!options.Incremental && owner!=header.Id) || (owner==header.Id && offset+size>header.Start))
                throw new InvalidDataException("Invalid backup data range.");
            if (owner!=header.Id)
            {
                owners.Add(owner);
                if (owners.Count>MaxVolumes) throw new InvalidDataException("Too many referenced packs. Make a new full backup.");
                reused++;
            }
            total+=size;
            files++;
            index.Add(new(new(pathKey,size,modified),owner,offset,hash));
        }
        if (files==0 || input.Position!=end) throw new InvalidDataException("The manifest is incomplete.");
        foreach (var owner in index.Where(x=>!x.Item.Directory && x.Item.Bytes>0).GroupBy(p=>p.Owner))
        {
            long previous=HeaderBytes;
            foreach (var row in owner.OrderBy(r=>r.Offset))
            {
                ct.ThrowIfCancellationRequested();
                if (row.Offset<previous) throw new InvalidDataException("Overlapping backup ranges.");
                previous=row.Offset+row.Item.Bytes;
            }
        }
        var info=new ArchiveInfo(header.Id.ToString("N"),name,version,utc,options,total,files,index.Count-files,input.Length,
            reused,header.Digest,owners.Select(x=>x.ToString("N")+".atlas").Order().ToArray());
        return new(info,index);
    }

    static long Timestamp(long ticks)
    {
        if (ticks<DateTime.FromFileTimeUtc(0).Ticks || ticks>DateTime.MaxValue.Ticks)
            throw new InvalidDataException("Invalid file time in backup.");
        return ticks;
    }
}
