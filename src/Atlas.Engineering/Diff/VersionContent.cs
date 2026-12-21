using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using Atlas.Core;
using Atlas.Infrastructure;

namespace Atlas.Engineering;

public sealed record DiffContent(string? Text,bool Binary,bool Limited,string? Blob=null);
public sealed partial class ProjectVersions
{
    public const int MaxText=8*1024*1024;

    public Task<DiffContent> TextAsync(VersionTree tree,VersionFile? item,CancellationToken ct)=>Task.Run(async()=>
    {
        if(item==null)return new DiffContent("",false,false);
        if(!tree.HasContent)throw new EngineeringException("metadataOnly");
        if(item.Bytes>MaxText)return new DiffContent(null,item.Facts?.Binary==true,true);
        using var buffer=new MemoryStream((int)item.Bytes);
        await ReadContent(tree,item,buffer,ct);
        var data=buffer.GetBuffer();
        int n=(int)item.Bytes;
        if(item.Facts?.Lfs==true)return new DiffContent(null,true,false,Encoding.ASCII.GetString(data,0,Math.Min(512,n)));
        try
        {
            var text=Decode(data,n);
            bool binary=text.IndexOf('\0')>=0 || text.Take(2048).Count(x=>char.IsControl(x) && x is not ('\r' or '\n' or '\t' or '\f'))>2;
            return new DiffContent(binary?null:text,binary,false);
        }
        catch(DecoderFallbackException){return new DiffContent(null,true,false);}
    },ct);

    static string Decode(byte[] bytes,int length)
    {
        var data=bytes.AsSpan(0,length);
        if(data.StartsWith(Encoding.Unicode.Preamble))return new UnicodeEncoding(false,true,true).GetString(data[2..]);
        if(data.StartsWith(Encoding.BigEndianUnicode.Preamble))return new UnicodeEncoding(true,true,true).GetString(data[2..]);
        if(data.StartsWith(Encoding.UTF8.Preamble))data=data[3..];
        return new UTF8Encoding(false,true).GetString(data);
    }

    // Destination is private throwaway storage or a bounded in-memory preview. Verify again at use,
    // independently of the catalog and any snapshot cache.
    internal static async Task ReadContent(VersionTree tree,VersionFile item,Stream destination,CancellationToken ct)
    {
        Guard.Require(tree.HasContent && tree.Find(item.Path)==item,"stale");
        using var verifier=new DigestWriter(destination,item.Bytes,ct);
        switch(tree.Source.Kind)
        {
            case VersionOrigin.Project or VersionOrigin.Directory:
            {
                SafeFileSystem.RequireUnchanged(tree.Folder,new(item.Path,item.Bytes,item.Modified));
                await using var input=Streams.Read(SafeFileSystem.Child(tree.Folder,item.Path),true);
                await input.CopyToAsync(verifier,128*1024,ct);
                break;
            }
            case VersionOrigin.Backup:
                tree.Archive!.Read([item.Path],_=>new KeepOpen(verifier),ct);
                break;
            case VersionOrigin.Git:
                await tree.Repository!.ReadAsync([item.Path],(_,stream,_)=>stream.CopyTo(verifier,128*1024),ct);
                break;
            default:throw new EngineeringException("metadataOnly");
        }
        Guard.Require(verifier.Check(item.Hash),"changed");
    }

    class KeepOpen(Stream target):Stream
    {
        public override bool CanRead=>false;
        public override bool CanSeek=>false;
        public override bool CanWrite=>true;
        public override long Length=>target.Length;
        public override long Position{get=>Length;set=>throw new NotSupportedException();}
        public override void Flush()=>target.Flush();
        public override void Write(byte[] data,int offset,int length)=>Write(data.AsSpan(offset,length));
        public override void Write(ReadOnlySpan<byte> data)=>target.Write(data);
        public override void SetLength(long length)=>throw new NotSupportedException();
        public override long Seek(long offset,SeekOrigin origin)=>throw new NotSupportedException();
        public override int Read(byte[] data,int offset,int count)=>throw new NotSupportedException();
    }
    sealed class DigestWriter(Stream output,long max,CancellationToken token):KeepOpen(output)
    {
        readonly IncrementalHash digest=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long bytes;
        public override void Write(ReadOnlySpan<byte> data)
        {
            token.ThrowIfCancellationRequested();
            bytes=checked(bytes+data.Length);
            Guard.Require(bytes<=max,"changed");
            digest.AppendData(data);
            base.Write(data);
        }
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer,CancellationToken ct=default)
        {
            ct.ThrowIfCancellationRequested();
            Write(buffer.Span);
            return ValueTask.CompletedTask;
        }
        public bool Check(string hash)=>bytes==max && Convert.ToHexStringLower(digest.GetHashAndReset())==hash;
        protected override void Dispose(bool disposing)
        {
            if(disposing)digest.Dispose();
            base.Dispose(disposing);
        }
    }
}
