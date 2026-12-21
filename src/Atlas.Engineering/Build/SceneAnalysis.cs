namespace Atlas.Engineering;

public sealed record SceneUsage(string Scene, int Direct, int Indirect, int Shared, int Exclusive,
    long? ExclusiveBytes, long? InclusiveBytes, int Unattributed, IReadOnlyDictionary<string,string> Parents,string[] Reported,string[] Untraced)
{
    public string[] Chain(string path)
    {
        if (path != Scene && !Parents.ContainsKey(path)) return [];
        var chain = new List<string> { path };
        while (Parents.TryGetValue(path, out var p))
        {
            chain.Add(p);
            path = p;
            if (path == Scene) break;
        }
        chain.Reverse();
        return [..chain];
    }
}

public sealed record BundleGroup(string Group,Placement Location);
public sealed record BundleShare(BundleGroup Key,int Count,long Bytes,double Share);

public sealed record BundleAnalysis(Contribution[] Bundles, Dictionary<string,string[]> Members,
    Dictionary<string,string[]> SharedMembers, Dictionary<string,string[]> Dependencies, string[] External,
    string[][] Redundant, string[][] SameContents)
{
    // The denominator is the reported bundle set across all delivery locations, never installed size.
    public BundleShare[] Groups { get; private init; }=[];
    public long KnownLocalBytes => Bundles.Where(x => x.Location == Placement.Local).Sum(x => x.Bytes);
    public long KnownRemoteBytes => Bundles.Where(x => x.Location == Placement.Remote).Sum(x => x.Bytes);
    public long UnclassifiedBytes => Bundles.Where(x => x.Location == Placement.Unknown).Sum(x => x.Bytes);

    internal static BundleAnalysis Analyze(Contribution[] bundles, IReadOnlyList<BuildPart> parts, CancellationToken ct)
    {
        HashSet<string> names = bundles.Select(b => b.Path).ToHashSet();
        var members = new Dictionary<string,HashSet<string>>();
        var owners = new Dictionary<string,HashSet<string>>();
        var dependencies = new Dictionary<string,HashSet<string>>();
        foreach (var item in parts)
        {
            ct.ThrowIfCancellationRequested();
            if (item.Kind == "requires") Add(dependencies,item.Path,item.Target);
            if (item.Kind != "member" && !(item.Kind == "asset" && names.Contains(item.Container))) continue;
            Add(members,item.Container,item.Path);
            Add(owners,item.Path,item.Container);
        }
        var outside = dependencies.Values.SelectMany(x=>x).Where(x => !names.Contains(x)).Distinct().Order(StringComparer.Ordinal).ToArray();
        var same = members.Where(x=>x.Value.Count>0).GroupBy(x=>string.Join('\n',x.Value.Order(StringComparer.Ordinal)))
            .Where(g=>g.Count()>1).Select(g=>g.Select(x=>x.Key).ToArray()).ToArray();
        var redundant = bundles.Where(x=>x.Fingerprint.Length>0).GroupBy(x=>(x.Bytes,x.Fingerprint))
            .Where(g=>g.Count()>1).Select(g=>g.Select(x=>x.Path).ToArray()).ToArray();
        long total=bundles.Sum(b=>b.Bytes);
        var split=bundles.GroupBy(b=>new BundleGroup(b.Group,b.Location)).Select(g=>
        {
            ct.ThrowIfCancellationRequested();
            var size=g.Sum(x=>x.Bytes);
            return new BundleShare(g.Key,g.Count(),size,total>0?size*100d/total:0d);
        }).OrderByDescending(g=>g.Bytes).ThenBy(g=>g.Key.Group,StringComparer.Ordinal).ThenBy(g=>g.Key.Location).ToArray();
        return new(bundles,Freeze(members),Freeze(owners.Where(x=>x.Value.Count>1)),Freeze(dependencies),outside,redundant,same)
            {Groups=split};
    }

    internal static void Add(Dictionary<string,HashSet<string>> map, string key, string value)
    {
        if (!map.TryGetValue(key, out var list)) map[key] = list = new(StringComparer.Ordinal);
        list.Add(value);
    }
    internal static Dictionary<string,string[]> Freeze(IEnumerable<KeyValuePair<string,HashSet<string>>> pairs)
        => pairs.ToDictionary(x=>x.Key,x=>x.Value.Order(StringComparer.Ordinal).ToArray(),StringComparer.Ordinal);
}

internal static class SceneAnalysis
{
    public static SceneUsage[] Resolve(string[] scenes, IReadOnlyDictionary<string,string[]> outgoing,
        Contribution[] packed, CancellationToken ct,Dictionary<string,HashSet<string>> usage)
    {
        if(scenes.Length==0)return [];
        Dictionary<string,long> byPath=new(StringComparer.Ordinal);
        foreach(var item in packed)
        {
            ct.ThrowIfCancellationRequested();
            byPath[item.Path]=checked(byPath.GetValueOrDefault(item.Path)+item.Bytes);
        }
        Dictionary<string,int> counts = [];
        Dictionary<string,Dictionary<string,string>> maps = [];
        // Each reached asset has one predecessor per scene. A diamond or cycle never adds a second copy.
        long visited = 0;
        foreach (var scene in scenes)
        {
            Dictionary<string,string> parents = [];
            Queue<string> pending = new();
            pending.Enqueue(scene);
            while (pending.TryDequeue(out var current))
            {
                ct.ThrowIfCancellationRequested();
                if (!outgoing.TryGetValue(current,out var targets)) continue;
                foreach (var path in targets)
                {
                    if (path == scene || !parents.TryAdd(path,current)) continue;
                    if (++visited > 6_000_000) throw new EngineeringException("largeGraph");
                    counts[path] = counts.GetValueOrDefault(path) + 1;
                    pending.Enqueue(path);
                }
            }
            if(usage.TryGetValue(scene,out var observed))
                foreach(var path in observed)
                    if(path!=scene && !parents.ContainsKey(path))
                    {
                        if(++visited>6_000_000)throw new EngineeringException("largeGraph");
                        counts[path]=counts.GetValueOrDefault(path)+1;
                    }
            maps[scene] = parents;
        }
        return maps.Select(pair =>
        {
            var scene = pair.Key;
            var paths = pair.Value;
            int shared = 0, unknown = 0, direct = 0, attributed = 0, attributableExclusive = 0;
            long exclusive = 0, inclusive = 0;
            var reported=usage.GetValueOrDefault(scene)??[];
            var extras=reported.Where(path=>path!=scene && !paths.ContainsKey(path)).ToArray();
            foreach (var path in paths.Keys.Concat(extras).Prepend(scene))
            {
                ct.ThrowIfCancellationRequested();
                bool common = counts.GetValueOrDefault(path) + (maps.ContainsKey(path) ? 1 : 0) > 1;
                if (path != scene)
                {
                    if (common) shared++;
                    if (paths.GetValueOrDefault(path) == scene) direct++;
                }
                if (!byPath.TryGetValue(path,out var size)) { unknown++; continue; }
                inclusive = checked(inclusive + size);
                attributed++;
                if (!common) { exclusive = checked(exclusive + size); attributableExclusive++; }
            }
            return new SceneUsage(scene,direct,paths.Count-direct,shared,paths.Count+extras.Length-shared,
                attributableExclusive>0 ? exclusive : null,attributed>0 ? inclusive : null,unknown,paths,[..reported],extras);
        }).ToArray();
    }
}
