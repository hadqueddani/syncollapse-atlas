using Atlas.Core;
using Atlas.Storage;

namespace Atlas.Engineering;

public enum UsageState
{
    ConfirmedUsed,Referenced,RuntimeObserved,DynamicallyReferenced,IncludedInBuild,EditorOnly,
    PotentiallyUnused,UnresolvedUsage,Excluded,MissingReference
}
public enum UsageSignal
{
    Scene,Preloaded,Settings,Resources,Streaming,Bundle,Address,Plugin,Code,Assembly,Localization,Package,
    Custom,External,AssetDatabase,Serialized,Config,Load,Build,Observed,Resident,Missing,Ambiguous,ReadGap,
    Dynamic,Inactive,Editor,Excluded,Unreachable,Historical,Reachable,Incoming,Cycle,SubAsset
}

public sealed record UsageProof(UsageSignal Signal,string Detail,Confidence Confidence=Confidence.Inferred,
    int Line=0,long? FileId=null,long? Session=null,string Scene="",string Constraint="");
public sealed record UsageLink(UsageNode Source,UsageNode Target,UsageProof Evidence,bool Enabled)
{
    public bool Dynamic=>Evidence.Signal is UsageSignal.Load or UsageSignal.Config;
}
public sealed record UsageObservation(UsageNode Asset,Capture Capture,string Scene,string Detail,int Index,long? FileId,bool Historical,bool Inferred=false);
public sealed record UsageScope(long Session,string Scene,int Count,long Bytes,bool Historical);
public sealed record UsageOverlap(UsageNode Asset,bool Left,bool Right);
public sealed record UsageHop(UsageNode Node,int Depth,UsageLink Edge);

public sealed class UsageNode
{
    internal UsageNode(int id,SourceAsset source,bool external=false)
    {
        Id=id;Source=source;External=external;
    }
    internal int Id {get;}
    public SourceAsset Source {get;}
    public IndexEntry File=>Source.File;
    public string Guid=>Source.Guid;
    public string Path=>File.Path;
    public bool External {get;}
    public bool IsAsset=>AssetRules.IsAsset(Path) && !External;
    public bool HasMeta=>Source.MetaModified>0 && Guid.Length==32;
    public bool Reachable=>RootId>=0;
    public bool Shared {get;internal set;}
    public bool Exclusive=>Reachable && !Shared;
    public int Cycle {get;internal set;}
    public UsageState State {get;internal set;}
    public UsageSignal Reason {get;internal set;}
    public bool EntryPoint {get;internal set;}
    public bool Editor {get;internal set;}
    public bool Ignore {get;internal set;}
    public bool Ambiguous {get;internal set;}
    public bool Gap {get;internal set;}
    public bool Missing {get;internal set;}
    public bool Observed {get;internal set;}
    public bool Packed {get;internal set;}
    public bool Conditional {get;internal set;}
    public bool HasDynamic {get;internal set;}
    public string Assembly {get;internal set;}="";
    internal int RootId=-1;
    internal UsageLink? Via;
    internal List<UsageLink>? Outputs,Inputs;
    internal List<UsageProof>? Proofs;
    public IReadOnlyList<UsageProof> Evidence=>Proofs??(IReadOnlyList<UsageProof>)Array.Empty<UsageProof>();
    public IReadOnlyList<UsageLink> Outgoing=>Outputs??(IReadOnlyList<UsageLink>)Array.Empty<UsageLink>();
    public IReadOnlyList<UsageLink> Incoming=>Inputs??(IReadOnlyList<UsageLink>)Array.Empty<UsageLink>();

    internal void Note(UsageProof proof)=>(Proofs??=[]).Add(proof);
    public override string ToString()=>Path;
}

public sealed class UsageGraph
{
    readonly Dictionary<string,UsageNode> lookup;
    public long ProjectId {get;}
    public string Root {get;}
    public UsageOptions Options {get;}
    public IReadOnlyList<UsageNode> Nodes {get;}
    public IReadOnlyList<UsageObservation> Observations {get;}
    public IReadOnlyList<UsageScope> Scopes {get;}
    public int Links {get;}
    public int Components {get;}
    public int DynamicGaps {get;}
    public int ReadGaps {get;}
    public int CacheHits {get;}
    public long Created {get;}=Units.Now;
    public int Assets {get;}
    public int Candidates {get;}
    public long CandidateBytes {get;}
    public UsageNode? Find(string path)=>lookup.GetValueOrDefault(path);

