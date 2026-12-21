using Atlas.Core;

namespace Atlas.Engineering;

/// <summary>A half-open scene visit. The same scene may be unloaded and entered repeatedly.
/// Zero-based sample indices, the Unity frame number and the capture identity remain distinct.</summary>
public sealed record FrameVisit(long Project,long Session,string Digest,int Index,long Number,string Scene,int Start,int End)
{
    public static FrameVisit At(FrameSeries data,int at)
    {
        Guard.Require(at>=0 && at<data.Count,"timeline");
        var (start,end,name)=data.SceneRange(at);
        return new(data.Capture.Project,data.Capture.Id,data.Capture.Digest,at,data[at,FrameMetric.Frame]!.Value,
            name,start,end);
    }

    public Capture Resolve(EngineeringStore store,long project)
    {
        Guard.Require(project==Project,"projectMismatch");
        var capture=store.FindCapture(project,EvidenceKind.Performance,Session);
        Guard.Require(capture!=null && capture.Digest==Digest && 0<=Start && Start<=Index && Index<End,"stale");
        // Capture.Count is the number of packets plus events. Read a single indexed packet
        // instead of reopening all counters to validate the end of the range.
        using var db=store.Open();
        using var q=db.Query("""
            SELECT r.payload FROM rows r JOIN evidence e ON e.id=r.capture
            WHERE r.capture=$i AND r.kind='frames' AND e.project=$p AND e.digest=$d ORDER BY r.n DESC LIMIT 1
            """,null,("$i",Session),("$p",project),("$d",Digest));
        var last=Exchange.Read<FramePacket>(q.ExecuteScalar() as string??throw new EngineeringException("stale"));
        Guard.Require(End<=last.First+last.Length,"stale");
        return capture!;
    }
}

public sealed record SceneAsset(UsageNode Asset,UsageObservation Witness,UsageLink? Via,int Depth,bool Historical)
{
    public bool Direct=>Via==null;
    public Confidence Confidence=>Historical?Confidence.Uncertain:Via!=null || Witness.Inferred?Confidence.Inferred:Confidence.Confirmed;
}

/// <summary>Candidate links for investigation. Neither a reported load nor a static link proves
/// a resource was drawn in the selected frame. Limits constrain fan-out on very large graphs.</summary>
public sealed record FrameResources(FrameVisit Visit,SceneAsset[] Assets,bool Limited)
{
    public const int MaxAssets=4096,MaxLinks=65536;
    public static FrameResources Find(UsageGraph graph,FrameVisit visit,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Guard.Require(graph.ProjectId==visit.Project,"projectMismatch");
        Dictionary<UsageNode,UsageObservation> roots=[];
        bool limited=false;
        foreach(var o in graph.Observations)
        {
            ct.ThrowIfCancellationRequested();
            if(o.Capture.Id!=visit.Session || o.Capture.Digest!=visit.Digest || !o.Asset.IsAsset ||
               o.Index<visit.Start || o.Index>=visit.End ||
               o.Scene.Length!=0 && visit.Scene.Length!=0 && o.Scene!=visit.Scene)continue;
            if(roots.TryGetValue(o.Asset,out var prior))
            {
                if((o.Inferred,Math.Abs(o.Index-visit.Index)).CompareTo((prior.Inferred,Math.Abs(prior.Index-visit.Index)))>=0)continue;
            }
            else if(roots.Count>=MaxAssets){limited=true;continue;}
            roots[o.Asset]=o;
        }
        List<SceneAsset> rows=[];
        HashSet<UsageNode> seen=[];
        foreach(var observation in roots.Values.OrderBy(x=>x.Historical).ThenBy(x=>x.Inferred).ThenBy(x=>Math.Abs(visit.Index-x.Index)))
        {
            rows.Add(new(observation.Asset,observation,null,0,observation.Historical));
            seen.Add(observation.Asset);
        }
        int links=0;
        for(int i=0;i<rows.Count;i++)
        {
            var row=rows[i];
            foreach(var link in row.Asset.Outgoing)
            {
                ct.ThrowIfCancellationRequested();
                if(++links>MaxLinks)return new(visit,[..rows],true);
                var child=link.Target;
                if(!link.Enabled || !child.IsAsset || seen.Contains(child))continue;
                if(rows.Count>=MaxAssets)return new(visit,[..rows],true);
                seen.Add(child);
                var header=row.Witness.Capture.Header;
                bool old=row.Historical || child.File.ModifiedUtc>header.Utc || child.Source.MetaModified>header.Utc;
                rows.Add(new(child,row.Witness,link,row.Depth+1,old));
            }
        }
        return new(visit,[..rows],limited);
    }
}
