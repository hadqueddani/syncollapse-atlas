using System.Text.Json;
using Atlas.Core;
using Atlas.Infrastructure;
using Atlas.Optimizer;
using Atlas.Storage;

namespace Atlas.Engineering;

public sealed record MemoryResult(long Project,long Scanned,PlatformProfile Platform,MemoryEstimate[] Items,
    MemoryTotals Totals,int Reused,int Stale,int Unavailable,Capture? Inventory,Capture? Build)
{
    public IEnumerable<string> BudgetAlerts()
    {
        if (Totals.Cpu>Platform.CpuBudget) yield return "ramBudget";
        if (Totals.Gpu>Platform.GpuBudget) yield return "gpuBudget";
    }
}

public sealed class MemoryAnalysis(AtlasDatabase db,EngineeringStore store,MemoryImporter importer,
    MediaProbe probe,MediaStore mediaStore)
{
    public Task<MemoryResult> AnalyzeAsync(Project project, PlatformProfile platform, CancellationToken ct,
        IProgress<WorkProgress>? progress=null, Capture? inventory=null, BuildView? build=null, bool force=false) =>
        Task.Run(async () =>
    {
        ct.ThrowIfCancellationRequested();
        platform.Validate();
        Guard.Require(project.ScannedUtc>0 && db.Get(project.Id)?.ScannedUtc==project.ScannedUtc,"stale");
        Guard.Require((inventory==null || inventory.Project==project.Id && platform.Matches(inventory.Header.Platform))
            && (build==null || build.Capture.Project==project.Id),"projectMismatch");
        var gate=new ProgressGate(progress);
        var root=SafeFileSystem.Root(project.Root);
        Dictionary<string,List<ResourceSpec>> editor=[];
        if (inventory!=null)
        {
            foreach (var resource in importer.Inventory(inventory,ct))
            {
                if (!editor.TryGetValue(resource.Path,out var list)) editor[resource.Path]=list=[];
                list.Add(resource);
                gate.Report("inventory",editor.Count,inventory.Count,resource.Path);
            }
        }
        Dictionary<string,Contribution> contributions=build?.Packed.GroupBy(x=>x.Path)
            .Where(g=>g.Count()==1).ToDictionary(x=>x.Key,x=>x.First())??[];
        List<MemoryEstimate> results=[];
        int reused=0,stale=0,unavailable=0,processed=0;
        var caps=Capabilities.Native() with { Tools=ToolPair.Preferred() };
        using var media=mediaStore.OpenReader();
        using var database=store.Open();
        using var lookup=database.Query("SELECT payload FROM metadata WHERE project=$p AND path=$k AND stamp=$s",
            null,("$p",project.Id),("$k",""),("$s",""));
        lookup.Prepare();
        using var cache=database.Query("""
            INSERT INTO metadata VALUES($p,$k,$s,$v) ON CONFLICT(project,path) DO UPDATE SET stamp=excluded.stamp,payload=excluded.payload
            """,null,("$p",project.Id),("$k",""),("$s",""),("$v",""));
        var workers=new ParallelOptions {MaxDegreeOfParallelism=Math.Clamp(Environment.ProcessorCount/4,1,4),CancellationToken=ct};
        foreach (var chunk in db.IndexedAssets(project.Id,ct)
                     .Where(a=>editor.ContainsKey(a.File.Path) || a.File.Kind is AssetKind.Texture or AssetKind.Audio or AssetKind.Video or AssetKind.Model ||
                         a.File.Path.EndsWith(".renderTexture",StringComparison.OrdinalIgnoreCase)).Chunk(192))
        {
            MemoryEstimate[][] batch=new MemoryEstimate[chunk.Length][];
            var changes=new (string Stamp,ResourceSpec Value)?[chunk.Length];
            await Parallel.ForEachAsync(Enumerable.Range(0,chunk.Length),workers,async(i,token)=>
            {
                var a=chunk[i]; var entry=a.File; string path=entry.Path;
                long? packed=contributions.TryGetValue(path,out var c) && (c.Guid=="" || c.Guid==a.Guid)?c.Bytes:null;
                ResourceSpec Missing(string code)=>new("resource",path,a.Guid,"source",entry.Bytes,entry.ModifiedUtc,a.MetaModified,
                    Origin:DataOrigin.FileHeader,Note:code);
                try
                {
                    token.ThrowIfCancellationRequested();
                    var actual=SafeFileSystem.Child(root,path);
                    SafeFileSystem.RequireUnchanged(root,new(path,entry.Bytes,entry.ModifiedUtc));
                    if (a.MetaModified>0) SafeFileSystem.RequireUnchanged(root,new(path+".meta",a.MetaSize,a.MetaModified));
                    else if(File.Exists(SafeFileSystem.Child(root,path+".meta"))) throw new EngineeringException("stale");
                    if (editor.TryGetValue(path,out var rows))
                    {
                        var first=rows[0];
                        bool matches=rows.All(x=>x.Guid==a.Guid && a.Guid!="" && x.SourceBytes==entry.Bytes &&
                            x.Modified==first.Modified && x.MetaModified==first.MetaModified && x.MetaHash==first.MetaHash &&
                            x.SourceHash==first.SourceHash);
                        // Preserve import evidence after a copy only when payload and sidecar still match.
                        if (matches && (entry.ModifiedUtc!=first.Modified || a.MetaModified!=first.MetaModified || first.Synthetic))
                        {
                            matches=first.SourceHash.Length==64 && first.MetaHash.Length==64 &&
                                await Streams.HashAsync(actual,token)==first.SourceHash &&
                                await Streams.HashAsync(SafeFileSystem.ExistingFile(actual+".meta"),token)==first.MetaHash;
                        }
                        if (matches)
                        {
                            batch[i]=rows.Select(x=>MemoryEstimator.Estimate(x with
                            {
                                Modified=entry.ModifiedUtc,MetaModified=a.MetaModified
                            },platform,packed)).ToArray();
                            return;
                        }
                        Interlocked.Increment(ref stale);
                    }
                    if (entry.Kind is not (AssetKind.Texture or AssetKind.Audio or AssetKind.Video))
                    {
                        batch[i]=[MemoryEstimator.Estimate(Missing("needEditor"),platform,packed)];
                        Interlocked.Increment(ref unavailable);
                        return;
                    }
                    string stamp=$"v2|{platform.Target}|{entry.Bytes}|{entry.ModifiedUtc}|{a.MetaSize}|{a.MetaModified}|{a.Guid}";
                    string? stored=null;
                    if (!force)
                    {
                        lock (lookup)
                        {
                            lookup.Parameters["$k"].Value=path;
                            lookup.Parameters["$s"].Value=stamp;
                            stored=lookup.ExecuteScalar() as string;
                        }
                    }
                    ResourceSpec? input=null;
                    if(stored!=null)
                    {
                        try { input=Exchange.Read<ResourceSpec>(stored); }
                        catch(JsonException) { /* Recompute a damaged cache entry. */ }
                        if(input?.Path!=path) input=null;
                    }
                    if (input==null)
                    {
                        var where=await ProjectPaths.InspectAsync(actual,token);
                        MediaInput? match;
                        lock(media) match=media.Find(actual,entry.Bytes,entry.ModifiedUtc,where);
                        MediaInfo info;
                        if (match!=null) { info=match.Info; Interlocked.Increment(ref reused); }
                        else info=await probe.InspectAsync(actual,caps,token);
                        var yaml=a.MetaModified==0?"":Streams.Text(SafeFileSystem.Child(root,path+".meta"),160*1024);
                        input=ImporterHints.Read(a,info,yaml,platform,where.MetaHash??"");
                        SafeFileSystem.RequireUnchanged(root,new(path,entry.Bytes,entry.ModifiedUtc));
                        if(a.MetaModified!=0) SafeFileSystem.RequireUnchanged(root,new(path+".meta",a.MetaSize,a.MetaModified));
                        changes[i]=(stamp,input);
                    }
                    else Interlocked.Increment(ref reused);
                    batch[i]=[MemoryEstimator.Estimate(input,platform,packed)];
                }
                catch (Exception ex) when (SafeFileSystem.Recoverable(ex) || ex is OverflowException or MediaException or JsonException or TimeoutException)
                {
                    changes[i]=null;
                    Interlocked.Increment(ref unavailable);
                    batch[i]=[MemoryEstimator.Estimate(Missing("unavailable"),platform,packed)];
                }
                finally
                {
                    gate.Report("memory",Interlocked.Increment(ref processed),null,path);
                }
            });
            ct.ThrowIfCancellationRequested();
            foreach (var rows in batch) results.AddRange(rows);
            if (!changes.Any(x=>x.HasValue)) continue;
            using var tx=database.BeginTransaction();
            cache.Transaction=tx;
            foreach (var change in changes)
            {
                ct.ThrowIfCancellationRequested();
                if (change is not { } update) continue;
                cache.Parameters["$k"].Value=update.Value.Path;
                cache.Parameters["$s"].Value=update.Stamp;
                cache.Parameters["$v"].Value=Exchange.Pack(update.Value);
                cache.ExecuteNonQuery();
            }
            tx.Commit();
            cache.Transaction=null;
        }
        ct.ThrowIfCancellationRequested();
        Guard.Require(db.Get(project.Id)?.ScannedUtc==project.ScannedUtc,"stale");
        gate.Report("memory",processed,processed,force:true);
        return new MemoryResult(project.Id,project.ScannedUtc,platform,[..results],MemoryTotals.Of(results),
            reused,stale,unavailable,inventory,build?.Capture);
    },ct);
}