    internal UsageGraph(Project project,UsageOptions options,List<UsageNode> nodes,Dictionary<string,UsageNode> paths,
        List<UsageObservation> observations,int links,int dynamicGaps,int readGaps,int hits,CancellationToken ct)
    {
        ProjectId=project.Id; Root=project.Root; Options=options; Nodes=nodes; lookup=paths;
        Links=links; DynamicGaps=dynamicGaps; ReadGaps=readGaps; CacheHits=hits;
        Observations=observations;
        Scopes=observations.GroupBy(o=>(o.Capture.Id,o.Scene)).Select(g=>
        {
            var assets=g.Select(a=>a.Asset).Distinct().ToArray();
            return new UsageScope(g.Key.Id,g.Key.Scene,assets.Length,assets.Sum(x=>x.File.Bytes),g.Any(x=>x.Historical));
        }).ToArray();
        Components=Cycles(ct);
        Trace(ct);
        foreach(var node in nodes)
        {
            ct.ThrowIfCancellationRequested();
            (node.State,node.Reason)=Classify(node);
            if(!node.IsAsset)continue;
            Assets++;
            if(node.State==UsageState.PotentiallyUnused){Candidates++;CandidateBytes+=node.File.Bytes;}
        }
    }

    public IEnumerable<UsageOverlap> Compare(UsageScope a,UsageScope b,CancellationToken ct)
    {
        HashSet<UsageNode> left=[],right=[];
        foreach(var o in Observations)
        {
            ct.ThrowIfCancellationRequested();
            if(o.Capture.Id==a.Session && o.Scene==a.Scene)left.Add(o.Asset);
            if(o.Capture.Id==b.Session && o.Scene==b.Scene)right.Add(o.Asset);
        }
        foreach(var asset in left)yield return new(asset,true,right.Contains(asset));
        foreach(var asset in right)if(!left.Contains(asset))yield return new(asset,false,true);
    }

    // First reach records the shortest witness. One extra pass per vertex is enough to
    // propagate the fact that at least two distinct roots reach it (even across cycles).
    void Trace(CancellationToken ct)
    {
        Queue<UsageNode> queue=new();
        foreach(var node in Nodes)
            if(node.EntryPoint){node.RootId=node.Id;queue.Enqueue(node);}
        while(queue.TryDequeue(out var item))
        {
            ct.ThrowIfCancellationRequested();
            if(item.Outputs==null)continue;
            foreach(var edge in item.Outputs)
            {
                if(!edge.Enabled)continue;
                var target=edge.Target;
                if(target.RootId<0)
                {
                    target.RootId=item.RootId;
                    target.Shared=item.Shared;
                    target.Via=edge;
                    queue.Enqueue(target);
                }
                else if(!target.Shared && (target.RootId!=item.RootId || item.Shared))
                {
                    target.Shared=true;
                    queue.Enqueue(target);
                }
            }
        }
    }

    // Iterative Kosaraju. Never recurse on project-defined input.
    int Cycles(CancellationToken ct)
    {
        int cycles=0;
        bool[] seen=new bool[Nodes.Count];
        List<int> order=[];
        Stack<(int Node,int Next)> walk=new();
        foreach(var n in Nodes)
        {
            if(seen[n.Id] || n.Outputs==null)continue;
            seen[n.Id]=true;walk.Push((n.Id,0));
            while(walk.TryPop(out var cur))
            {
                ct.ThrowIfCancellationRequested();
                var edges=Nodes[cur.Node].Outgoing;
                if(cur.Next>=edges.Count){order.Add(cur.Node);continue;}
                walk.Push((cur.Node,cur.Next+1));
                var e=edges[cur.Next];int child=e.Target.Id;
                if(e.Enabled && !seen[child]){seen[child]=true;walk.Push((child,0));}
            }
        }
        Array.Clear(seen);
        List<UsageNode> component=[];
        for(int i=order.Count-1;i>=0;i--)
        {
            if(seen[order[i]])continue;
            var start=Nodes[order[i]];
            component.Clear();component.Add(start);seen[start.Id]=true;
            for(int index=0;index<component.Count;index++)
            {
                ct.ThrowIfCancellationRequested();
                foreach(var link in component[index].Incoming)
                {
                    var source=link.Source;
                    if(link.Enabled && !seen[source.Id]){seen[source.Id]=true;component.Add(source);}
                }
            }
            if(component.Count==1 && !start.Outgoing.Any(x=>x.Enabled && x.Target==start))continue;
            cycles++;
            foreach(var member in component)member.Cycle=cycles;
        }
        return cycles;
    }

