using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using Atlas.Core;
using Atlas.Unity;

namespace Atlas.Engineering;

/// <summary>One reusable streaming accumulator per reader. Keep only the prefix needed by project
/// settings readers and carry the final 96 bytes to resolve GUIDs split across I/O boundaries.</summary>
internal sealed class VersionBuffer : IDisposable
{
    readonly IncrementalHash digest=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    readonly byte[] chunk=ArrayPool<byte>.Shared.Rent(96*1024);
    readonly byte[] carry=new byte[96];
    readonly byte[] prefix=ArrayPool<byte>.Shared.Rent(1024*1024);
    readonly HashSet<string> links=new(StringComparer.Ordinal);
    int overlap,keep,kept;
    bool inspect,binary,partial;
    string key="";
    long size,modified,bytes;
    public VersionFile Read(Stream source,string path,long length,long utc,CancellationToken ct)
    {
        Begin(path,length,utc);
        int n;
        while((n=source.Read(chunk,0,chunk.Length))>0)
        {
            ct.ThrowIfCancellationRequested();
            Next(chunk.AsSpan(0,n));
        }
        return Finish();
    }
    public Stream Sink(string path,long length,long utc,string expected,Action<VersionFile> publish)
    {
        Begin(path,length,utc);
        return new Writer(this,expected,publish);
    }
    sealed class Writer(VersionBuffer owner,string expected,Action<VersionFile> publish):Stream
    {
        bool closed;
        public override void Write(byte[] buffer,int offset,int count)=>owner.Next(buffer.AsSpan(offset,count));
        public override void Write(ReadOnlySpan<byte> buffer)=>owner.Next(buffer);
        protected override void Dispose(bool disposing)
        {
            if(!closed && disposing && owner.bytes==owner.size)
            {
                closed=true;
                var row=owner.Finish();
                Guard.Require(row.Hash==expected,"verification");
                publish(row);
            }
            base.Dispose(disposing);
        }
        public override bool CanRead=>false;
        public override bool CanSeek=>false;
        public override bool CanWrite=>true;
        public override long Length=>owner.bytes;
        public override long Position{get=>Length;set=>throw new NotSupportedException();}
        public override void Flush(){}
        public override long Seek(long offset,SeekOrigin origin)=>throw new NotSupportedException();
        public override void SetLength(long value)=>throw new NotSupportedException();
        public override int Read(byte[] buffer,int offset,int count)=>throw new NotSupportedException();
    }

    void Begin(string path,long length,long utc)
    {
        key=path;size=length;modified=utc;bytes=0;overlap=kept=0;
        binary=partial=false;links.Clear();
        keep=path switch
        {
            "ProjectSettings/GraphicsSettings.asset"=>256*1024,
            "Packages/manifest.json"=>1024*1024,
            _=>8192
        };
        inspect=AssetRules.CanSerialize(path) || path.EndsWith(".meta",StringComparison.OrdinalIgnoreCase) ||
            Path.GetExtension(path).ToLowerInvariant() is ".asmdef" or ".asmref" or ".shadergraph" or ".shadersubgraph" or ".json";
    }

    void Next(ReadOnlySpan<byte> data)
    {
        digest.AppendData(data);bytes+=data.Length;
        Guard.Require(bytes<=size,"changed");
        int count=Math.Min(keep-kept,data.Length);
        if(count>0){data[..count].CopyTo(prefix.AsSpan(kept));kept+=count;}
        if(binary)return;
        if(data.Contains((byte)0)){binary=true;links.Clear();return;}
        if(!inspect || partial)return;
        if(overlap>0)
        {
            Span<byte> joined=stackalloc byte[192];
            carry.AsSpan(0,overlap).CopyTo(joined);
            int n=Math.Min(data.Length,96);
            data[..n].CopyTo(joined[overlap..]);
            Collect(joined[..(overlap+n)],bytes==overlap+data.Length,bytes==size && n==data.Length);
            if(data.Length<96)
            {
                int total=overlap+n;
                overlap=Math.Min(96,total);
                joined.Slice(total-overlap,overlap).CopyTo(carry);
                return;
            }
        }
        Collect(data,bytes==data.Length,bytes==size);
        overlap=Math.Min(data.Length,96);
        data[^overlap..].CopyTo(carry);
    }

    void Collect(ReadOnlySpan<byte> input,bool first,bool final)
    {
        static bool Word(byte b)=>char.IsAsciiLetterOrDigit((char)b) || b==95;
        var data=input;
        while(data.Length>=37)
        {
            int at=data.IndexOfAny((byte)'g',(byte)'G');
            if(at<0 || at>data.Length-37)return;
            var field=data[at..];
            int index=input.Length-field.Length;
            data=field[1..];
            if(index==0?!first:Word(input[index-1]))continue;
            if(!field.StartsWith("guid:"u8) && !field.StartsWith("GUID:"u8))continue;
            field=field[5..];
            while(field.Length>0 && field[0] is 9 or 32)field=field[1..];
            if(field.Length<32 || field[..32].ContainsAnyExcept("0123456789abcdefABCDEF"u8))continue;
            if(field.Length==32?!final:Word(field[32]))continue;
            string id=Encoding.ASCII.GetString(field[..32]).ToLowerInvariant();
            if(!AssetRules.IsBuiltIn(id))links.Add(id);
            data=field[32..];
            if(links.Count>=100_000){partial=true;return;}
        }
    }

    VersionFile Finish()
    {
        Guard.Require(bytes==size,"changed");
        string hash=Convert.ToHexStringLower(digest.GetHashAndReset());
        string guid="",editor="",pipeline="";
        int packages=0;
        var head=prefix.AsSpan(0,kept);
        bool lfs=head.StartsWith("version https://git-lfs.github.com/spec/v1"u8) && head.IndexOf("oid sha256:"u8)>=0;
        if(!binary)
        {
            string Text()=>Encoding.UTF8.GetString(prefix,0,kept).TrimStart('\ufeff');
            if(key.EndsWith(".meta",StringComparison.OrdinalIgnoreCase))
            {
                foreach(var line in Text().AsSpan().EnumerateLines())
                {
                    if(!line.StartsWith("guid:"))continue;
                    var id=line[5..].Trim().ToString().ToLowerInvariant();
                    if(AssetRules.IsGuid(id)){guid=id;links.Remove(id);}
                    break;
                }
            }
            else if(key=="ProjectSettings/ProjectVersion.txt")editor=ProjectProbe.EditorVersion(Text());
            else if(key=="ProjectSettings/GraphicsSettings.asset")pipeline=ProjectProbe.PipelineId(Text());
            else if(key=="Packages/manifest.json")packages=ProjectProbe.PipelinePackages(Text());
        }
        if(key is "ProjectSettings/GraphicsSettings.asset" or "Packages/manifest.json" && kept<size)partial=true;
        bool facts=guid!="" || links.Count>0 || binary || lfs || partial || editor!="" || pipeline!="" || packages!=0;
        return new(key,size,modified,hash,facts?new(guid,links.Count==0?null:links.Order(StringComparer.Ordinal).ToArray(),
            binary,lfs,partial,editor,pipeline,packages):null);
    }

    public void Dispose()
    {
        digest.Dispose();
        ArrayPool<byte>.Shared.Return(chunk,true);
        ArrayPool<byte>.Shared.Return(prefix,true);
    }
}
