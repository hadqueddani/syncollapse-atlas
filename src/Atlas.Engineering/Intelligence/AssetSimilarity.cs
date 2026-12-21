using Atlas.Analytics;
using Atlas.Core;
using Atlas.Infrastructure;
using Atlas.Optimizer;
using Atlas.Storage;

namespace Atlas.Engineering;

public delegate Task<Fingerprint> ModelSignature(string path,CancellationToken ct);

public sealed class AssetSimilarity(AtlasDatabase db,EngineeringStore store,DiagnosticService diagnostics,
    MediaProbe probe,MediaViews views,ToolProcess tools,ModelSignature? shape=null)
{
    public Task<SimilarityResult> FindAsync(Project project,Preferences preferences,Capabilities capabilities,
        bool perceptual,CancellationToken ct,IProgress<WorkProgress>? progress=null,bool force=false)=>Task.Run(async ()=>
    {
        ct.ThrowIfCancellationRequested();
        var actual=db.Get(project.Id);
        Guard.Require(actual?.Root==project.Root && actual.ScannedUtc>0,"stale");
        await diagnostics.CheckAsync(actual!,preferences,DiagnosticService.Duplicates,ct,progress,reuseHashes:!force);
        Dictionary<string,IndexedAsset> hashes=[];
        List<SimilarityHit> pairs=[];
        List<SkippedMatch> skipped=[];
        List<IndexedAsset> remaining=[];
        var gate=new ProgressGate(progress);
        int analyzed=0;
        bool limited=false;
        foreach(var f in db.IndexedAssets(project.Id,ct))
        {
            if(f.File.Hash is {Length:64} hash && f.File.Bytes>0 && !hashes.TryAdd(hash,f))
            {
                var first=hashes[hash];
                var size=Units.Size(first.File.Bytes);
                pairs.Add(new(first.File.Path,f.File.Path,first.Guid,f.Guid,SimilarityKind.Sha256,1,size,size,hash));
                continue;
            }
            if(perceptual && f.File.Kind is AssetKind.Texture or AssetKind.Audio or AssetKind.Model)remaining.Add(f);
        }
        foreach(var issue in db.ReadFindings(project.Id,DiagnosticService.Duplicates,ct))
            if(issue.Code=="unreadable" && AssetRules.IsAsset(issue.Path))skipped.Add(new(issue.Path,"io"));
        using var cache=new DerivedCache(store,project.Id,"fingerprint-v1",force);
        var index=new MatchIndex(remaining.Count<=300);
        for(int i=0;i<remaining.Count;i++)
        {
            ct.ThrowIfCancellationRequested();
            var asset=remaining[i];var f=asset.File;
            gate.Report("similarity",i,remaining.Count,f.Path);
            if(analyzed>=150_000){limited=true;break;}
            try
            {
                string key=f.Bytes+"/"+f.ModifiedUtc+"/"+capabilities.Version;
                bool Current(Fingerprint hint)
                {
                    if(hint.Samples is not {Length:>0})return false;
                    if(hint.Kind!=SimilarityKind.Shape)return true;
                    if(hint.Buffers==null || shape==null)return false;
                    var parent=Path.GetDirectoryName(SafeFileSystem.Child(project.Root,f.Path))!;
                    foreach(var side in hint.Buffers)
                    {
                        ct.ThrowIfCancellationRequested();
                        var entry=SafeFileSystem.Stat(parent,side.Relative);
                        if(entry.Bytes!=side.Bytes || entry.Utc!=side.Modified)return false;
                    }
                    return true;
                }
                if(!cache.Get<Fingerprint>(f.Path,key,out var vector,Current))
                {
                    SafeFileSystem.RequireUnchanged(project.Root,new(f.Path,f.Bytes,f.ModifiedUtc));
                    var full=SafeFileSystem.Child(project.Root,f.Path);
                    if(f.Kind==AssetKind.Model)
                    {
                        if(shape==null)throw new MediaException("format");
                        vector=await shape(full,ct);
                    }
                    else
                    {
                        var info=await probe.InspectAsync(full,capabilities,ct);
                        vector=info.Family switch
                        {
                            Family.Image when info.Frames<=1=>MediaFingerprint.Image(
                                await views.FrameAsync(full,info,capabilities,0,192,ct),info),
                            Family.Audio=>await MediaFingerprint.Audio(full,info,capabilities,tools,ct),
                            _=>throw new MediaException("format")
                        };
                    }
                    SafeFileSystem.RequireUnchanged(project.Root,new(f.Path,f.Bytes,f.ModifiedUtc));
                    cache.Put(f.Path,key,vector);
                }
                var best=index.Add(asset,vector,ct);
                if(best!=null)pairs.Add(best);
                analyzed++;
            }
            catch(Exception e) when(SafeFileSystem.Recoverable(e) || e is MediaException or TimeoutException or System.ComponentModel.Win32Exception)
            {skipped.Add(new(f.Path,MediaException.Reason(e)));}
        }
        ct.ThrowIfCancellationRequested();
        if(perceptual)cache.Complete();
        gate.Report("similarity",analyzed+skipped.Count,remaining.Count,force:true);
        Guard.Require(db.Get(project.Id)?.ScannedUtc==actual!.ScannedUtc,"stale");
        return new SimilarityResult([..pairs],[..skipped],analyzed,cache.Reused,limited || index.Capped);
    },ct);

    // Keep one strongest prior neighbour per file, plus all exact duplicate group members.
    // In larger sets, fall back to eight independent local signature bands with a bounded candidate pool.
    sealed class MatchIndex(bool exhaustive)
    {
        readonly Dictionary<(SimilarityKind Kind,int Band,int Key),List<int>> groups=[];
        readonly List<(IndexedAsset Asset,Fingerprint Vector)> items=[];
        readonly HashSet<int> candidates=[];
        public bool Capped {get;private set;}
        public SimilarityHit? Add(IndexedAsset file,Fingerprint value,CancellationToken ct)
        {
            candidates.Clear();
            int id=items.Count;
            if(exhaustive)
            {
                for(int i=0;i<id;i++)if(items[i].Vector.Kind==value.Kind)candidates.Add(i);
            }
            else
            {
                var bytes=value.Samples;
                for(int band=0;band<8;band++)
                {
                    int key=0;
                    for(int j=0;j<12;j++)
                    {
                        int idx=(band*13+j*71)%bytes.Length;
                        key=(key<<1)|(bytes[idx]>bytes[(idx+13+band)%bytes.Length]?1:0);
                    }
                    var bucket=(value.Kind,band,key);
                    if(!groups.TryGetValue(bucket,out var list))groups.Add(bucket,list=[]);
                    for(int i=list.Count-1;i>=0 && i>=list.Count-64;i--)candidates.Add(list[i]);
                    if(list.Count>64)Capped=true;
                    list.Add(id);
                }
            }
            items.Add((file,value));
            double threshold=value.Kind switch{SimilarityKind.Pixels=>.945,SimilarityKind.Sound=>.955,_=>.985};
            int best=-1;
            foreach(int candidate in candidates)
            {
                ct.ThrowIfCancellationRequested();
                double similarity=MediaFingerprint.Compare(items[candidate].Vector,value);
                if(similarity<threshold)continue;
                threshold=similarity;
                best=candidate;
                if(similarity>=.999999)break;
            }
            if(best<0)return null;
            var prior=items[best];
            var kind=value.Kind==SimilarityKind.Pixels && (prior.Vector.Width!=value.Width || prior.Vector.Height!=value.Height)?
                SimilarityKind.Resampled:value.Kind;
            return new(prior.Asset.File.Path,file.File.Path,prior.Asset.Guid,file.Guid,kind,threshold,prior.Vector.Detail,value.Detail);
        }
    }
}
