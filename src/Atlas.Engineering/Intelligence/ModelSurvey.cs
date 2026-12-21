using Atlas.Core;
using Atlas.Infrastructure;
using Atlas.Optimizer;
using Atlas.Optimizer.Geometry;

namespace Atlas.Engineering;

/// <summary>Decoded vertex/index layout. These values are independent of a Unity importer's
/// batching, runtime allocation, compression, LOD selection or scene instance count.</summary>
public sealed record SourceGeometry(int Vertices,int Triangles,int Parts,long BufferBytes,string? ReadOnlyReason);
public sealed record SurveyedModel(string Path,SourceGeometry? Shape,string? Error=null);
public sealed record ModelSurvey(SurveyedModel[] Rows,int Available,int Reused)
{
    public int Measured=>Rows.Count(x=>x.Shape!=null);
    public bool Limited=>Rows.Length<Available;
}

public sealed partial class GeometryEvidence
{
    sealed record SavedShape(SourceGeometry Shape,MeshFile[] Sources);

    // A user can explicitly inspect every model in Asset Intelligence. Smart Optimization
    // uses a bounded selection, preferring the largest supported sources.
    public Task<ModelSurvey> SurveyAsync(EngineeringStore store,UsageGraph graph,CancellationToken ct,
        IProgress<WorkProgress>? progress=null,int? maximum=null,bool force=false,IEnumerable<string>? exclude=null)=>Task.Run(async()=>
    {
        ct.ThrowIfCancellationRequested();
        if(maximum is <0)throw new ArgumentOutOfRangeException(nameof(maximum));
        var omitted=new HashSet<string>(exclude??[],RelativePath.Comparer);
        var candidates=graph.Nodes.Where(n=>
        {
            ct.ThrowIfCancellationRequested();
            return n.IsAsset && n.File.Kind==AssetKind.Model && GeometryEngine.CanRead(n.Path) && !omitted.Contains(n.Path);
        }).OrderByDescending(n=>n.File.Bytes).ThenBy(n=>n.Path,StringComparer.Ordinal).ToArray();
        int count=Math.Min(maximum??int.MaxValue,candidates.Length);
        var result=new SurveyedModel[count];
        var gate=new ProgressGate(progress);
        using var cache=new DerivedCache(store,graph.ProjectId,"geometry-v1",force);
        int reused=0;
        for(int i=0;i<count;i++)
        {
            ct.ThrowIfCancellationRequested();
            var f=candidates[i].File;
            gate.Report("geometry",i,count,f.Path);
            try
            {
                SafeFileSystem.RequireUnchanged(graph.Root,new(f.Path,f.Bytes,f.ModifiedUtc));
                string full=SafeFileSystem.Child(graph.Root,f.Path);
                string key=f.Bytes+"/"+f.ModifiedUtc;
                if(cache.Get<SavedShape>(f.Path,key,out var data) && await StillValid(full,data,ct))
                {
                    result[i]=new(f.Path,data.Shape);
                    reused++;
                }
                else
                {
                    var loaded=await ReadShape(full,ct);
                    SafeFileSystem.RequireUnchanged(graph.Root,new(f.Path,f.Bytes,f.ModifiedUtc));
                    result[i]=new(f.Path,loaded.Shape);
                    if(loaded.Sources.Length!=0)cache.Put(f.Path,key,loaded);
                }
            }
            catch(Exception ex) when(SafeFileSystem.Recoverable(ex) || ex is MediaException or TimeoutException or System.ComponentModel.Win32Exception)
            {
                result[i]=new(f.Path,null,MediaException.Reason(ex));
            }
        }
        ct.ThrowIfCancellationRequested();
        cache.Complete();
        gate.Report("geometry",count,count,"");
        return new ModelSurvey(result,candidates.Length,reused);
    },ct);

    async Task<SavedShape> ReadShape(string full,CancellationToken ct)
    {
        var m=await engine.ImportAsync(full,ct).ConfigureAwait(false);
        return new(new(m.VertexCount,m.TriangleCount,m.Parts.Length,m.BufferBytes,m.ReadOnlyReason),
            m.Features.MissingLibraries>0 || m.MissingTextures ? [] : m.Sources);
    }

    static async Task<bool> StillValid(string full,SavedShape item,CancellationToken ct)
    {
        if(item?.Shape is not {Vertices:>0,Triangles:>0,Parts:>0,BufferBytes:>0} ||
            item.Sources is not {Length:>0 and <=4224} || item.Sources[0]?.Relative!=Path.GetFileName(full))return false;
        string parent=Path.GetDirectoryName(full)!;
        foreach(var file in item.Sources)
        {
            ct.ThrowIfCancellationRequested();
            if(file?.Hash is not {Length:64} || string.IsNullOrEmpty(file.Relative))return false;
            try
            {
                var entry=SafeFileSystem.Stat(parent,file.Relative);
                if(entry.Bytes!=file.Bytes || entry.Utc!=file.Modified ||
                    await Streams.HashAsync(SafeFileSystem.Child(parent,file.Relative),ct).ConfigureAwait(false)!=file.Hash)return false;
                SafeFileSystem.RequireUnchanged(parent,entry);
            }
            catch(Exception ex) when(SafeFileSystem.Recoverable(ex)){return false;}
        }
        return true;
    }
}
