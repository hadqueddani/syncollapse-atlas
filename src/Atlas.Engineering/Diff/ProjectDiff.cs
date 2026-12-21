using Atlas.Core;
using Atlas.VersionControl;

namespace Atlas.Engineering;

[Flags]
public enum FileDelta
{
    None=0,Added=1,Removed=2,Edited=4,Moved=8,Renamed=16,Guid=32,Importer=64,Size=128,
    Dependencies=256,Settings=512,Package=1024,Unity=2048,Pipeline=4096,Addressable=8192,LfsPointer=16384
}
public enum IdentityMatch { Only,Path,Guid,Content,Name }
public sealed record VersionDelta(VersionFile? From,VersionFile? To,IdentityMatch Match,FileDelta Flags,
    string PriorGuid,string CurrentGuid,string[] NewLinks,string[] LostLinks)
{
    public string Path=>To?.Path??From!.Path;
    public long Growth=>(To?.Bytes??0)-(From?.Bytes??0);
    public Confidence Confidence=>Match switch
    {
        IdentityMatch.Name=>Confidence.Uncertain,
        IdentityMatch.Content=>Confidence.Inferred,
        _=>Confidence.Confirmed
    };
    public bool Settings=>(Flags&(FileDelta.Settings|FileDelta.Package|FileDelta.Unity|FileDelta.Pipeline|FileDelta.Addressable|FileDelta.Importer))!=0;
    public bool Binary=>From?.Facts?.Binary==true || To?.Facts?.Binary==true || Flags.HasFlag(FileDelta.LfsPointer);
}

public sealed class ProjectComparison
{
    readonly Dictionary<string,List<string>> before=[],after=[];
    readonly Dictionary<string,VersionDelta> importers=new(StringComparer.Ordinal);
    public VersionDelta? Importer(string path)=>importers.GetValueOrDefault(path+".meta");
    public VersionTree A {get;}
    public VersionTree B {get;}
    public VersionDelta[] Changes {get;}
    public long Growth=>B.Stamp.Bytes-A.Stamp.Bytes;
    public bool UnityChanged=>A.Stamp.Unity!=B.Stamp.Unity;
    public bool PipelineChanged=>A.Stamp.Pipeline!=B.Stamp.Pipeline;
    public bool DifferentScope=>A.Stamp.Generated!=B.Stamp.Generated;
    public int Added {get;}
    public int Removed {get;}
    public int NewLinks {get;}
    public int LostLinks {get;}
    public int DuplicateGuids {get;}
    public int Affected {get;}
    public int Moved {get;}
    public int Approximate {get;}
    public bool HasWarnings=>A.Partial || B.Partial || DifferentScope || Approximate>0 || DuplicateGuids>0 ||
        A.Stamp.Pointers+B.Stamp.Pointers>0;

    internal ProjectComparison(VersionTree a,VersionTree b,VersionDelta[] deltas,int ambiguous,CancellationToken ct)
    {
        A=a;B=b;Changes=deltas;DuplicateGuids=ambiguous;
        Index(a,before,ct);Index(b,after,ct);
        HashSet<string> touched=[];
        foreach(var row in deltas)
        {
            ct.ThrowIfCancellationRequested();
            if((row.To??row.From!).Meta)importers.TryAdd(row.Path,row);
            if(row.From==null)Added++;
            else if(row.To==null)Removed++;
            if((row.Flags&(FileDelta.Moved|FileDelta.Renamed))!=0)Moved++;
            if(row.Match==IdentityMatch.Name)Approximate++;
            NewLinks+=row.NewLinks.Length;
            LostLinks+=row.LostLinks.Length;
            if(row.From!=null)touched.Add(row.From.Path);
            if(row.To!=null)touched.Add(row.To.Path);
        }
        var owners=Reach(a,before,deltas.Select(x=>x.PriorGuid),ct);
        owners.UnionWith(Reach(b,after,deltas.Select(x=>x.CurrentGuid),ct));
        owners.ExceptWith(touched);
        Affected=owners.Count;
    }

    static void Index(VersionTree tree,Dictionary<string,List<string>> reverse,CancellationToken ct)
    {
        long count=0;
        foreach(var file in tree.Files.Values)
        {
            ct.ThrowIfCancellationRequested();
            foreach(var id in file.Links)
            {
                Guard.Require(++count<=4_000_000,"largeGraph");
                if(!reverse.TryGetValue(id,out var owners))reverse.Add(id,owners=[]);
                owners.Add(file.Path);
            }
        }
    }

