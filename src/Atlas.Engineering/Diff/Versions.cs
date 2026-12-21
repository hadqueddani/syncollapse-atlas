using System.Text.Json.Serialization;
using Atlas.Backups;
using Atlas.Core;
using Atlas.Infrastructure;
using Atlas.Unity;
using Atlas.VersionControl;

namespace Atlas.Engineering;

public enum VersionOrigin { Project,Directory,Backup,Git,Snapshot }
public sealed record VersionSource(VersionOrigin Kind=VersionOrigin.Project,string Key="")
{
    public override string ToString()=>Kind+" · "+Key;
}
public sealed record VersionFacts(string Guid="",string[]? Dependencies=null,bool Binary=false,bool Lfs=false,bool Partial=false,
    string Editor="",string PipelineId="",int SrpPackages=0);
public sealed record VersionFile(string Path,long Bytes,long Modified,string Hash,VersionFacts? Facts=null)
{
    [JsonIgnore] public IReadOnlyList<string> Links=>Facts?.Dependencies??Array.Empty<string>();
    [JsonIgnore] public string Guid=>Facts?.Guid??"";
    [JsonIgnore] public bool Meta=>Path.EndsWith(".meta",StringComparison.OrdinalIgnoreCase);
    [JsonIgnore] public AssetKind Kind=>AssetRules.Classify(Path);
}

public sealed record VersionEvidence(long? Build=null,long? Memory=null,long? Performance=null,long? Inventory=null);
public sealed record VersionStamp(string Name,long Utc,string Unity,string Pipeline,long Bytes,int Count,int Partial,
    int Skipped,int Pointers,string Commit="",string Backup="",VersionEvidence? Evidence=null,bool Generated=false);

public sealed class VersionTree
{
    public VersionSource Source {get;}
    public VersionStamp Stamp {get;}
    public IReadOnlyDictionary<string,VersionFile> Files {get;}
    public long Project {get;}
    public int Reused {get;}
    public bool HasContent=>Source.Kind!=VersionOrigin.Snapshot;
    public bool Partial=>Stamp.Partial>0 || Stamp.Skipped>0;
    internal GitTree? Repository {get;}
    internal BackupInspection? Archive {get;}
    internal string Folder {get;}
    public VersionFile? Find(string path)=>Files.GetValueOrDefault(path);
    public string AssetGuid(string path)=>Find(path+".meta")?.Guid??"";
    internal VersionTree(long project,VersionSource source,VersionStamp stamp,
        Dictionary<string,VersionFile> entries,int reused=0,string folder="",GitTree? git=null,BackupInspection? archive=null)
    {
        Project=project;Source=source;Stamp=stamp;Files=entries;Reused=reused;Folder=folder;Repository=git;Archive=archive;
    }
}

public sealed record DiffRunOptions(bool IncludeGenerated=false,bool VerifyAll=false);

