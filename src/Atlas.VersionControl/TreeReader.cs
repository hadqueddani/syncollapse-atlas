using System.Globalization;
using System.Text;
using Atlas.Core;

namespace Atlas.VersionControl;

public sealed record GitBlob(string Path,string ObjectId,long Bytes);

public sealed class GitTree
{
    internal GitTree(GitSession session,string commit,Dictionary<string,GitBlob> files,int skipped)
    {Session=session;Commit=commit;Files=files;Skipped=skipped;}
    internal GitSession Session {get;}
    public string Commit {get;}
    public IReadOnlyDictionary<string,GitBlob> Files {get;}
    public int Skipped {get;}

    public Task ReadAsync(IEnumerable<string> paths,Action<GitBlob,Stream,CancellationToken> read,CancellationToken ct)=>
        Session.Blobs(this,paths,read,ct);
}

public sealed partial class GitSession
{
    static bool ValidObject(string value)=>value.Length is 40 or 64 && value.All(char.IsAsciiHexDigit);
    public async Task<string> ResolveAsync(string revision,CancellationToken ct)
    {
        await CheckRootAsync(ct).ConfigureAwait(false);
        if(string.IsNullOrWhiteSpace(revision) || revision.StartsWith('-') || revision.Length>512 ||
            revision.IndexOfAny([' ',':','~','^','{','}','*','?','[','\\'])>=0 || revision.Any(char.IsControl) ||
            revision.Contains("..",StringComparison.Ordinal))throw new InvalidDataException("Choose a commit, tag or branch name.");
        var reply=await cli.ExecuteAsync(["--no-replace-objects","rev-parse","--verify","--end-of-options",revision+"^{commit}"],ct,256)
            .ConfigureAwait(false);
        var commit=reply.Text.Trim();
        if(!ValidObject(commit))throw new InvalidDataException("Git did not resolve one commit.");
        return commit;
    }

    public async Task<string[]> BranchesAsync(CancellationToken ct)
    {
        await CheckRootAsync(ct).ConfigureAwait(false);
        var reply=await cli.ExecuteAsync(["for-each-ref","--count=5000","--format=%(refname)","refs/heads/","refs/remotes/","refs/tags/"],
            ct,4*1024*1024).ConfigureAwait(false);
        return reply.Text.Split(['\n','\r'],StringSplitOptions.RemoveEmptyEntries);
    }

    public async Task<GitTree> TreeAsync(string revision,CancellationToken ct)
    {
        string commit=await ResolveAsync(revision,ct).ConfigureAwait(false);
        var files=new Dictionary<string,GitBlob>(StringComparer.Ordinal);
        int skipped=0;
        await cli.PipeAsync(["--no-replace-objects","ls-tree","--full-name","-rlz",commit,"--","."],(_,data,token)=>
        {
            var buffer=new byte[64*1024];
            var utf8=new UTF8Encoding(false,true);
            while(Record(data,0,buffer) is int length)
            {
                token.ThrowIfCancellationRequested();
                if(files.Count+skipped>=2_000_000)throw new InvalidDataException("Tree exceeds inspection limit.");
                var text=utf8.GetString(buffer,0,length);
                int split=text.IndexOf('\t');
                if(split<=0)throw new InvalidDataException("Unrecognized Git tree.");
                var fields=text[..split].Split(' ',StringSplitOptions.RemoveEmptyEntries);
                if(fields.Length!=4 || !ValidObject(fields[2]))throw new InvalidDataException("Unrecognized Git entry.");
                if(fields[0] is not ("100644" or "100755") || fields[1]!="blob"){skipped++;continue;}
                if(!long.TryParse(fields[3],NumberStyles.None,CultureInfo.InvariantCulture,out var size) || size<0)
                    throw new InvalidDataException("Invalid Git size.");
                string key=text[(split+1)..];
                if(key.Contains('\\'))throw new InvalidDataException("Non-portable Git path.");
                string path=Local(key);
                if(!files.TryAdd(path,new(path,fields[2],size)))throw new InvalidDataException("Duplicate Git path.");
            }
        },ct).ConfigureAwait(false);
        return new(this,commit,files,skipped);
    }

    static int? Record(Stream data,int terminator,byte[] buffer)
    {
        int at=0;
        while(true)
        {
            int n=data.ReadByte();
            if(n==terminator)return at;
            if(n<0 && at==0)return null;
            if(n<0 || at>=buffer.Length)throw new InvalidDataException("Truncated or oversized Git record.");
            buffer[at++]=(byte)n;
        }
    }

    internal async Task Blobs(GitTree tree,IEnumerable<string> paths,Action<GitBlob,Stream,CancellationToken> read,CancellationToken ct)
    {
        if(tree.Session!=this)throw new InvalidDataException("Git session mismatch.");
        await CheckRootAsync(ct).ConfigureAwait(false);
        await cli.PipeAsync(["--no-replace-objects","cat-file","--batch"],(input,data,token)=>
        {
            var buffer=new byte[256];
            foreach(string path in paths)
            {
                token.ThrowIfCancellationRequested();
                if(!tree.Files.TryGetValue(path,out var entry) || !ValidObject(entry.ObjectId))
                    throw new InvalidDataException("Not a blob from this tree.");
                int n=Encoding.ASCII.GetBytes(entry.ObjectId,buffer);
                buffer[n]=(byte)'\n';
                input.Write(buffer,0,n+1);
                input.Flush();
                var header=Record(data,'\n',buffer);
                if(header==null || Encoding.ASCII.GetString(buffer,0,header.Value)!=
                    entry.ObjectId+" blob "+entry.Bytes.ToString(CultureInfo.InvariantCulture))
                    throw new InvalidDataException("Blob is missing or changed.");
                using var payload=new BoundedBlob(data,entry.Bytes);
                read(entry,payload,token);
                if(payload.Position!=entry.Bytes || data.ReadByte()!='\n')throw new InvalidDataException("Incomplete Git blob.");
            }
        },ct).ConfigureAwait(false);
    }

    sealed class BoundedBlob(Stream source,long length):Stream
    {
        long at;
        public override bool CanRead=>true;
        public override bool CanSeek=>false;
        public override bool CanWrite=>false;
        public override long Length=>length;
        public override long Position{get=>at;set=>throw new NotSupportedException();}
        public override int Read(byte[] buffer,int offset,int count)=>Read(buffer.AsSpan(offset,count));
        public override int Read(Span<byte> bytes)
        {
            int n=source.Read(bytes[..(int)Math.Min(bytes.Length,length-at)]);
            at+=n;return n;
        }
        public override void Flush(){}
        public override void SetLength(long value)=>throw new NotSupportedException();
        public override long Seek(long offset,SeekOrigin origin)=>throw new NotSupportedException();
        public override void Write(byte[] buffer,int offset,int count)=>throw new NotSupportedException();
    }
}