    static HashSet<string> Reach(VersionTree tree,Dictionary<string,List<string>> reverse,IEnumerable<string> seeds,
        CancellationToken ct)
    {
        HashSet<string> visited=[],owners=[];
        Queue<string> queue=new();
        void Add(string id){if(id!="" && visited.Add(id))queue.Enqueue(id);}
        foreach(string id in seeds)Add(id);
        while(queue.TryDequeue(out var next))
        {
            ct.ThrowIfCancellationRequested();
            if(!reverse.TryGetValue(next,out var references))continue;
            foreach(var path in references)
            {
                if(!owners.Add(path))continue;
                Add(tree.AssetGuid(path.EndsWith(".meta",StringComparison.OrdinalIgnoreCase)?path[..^5]:path));
            }
        }
        return owners;
    }

    public string[] Impact(VersionDelta row,CancellationToken ct)
    {
        var owners=Reach(A,before,[row.PriorGuid],ct);
        owners.UnionWith(Reach(B,after,[row.CurrentGuid],ct));
        if(row.From!=null)owners.Remove(row.From.Path);
        if(row.To!=null)owners.Remove(row.To.Path);
        return owners.Order(StringComparer.Ordinal).ToArray();
    }
}

public sealed class ProjectDiff(ProjectVersions versions)
{
    public async Task<ProjectComparison> CompareAsync(Project project,VersionSource a,VersionSource b,GitSession? session,
        CancellationToken ct,IProgress<WorkProgress>? progress=null,DiffRunOptions? settings=null,bool inferMoves=true)
    {
        var first=await versions.ReadAsync(project,a,session,ct,progress,settings).ConfigureAwait(false);
        var second=await versions.ReadAsync(project,b,session,ct,progress,settings).ConfigureAwait(false);
        return await Task.Run(()=>Compare(first,second,ct,inferMoves),ct).ConfigureAwait(false);
    }

