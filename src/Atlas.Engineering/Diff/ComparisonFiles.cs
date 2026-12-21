using Atlas.Core;
using Atlas.Infrastructure;
using Atlas.Optimizer;

namespace Atlas.Engineering;

/// <summary>Only immutable Git objects and archive entries require scratch copies. Lease files are
/// private to this operation, located outside the compared folders, with no executable extensions.</summary>
internal sealed class ComparisonFiles(LocalState state,OutputPlanner output,MediaSettings limits,AnalysisStorage storage):IDisposable
{
    readonly List<(string Folder,string Name)> owned=[];
    readonly List<(string Folder,Entry Entry)> originals=[];
    string? directory;
    FileStream? lease;
    bool disposed;
    int busy;
    long staged;
    readonly Lock gate=new();

    public async Task<string> Open(VersionTree tree,VersionFile file,CancellationToken ct)
    {
        Guard.Require(tree.HasContent && file.Facts?.Lfs!=true,"metadataOnly");
        if(tree.Folder!="")
        {
            var path=SafeFileSystem.Child(tree.Folder,file.Path);
            var entry=new Entry(file.Path,file.Bytes,file.Modified);
            await ProjectVersions.ReadContent(tree,file,Stream.Null,ct);
            SafeFileSystem.RequireUnchanged(tree.Folder,entry);
            originals.Add((tree.Folder,entry));
            return path;
        }

        Guard.Require(file.Bytes is >=0 && file.Bytes<=4096*Units.MiB,"previewLimit");
        Guard.Require(storage.ComparisonMiB>0 && file.Bytes<=storage.ComparisonMiB*Units.MiB-staged,"previewSpace");
        var extension=Path.GetExtension(file.Path).ToLowerInvariant();
        Guard.Require(Formats.Category(Formats.Suffix(file.Path))!=null,"unsupported");
        output.RequireSpace(state.Home,file.Bytes,limits);
        if(directory==null)
        {
            var root=SafeFileSystem.Child(SafeFileSystem.Root(state.Home),"DiffPreviews");
            Directory.CreateDirectory(root);
            Reclaim(root,ct);
            directory=SafeFileSystem.NewDirectory(root,Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            lease=new FileStream(SafeFileSystem.Child(directory,".lease"),FileMode.CreateNew,FileAccess.Write,FileShare.None);
        }
        string name=Guid.NewGuid().ToString("N")+extension;
        string temp=SafeFileSystem.Child(directory,name);
        await using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,128*1024,FileOptions.SequentialScan))
        {
            owned.Add((directory,name));
            staged+=file.Bytes;
            await ProjectVersions.ReadContent(tree,file,stream,ct);
        }
        return SafeFileSystem.ExistingFile(temp);
    }

    // If the previous process ended abruptly, only reclaim our exact private format after its
    // sharing lock can be acquired. Never traverse arbitrary subdirectories or follow links.
    void Reclaim(string root,CancellationToken ct)
    {
        foreach(string path in Directory.EnumerateDirectories(root).Take(128))
        {
            ct.ThrowIfCancellationRequested();
            if(!Guid.TryParseExact(Path.GetFileName(path),"N",out _))continue;
            try
            {
                string folder=SafeFileSystem.Root(path);
                if(Directory.EnumerateDirectories(folder).Any())continue;
                string marker=SafeFileSystem.Child(folder,".lease");
                if(!File.Exists(marker) || File.GetLastWriteTimeUtc(marker)>DateTime.UtcNow.AddHours(-storage.AbandonedHours))continue;
                using(var guard=new FileStream(marker,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
                {
                    if(guard.Length!=0)continue;
                    var files=Directory.EnumerateFiles(folder).Take(4).Where(p=>p!=marker).ToArray();
                    if(files.Length>2 || files.Any(p=>!Guid.TryParseExact(Path.GetFileNameWithoutExtension(p),"N",out _) ||
                        Formats.Category(Formats.Suffix(p))==null))continue;
                    foreach(string f in files)File.Delete(SafeFileSystem.ExistingFile(f));
                }
                File.Delete(marker);
                Directory.Delete(folder,false);
            }
            catch(Exception e) when(SafeFileSystem.Recoverable(e)){state.Log("diff-expire",e);}
        }
    }

    public async Task<T> Read<T>(Func<Task<T>> run)
    {
        lock(gate)
        {
            ObjectDisposedException.ThrowIf(disposed,this);
            busy++;
        }
        try
        {
            Check();
            var value=await run().ConfigureAwait(false);
            Check();
            return value;
        }
        finally
        {
            lock(gate)if(--busy==0 && disposed)Clear();
        }
        void Check()
        {
            foreach(var original in originals)SafeFileSystem.RequireUnchanged(original.Folder,original.Entry);
        }
    }

    public void Dispose()
    {
        lock(gate)
        {
            if(disposed)return;
            disposed=true;
            if(busy==0)Clear();
        }
    }
    void Clear()
    {
        if(directory==null)return;
        try
        {
            lease?.Dispose();
            foreach(var (root,name) in owned)File.Delete(SafeFileSystem.Child(SafeFileSystem.Root(root),name));
            if(lease!=null)File.Delete(SafeFileSystem.Child(directory,".lease"));
            Directory.Delete(SafeFileSystem.Root(directory),false);
        }
        catch(Exception e) when(SafeFileSystem.Recoverable(e)){state.Log("diff-clean",e);}
    }
}
