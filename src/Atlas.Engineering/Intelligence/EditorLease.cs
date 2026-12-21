using System.Text;
using Atlas.Core;
using Atlas.Infrastructure;

namespace Atlas.Engineering;

internal sealed record LeasePacket(int Version,string Root,string Id,string Task,long Expires,string[] Paths);

/// <summary>One approved edit window in a running editor. The companion does not poll for requests
/// or modify files. Each side owns an open handle for the lifetime of the agreement.</summary>
internal sealed class EditorLease : IDisposable
{
    internal const string Folder="Library/SyncollapseAtlas/Edits";
    readonly string request,reply,root,proof;
    readonly FileStream handle;
    long expires;
    EditorLease(Project p,string folder,LeasePacket packet)
    {
        root=p.Root;
        request=SafeFileSystem.Child(folder,packet.Id+".request");
        reply=SafeFileSystem.Child(folder,packet.Id+".ready");
        var data=Encoding.UTF8.GetBytes(Exchange.Pack(packet));
        Guard.Require(data.Length<=256*1024,"largeGraph");
        proof=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(data));
        handle=new(request,FileMode.CreateNew,FileAccess.Write,FileShare.Read);
        try{handle.Write(data);handle.Flush(true);}
        catch{Dispose();throw;}
    }

    static bool Held(string path)
    {
        if(!File.Exists(path))return false;
        try{using var probe=new FileStream(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None);return false;}
        catch(IOException error) when((error.HResult & 0xffff) is 32 or 33){return true;}
    }
    bool Answered()
    {
        if(!Held(reply))return false;
        var path=SafeFileSystem.ExistingFile(reply);
        using var stream=Streams.Read(path,shared:true);
        Span<byte> bytes=stackalloc byte[64];
        if(stream.Length!=64)return false;
        stream.ReadExactly(bytes);
        return Encoding.ASCII.GetString(bytes)==proof;
    }

    internal static async Task<EditorLease?> Acquire(Project p,OptimizationPlan plan,bool restore,string? only,
        CancellationToken ct,IProgress<WorkProgress>? progress)
    {
        if(!SafeFileSystem.EditorActive(p.Root))return null;
        Guard.Require(plan.AssetReview!=null && OperatingSystem.IsWindows(),"editorOpen");
        var folder=SafeFileSystem.Child(p.Root,Folder);
        Directory.CreateDirectory(folder);
        string key=Guid.NewGuid().ToString("N");
        long end=DateTime.UtcNow.AddMinutes(2).Ticks;
        var packet=new LeasePacket(1,GitPreflight.Digest(p.Root.Replace('\\','/')),key,restore?"restore":"quarantine",
            end,plan.Steps.Select(s=>s.Path).Where(path=>plan.AssetReview!.Includes(path,only)).ToArray());
        var lease=new EditorLease(p,SafeFileSystem.Root(folder),packet);
        try
        {
            while(Units.Now<end && SafeFileSystem.EditorActive(p.Root))
            {
                ct.ThrowIfCancellationRequested();
                progress?.Report(new("editLease",0,null,key[..8]));
                if(lease.Answered())
                {
                    lease.expires=DateTime.UtcNow.AddSeconds(100).Ticks;
                    lease.Check();
                    return lease;
                }
                await Task.Delay(350,ct).ConfigureAwait(false);
            }
            throw new EngineeringException("expired");
        }
        catch{lease.Dispose();throw;}
    }
    internal void Check()=>Guard.Require(Units.Now<expires && SafeFileSystem.EditorActive(root) && Answered(),"expired");
    bool done;
    public void Dispose()
    {
        if(done)return;
        done=true;
        handle.Dispose();
        try{if(File.Exists(request) && SafeFileSystem.ExistingFile(request)==request)File.Delete(request);}
        catch(Exception error) when(SafeFileSystem.Recoverable(error)){ /* Matches expire even after a crash. */ }
    }
}