/// <summary>Unifies immutable Git objects, verified archives, metadata snapshots and bounded filesystem walks.
/// No command, checkout, package resolution or project file is created by an inspection.</summary>
public sealed partial class ProjectVersions(EngineeringStore store,BackupService backups)
{
    const int Limit=1_000_000;
    public Task<VersionTree> ReadAsync(Project project,VersionSource source,GitSession? session,
        CancellationToken ct,IProgress<WorkProgress>? progress=null,DiffRunOptions? settings=null)=>Task.Run(async()=>
    {
        var opts=settings??new();
        var gate=new ProgressGate(progress);
        long bytes=0;
        int skipped=0,warnings=0,pointers=0;
        string commit="",backup="",folder="",name="";
        GitTree? tree=null;
        BackupInspection? archive=null;
        ct.ThrowIfCancellationRequested();
        if(source.Kind==VersionOrigin.Snapshot)return store.ReadSnapshot(project.Id,source.Key,ct);
        Dictionary<string,VersionFile> all=new(StringComparer.Ordinal);
        bool Skip(string key)
        {
            if(!opts.IncludeGenerated && AssetRules.Cache(key+"/"))return true;
            return key.Equals(".git",StringComparison.OrdinalIgnoreCase) || key.EndsWith("/.git",StringComparison.OrdinalIgnoreCase)
                || key.StartsWith(".git/",StringComparison.OrdinalIgnoreCase) || key.Contains("/.git/",StringComparison.OrdinalIgnoreCase);
        }
        void Add(VersionFile file)
        {
            Guard.Require(all.Count<Limit && all.TryAdd(file.Path,file),"largeGraph");
            bytes=checked(bytes+file.Bytes);
            if(file.Facts?.Partial==true)warnings++;
            if(file.Facts?.Lfs==true)pointers++;
            gate.Report("version",all.Count,item:file.Path,bytes:bytes);
        }

        bool working=source.Kind is VersionOrigin.Project or VersionOrigin.Directory;
        if(working)
        {
            folder=SafeFileSystem.Root(source.Kind==VersionOrigin.Project?project.Root:source.Key);
            _=new ProjectProbe().Inspect(folder);
        }
        using var cache=new DerivedCache(store,project.Id,"revision-v1-"+source.Kind,
            opts.VerifyAll,96);
        gate.Report("version",0,force:true);
        switch(source.Kind)
        {
            case VersionOrigin.Project:
            case VersionOrigin.Directory:
            {
                name=Path.GetFileName(folder);
                string identity=GitPreflight.Digest(folder);
                if(source.Kind==VersionOrigin.Project && session?.Root==project.Root)
                {
                    try{commit=await session.ResolveAsync("HEAD",ct);}
                    catch(GitFailure){ /* A newly initialized repository has no commits. */ }
                }
                using var buffer=new VersionBuffer();
                foreach(var entry in SafeFileSystem.Walk(folder,ct,skip:Skip))
                {
                    ct.ThrowIfCancellationRequested();
                    var path=entry.Relative;
                    string stamp=identity+"/"+entry.Bytes+"/"+entry.Utc;
                    if(!cache.Get<VersionFile>(path,stamp,out var row))
                    {
                        using var input=Streams.Read(SafeFileSystem.Child(folder,path));
                        Guard.Require(input.Length==entry.Bytes,"changed");
                        row=buffer.Read(input,path,entry.Bytes,entry.Utc,ct);
                        SafeFileSystem.RequireUnchanged(folder,entry);
                        cache.Put(path,stamp,row);
                    }
                    Add(row);
                }
                break;
            }
            case VersionOrigin.Git:
            {
                Guard.Require(session?.Root==project.Root,"gitReview");
                tree=await session!.TreeAsync(source.Key,ct);
                skipped=tree.Skipped;commit=tree.Commit;
                name=source.Key+" · "+commit[..10];
                List<string> need=[];
                foreach(var entry in tree.Files.Values)
                {
                    ct.ThrowIfCancellationRequested();
                    if(Skip(entry.Path))continue;
                    if(cache.Get<VersionFile>(entry.Path,entry.ObjectId,out var hit))Add(hit);
                    else need.Add(entry.Path);
                }
                using var buffer=new VersionBuffer();
                if(need.Count>0)await tree.ReadAsync(need,(blob,stream,token)=>
                {
                    var row=buffer.Read(stream,blob.Path,blob.Bytes,0,token);
                    cache.Put(row.Path,blob.ObjectId,row);
                    Add(row);
                },ct);
                break;
            }
            case VersionOrigin.Backup:
            {
                archive=await backups.InspectAsync(source.Key,ct);
                var info=archive.Info;
                name=info.ProjectName+" · "+info.Key[..8];backup=source.Key;
                Dictionary<string,BackupItem> need=new(StringComparer.Ordinal);
                foreach(var item in archive.Files(ct))
                {
                    if(Skip(item.Path))continue;
                    if(!opts.VerifyAll && cache.Get<VersionFile>(item.Path,item.Hash,out var row))
                        Add(row with {Modified=item.Modified});
                    else need.Add(item.Path,item);
                }
                using var buffer=new VersionBuffer();
                archive.Read(need.Keys,key=>
                {
                    var file=need[key];
                    return buffer.Sink(file.Path,file.Size,file.Modified,file.Hash,row=>
                    {
                        cache.Put(row.Path,file.Hash,row);
                        Add(row);
                    });
                },ct);
                break;
            }
            default:throw new EngineeringException("invalid");
        }
        ct.ThrowIfCancellationRequested();
        cache.Complete();
        Guard.Require(all.ContainsKey("ProjectSettings/ProjectVersion.txt") ||
            all.ContainsKey("Packages/manifest.json") && all.Keys.Any(AssetRules.IsAsset),"projectMismatch");
        string version=all.GetValueOrDefault("ProjectSettings/ProjectVersion.txt")?.Facts?.Editor??"";
        string pipeline=ProjectProbe.DescribePipeline(all.GetValueOrDefault("ProjectSettings/GraphicsSettings.asset")?.Facts?.PipelineId??"",
            all.GetValueOrDefault("Packages/manifest.json")?.Facts?.SrpPackages??0);
        var stampInfo=new VersionStamp(name,archive?.Info.Utc??Units.Now,version,pipeline,bytes,all.Count,warnings,skipped,pointers,
            commit,backup,Generated:opts.IncludeGenerated);
        gate.Report("version",all.Count,all.Count,name,bytes,true);
        return new VersionTree(project.Id,source,stampInfo,all,cache.Reused,folder,tree,archive);
    },ct);
}
