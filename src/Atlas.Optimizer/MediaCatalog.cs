using Atlas.Core;
using Atlas.Infrastructure;

namespace Atlas.Optimizer;

public sealed class MediaCatalog(MediaStore store, MediaProbe probe, LocalState state)
{
    public Task<ImportResult> AnalyzeAsync(IEnumerable<string> targets, Capabilities caps,
        MediaSettings limits, CancellationToken ct, IProgress<WorkProgress>? progress=null,
        bool refresh=false, bool assetsOnly=false) => Task.Run(async () =>
    {
        var settings=limits.Validated();
        var errors=new List<ImportProblem>();
        int missed=0,reused=0,skipped=0,processed=0;
        long bytes=0;
        var seen=new HashSet<string>(RelativePath.Comparer);
        var media=new List<MediaInput>();
        var gate=new ProgressGate(progress);
        using var cache=store.OpenReader();
        void Issue(string path,string code)
        {
            lock(errors)
            {
                missed++;
                if(errors.Count<500)errors.Add(new(path,code));
            }
        }
        static bool Candidate(string path) => Formats.Category(Formats.Suffix(path))!=null &&
            !Path.GetFileName(path).StartsWith(".atlas-media-",StringComparison.OrdinalIgnoreCase);
        IEnumerable<string> Enumerate()
        {
            foreach(string target in targets)
            {
                ct.ThrowIfCancellationRequested();
                string root;
                bool isFile;
                try
                {
                    isFile=File.Exists(target);
                    root=isFile?SafeFileSystem.ExistingFile(target):SafeFileSystem.Root(target);
                    if(RelativePath.Under(root,state.Home,true) || RelativePath.Under(root,AppContext.BaseDirectory,true))
                        throw new MediaException("protected");
                    if(assetsOnly)
                    {
                        if(isFile || ProjectPaths.UnityRoot(root)!=root)throw new MediaException("project");
                        root=SafeFileSystem.Root(SafeFileSystem.Child(root,"Assets"));
                    }
                }
                catch(Exception error) when(SafeFileSystem.Recoverable(error)||error is MediaException)
                { Issue(target,MediaException.Reason(error));continue; }
                if(isFile)
                {
                    if(!Candidate(root))Issue(root,"format");
                    else if(seen.Add(root))yield return root;
                    else skipped++;
                    continue;
                }
                bool Skip(string key)
                {
                    string name=RelativePath.Name(key);
                    if(name is ".git" or ".svn" or ".hg" or ".vs" or "node_modules" or "Library" or "Temp" or "obj")return true;
                    string path=Path.Combine(root,key);
                    return RelativePath.Comparer.Equals(path.Replace('/',Path.DirectorySeparatorChar),state.Home) ||
                        RelativePath.Comparer.Equals(path.Replace('/',Path.DirectorySeparatorChar),Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory));
                }
                foreach(var file in SafeFileSystem.Walk(root,ct,x=>Issue(x.Path,x.Code),Skip))
                {
                    gate.Report("discover",seen.Count,item:file.Relative);
                    if(!Candidate(file.Relative))continue;
                    string path=RelativePath.Resolve(root,file.Relative);
                    if(seen.Add(path))yield return path; else skipped++;
                }
            }
        }
        var parallel=new ParallelOptions{CancellationToken=ct,MaxDegreeOfParallelism=settings.Workers};
        foreach(var block in Enumerate().Chunk(128))
        {
            var added=new MediaInput?[block.Length];
            var writes=new List<MediaInput>();
            await Parallel.ForEachAsync(Enumerable.Range(0,block.Length),parallel,async(i,token)=>
            {
                var path=block[i];
                try
                {
                    path=SafeFileSystem.ExistingFile(path);
                    var where=await ProjectPaths.InspectAsync(path,token);
                    var file=new FileInfo(path);
                    long size=file.Length,stamp=file.LastWriteTimeUtc.Ticks;
                    MediaInput? input=null;
                    if(!refresh)lock(cache) input=cache.Find(path,size,stamp,where);
                    if(input==null)
                    {
                        await using var locked=Streams.Read(path);
                        var info=await probe.InspectAsync(path,caps,token);
                        if(info.PixelsCount>settings.MaxPixelsMi*Units.MiB || info.PixelsCount<0)
                            throw new MediaException("limit");
                        string hash=await Streams.HashAsync(path,token);
                        file.Refresh();
                        if(file.Length!=size || stamp!=file.LastWriteTimeUtc.Ticks)throw new MediaException("changed");
                        input=new(path,size,stamp,hash,info,where);
                        lock(writes)writes.Add(input);
                    }
                    else Interlocked.Increment(ref reused);
                    added[i]=input;
                    Interlocked.Add(ref bytes,size);
                }
                catch(Exception e) when(e is not OperationCanceledException and not OutOfMemoryException)
                {
                    Issue(path,MediaException.Reason(e));
                }
                gate.Report("analyze",Interlocked.Increment(ref processed),item:Path.GetFileName(path),bytes:Interlocked.Read(ref bytes));
            });
            ct.ThrowIfCancellationRequested();
            if(writes.Count>0)store.Cache(writes);
            foreach(var item in added)if(item!=null)media.Add(item);
        }
        ct.ThrowIfCancellationRequested();
        gate.Report("analyze",processed,processed,bytes:bytes,force:true);
        return new ImportResult(media,errors,reused,skipped,missed);
    },ct);

    public static Dictionary<string,int> Duplicates(IEnumerable<MediaInput> sources) => sources
        .DistinctBy(x=>x.Path,RelativePath.Comparer).GroupBy(x=>x.Sha256)
        .Where(g=>g.Count()>1).ToDictionary(g=>g.Key,g=>g.Count());

    public static IEnumerable<Alert> Recommend(MediaInput input,MediaSettings limits,int copies)
    {
        var info=input.Info;
        if(input.Size>=limits.FileLimitMiB*Units.MiB)yield return Alert.Large;
        if(copies>1)yield return Alert.Duplicate;
        if(input.Unity.Protected)yield return Alert.Protected;
        if(info.Hdr)yield return Alert.Hdr;
        if(info.Family==Family.Image)
        {
            if(input.Texture!=TextureUse.Color)yield return Alert.Special;
            if(Math.Max(info.Width,info.Height)>limits.TextureLimit)yield return Alert.Oversized;
            if(info.Format=="png" && input.Size>=Units.MiB)yield return Alert.Png;
        }
        if(info.Family==Family.Audio && info.Codec.StartsWith("pcm_",StringComparison.Ordinal))yield return Alert.Pcm;
        if(info.Family==Family.Video)
        {
            if(info.BitRate>limits.VideoLimitKbps*1000L)yield return Alert.HighRate;
            if(info.Width>2560 || info.Height>1440)yield return Alert.Oversized;
        }
    }
}