    (UsageState,UsageSignal) Classify(UsageNode node)
    {
        if(node.Ignore)return (UsageState.Excluded,UsageSignal.Excluded);
        if(node.Ambiguous)return (UsageState.UnresolvedUsage,UsageSignal.Ambiguous);
        if(node.Missing)return (UsageState.MissingReference,UsageSignal.Missing);
        if(node.Observed)return (UsageState.RuntimeObserved,UsageSignal.Observed);
        if(node.Packed)return (UsageState.IncludedInBuild,UsageSignal.Build);
        if(node.Editor && !node.Reachable)return (UsageState.EditorOnly,UsageSignal.Editor);
        if(node.Gap)return (UsageState.UnresolvedUsage,UsageSignal.ReadGap);
        if(node.HasDynamic)return (UsageState.DynamicallyReferenced,UsageSignal.Load);
        if(node.EntryPoint)
        {
            var signal=node.Evidence.FirstOrDefault(p=>p.Signal==UsageSignal.Scene)?.Signal??node.Evidence.FirstOrDefault()?.Signal??UsageSignal.Reachable;
            return (signal==UsageSignal.Scene?UsageState.ConfirmedUsed:UsageState.Referenced,signal);
        }
        if(node.Reachable)return (UsageState.Referenced,UsageSignal.Reachable);
        if(node.Incoming.Count!=0)return (UsageState.Referenced,UsageSignal.Incoming);
        if(!node.IsAsset || node.Conditional || node.Evidence.Any(x=>x.Signal is UsageSignal.Historical or UsageSignal.Dynamic)
            || node.File.Kind is AssetKind.Script or AssetKind.Plugin || !node.HasMeta || ReadGaps>0)
            return (UsageState.UnresolvedUsage,node.Conditional?UsageSignal.Inactive:UsageSignal.ReadGap);
        return (UsageState.PotentiallyUnused,UsageSignal.Unreachable);
    }

    public UsageNode[] Chain(UsageNode node)
    {
        List<UsageNode> chain=[node];
        while(node.Via!=null){node=node.Via.Source;chain.Add(node);}
        chain.Reverse();
        return [..chain];
    }
    public IEnumerable<UsageHop> Traverse(UsageNode start,bool reverse,CancellationToken ct,bool includeConditional=false)
    {
        HashSet<int> seen=[start.Id];
        Queue<(UsageNode Node,int Depth)> queue=new();
        queue.Enqueue((start,0));
        while(queue.TryDequeue(out var item))
        {
            ct.ThrowIfCancellationRequested();
            foreach(var edge in reverse?item.Node.Incoming:item.Node.Outgoing)
            {
                var next=reverse?edge.Source:edge.Target;
                if((edge.Enabled || includeConditional) && seen.Add(next.Id))
                {
                    yield return new(next,item.Depth+1,edge);
                    queue.Enqueue((next,item.Depth+1));
                }
            }
        }
    }

    public UsageNode[] Chain(UsageNode from,UsageNode to,CancellationToken ct)
    {
        if(from==to)return [from];
        Dictionary<UsageNode,UsageNode> back=[];
        foreach(var visit in Traverse(from,false,ct))
        {
            back.Add(visit.Node,visit.Edge.Source);
            if(visit.Node!=to)continue;
            var chain=new List<UsageNode>{to};
            while(to!=from){to=back[to];chain.Add(to);}
            chain.Reverse();
            return [..chain];
        }
        return [];
    }
}