    public static ProjectComparison Compare(VersionTree a,VersionTree b,CancellationToken ct,bool inferMoves=true)
    {
        ct.ThrowIfCancellationRequested();
        List<VersionDelta> changes=[];
        int conflicts=0;
        var unmatchedA=new Dictionary<string,VersionFile>(a.Files,StringComparer.Ordinal);
        var unmatchedB=new Dictionary<string,VersionFile>(b.Files,StringComparer.Ordinal);
        string GuidOf(VersionTree tree,VersionFile entry)=>entry.Meta?entry.Guid:tree.AssetGuid(entry.Path);
        var guidA=Unique(a.Files.Values,f=>f.Meta?f.Guid:"",ct);
        var guidB=Unique(b.Files.Values,f=>f.Meta?f.Guid:"",ct);
        conflicts=guidA.Count(x=>x.Value==null)+guidB.Count(x=>x.Value==null);

        void Matched(VersionFile? old,VersionFile? next,IdentityMatch match)
        {
            ct.ThrowIfCancellationRequested();
            if(old!=null)unmatchedA.Remove(old.Path);
            if(next!=null)unmatchedB.Remove(next.Path);
            string id1=old==null?"":GuidOf(a,old),id2=next==null?"":GuidOf(b,next);
            bool meta=(next??old!).Meta;
            bool importer=meta || a.Find((old??next!).Path+".meta")?.Hash!=b.Find((next??old!).Path+".meta")?.Hash;
            var flags=old==null?FileDelta.Added:next==null?FileDelta.Removed:FileDelta.None;
            if(old!=null && next!=null)
            {
                if(old.Hash!=next.Hash)flags|=FileDelta.Edited;
                if(old.Bytes!=next.Bytes)flags|=FileDelta.Size;
                if(old.Path!=next.Path)
                {
                    if(RelativePath.Parent(old.Path)!=RelativePath.Parent(next.Path))flags|=FileDelta.Moved;
                    if(RelativePath.Name(old.Path)!=RelativePath.Name(next.Path))flags|=FileDelta.Renamed;
                }
                if(id1!=id2)flags|=FileDelta.Guid;
                if(flags==FileDelta.None && (meta || !importer))return;
            }
            if(importer)flags|=FileDelta.Importer;
            IReadOnlyList<string> prior=old?.Links??Array.Empty<string>();
            IReadOnlyList<string> current=next?.Links??Array.Empty<string>();
            string[] added=current.Count==0?[]:current.Except(prior).ToArray();
            string[] removed=prior.Count==0?[]:prior.Except(current).ToArray();
            if(added.Length+removed.Length>0)flags|=FileDelta.Dependencies;
            if(old?.Facts?.Lfs==true || next?.Facts?.Lfs==true)flags|=FileDelta.LfsPointer;
            flags|=Scope(old?.Path)|Scope(next?.Path);
            changes.Add(new(old,next,match,flags,id1,id2,added,removed));
        }
        // Match unique sidecar IDs first. This handles swapped paths as well as content edits during a rename.
        foreach(var (id,metaA) in guidA)
        {
            ct.ThrowIfCancellationRequested();
            if(metaA==null || guidB.GetValueOrDefault(id) is not {} metaB)continue;
            Matched(metaA,metaB,IdentityMatch.Guid);
            if(unmatchedA.TryGetValue(metaA.Path[..^5],out var left) && unmatchedB.TryGetValue(metaB.Path[..^5],out var right)
                && !left.Meta && !right.Meta)Matched(left,right,IdentityMatch.Guid);
        }
        foreach(var f in a.Files.Values)
            if(unmatchedA.ContainsKey(f.Path) && unmatchedB.TryGetValue(f.Path,out var current))Matched(f,current,IdentityMatch.Path);
        void Infer(Func<VersionFile,string> key,IdentityMatch mode)
        {
            var aa=Unique(unmatchedA.Values,key,ct);
            var bb=Unique(unmatchedB.Values,key,ct);
            foreach(var (k,old) in aa)
            {
                ct.ThrowIfCancellationRequested();
                if(old==null || bb.GetValueOrDefault(k) is not {} moved || old.Meta!=moved.Meta)continue;
                if(mode==IdentityMatch.Name && (GuidOf(a,old)!="" || GuidOf(b,moved)!="" ||
                    Math.Abs(old.Bytes-moved.Bytes)>Math.Max(16,Math.Max(old.Bytes,moved.Bytes)/8)))continue;
                Matched(old,moved,mode);
            }
        }
        Infer(f=>f.Bytes>0?f.Hash:"",IdentityMatch.Content);
        if(inferMoves)Infer(f=>f.Meta?"":RelativePath.Name(f.Path).ToUpperInvariant(),IdentityMatch.Name);
        foreach(var old in unmatchedA.Values.ToArray())Matched(old,null,IdentityMatch.Only);
        foreach(var next in unmatchedB.Values.ToArray())Matched(null,next,IdentityMatch.Only);
        ct.ThrowIfCancellationRequested();
        return new(a,b,[..changes.OrderByDescending(x=>Math.Abs(x.Growth)).ThenBy(x=>x.Path,StringComparer.Ordinal)],conflicts,ct);
    }

    static FileDelta Scope(string? path)
    {
        if(path==null)return 0;
        FileDelta result=path.StartsWith("ProjectSettings/",StringComparison.Ordinal)?FileDelta.Settings:FileDelta.None;
        if(path is "Packages/manifest.json" or "Packages/packages-lock.json" || path.EndsWith("/package.json",StringComparison.Ordinal))
            result|=FileDelta.Package;
        if(path=="ProjectSettings/ProjectVersion.txt")result|=FileDelta.Unity;
        if(path is "ProjectSettings/GraphicsSettings.asset" or "ProjectSettings/QualitySettings.asset" ||
            path.Contains("RenderPipeline",StringComparison.OrdinalIgnoreCase))result|=FileDelta.Pipeline;
        if(path.Contains("AddressableAssetsData/",StringComparison.OrdinalIgnoreCase))result|=FileDelta.Addressable;
        return result;
    }

    static Dictionary<string,VersionFile?> Unique(IEnumerable<VersionFile> files,Func<VersionFile,string> key,CancellationToken ct)
    {
        Dictionary<string,VersionFile?> found=new(StringComparer.Ordinal);
        foreach(var f in files)
        {
            ct.ThrowIfCancellationRequested();
            var id=key(f);
            if(id!="" && !found.TryAdd(id,f))found[id]=null;
        }
        return found;
    }
}
