using Atlas.Core;

namespace Atlas.Engineering;

public sealed record BuildView(Capture Capture, Contribution[] Files, Contribution[] Packed, BuildPart[] Steps,
    Dictionary<string,string[]> Dependencies, SceneUsage[] Scenes, BundleAnalysis Layout)
{
    [System.Text.Json.Serialization.JsonIgnore] public bool LocalFolder {get;internal init;}
    public CaptureHeader Header => Capture.Header;
    public BuildScope Scope => Header.Origin switch
    {
        "Folder" => BuildScope.FolderOnly, "Addressables" or "Bundles" => BuildScope.BundleLayout,
        _ when Header.Detailed && Files.Length>0 && Packed.Length>0 && Capture.Issues == 0 && Header.Result == "Succeeded"
            && Header.OutputBytes.HasValue => BuildScope.Detailed,
        _ => BuildScope.Partial
    };
    public bool MissingPacked=>Header is {Origin:"Unity",Detailed:true,Result:"Succeeded"} && Packed.Length==0;
    public BuildMetric Preferred => Packed.Length>0 ? BuildMetric.Packed :
        Files.Length>0 ? BuildMetric.Output : BuildMetric.Bundles;
    public Contribution[] Items(BuildMetric metric) => metric switch
    {
        BuildMetric.Packed => Packed, BuildMetric.Output => Files, _ => Layout.Bundles
    };
    public CategoryTotal[] Distribution(BuildMetric metric)
    {
        var list = Items(metric);
        var total = list.Sum(c=>c.Bytes);
        return list.GroupBy(c=>c.Category).Select(g=>new CategoryTotal(g.Key,g.Sum(c=>c.Bytes),g.Count(),
            total>0 ? g.Sum(c=>c.Bytes)*100d/total : 0)).OrderByDescending(c=>c.Bytes).ToArray();
    }

    public IEnumerable<BuildLimit> Overruns(BuildBudget budget, BuildView? previous = null)
    {
        budget.Validate();
        if (Header.OutputBytes is long total && budget.Output is long max && total>max)
            yield return new("buildTotal","",total,max);
        if (budget.File is long single)
            foreach (var file in Files.Where(x=>x.Bytes>single)) yield return new("buildFile",file.Path,file.Bytes,single);
        if (budget.Bundle is long bundle)
            foreach (var item in Layout.Bundles.Concat(Files.Where(x=>x.Category == BuildCategory.AssetBundle)).Where(x=>x.Bytes>bundle).DistinctBy(x=>x.Path))
                yield return new("bundleLimit",item.Path,item.Bytes,bundle);
        if (budget.Categories != null)
            foreach (var category in Distribution(Preferred))
                if (budget.Categories.TryGetValue(category.Category,out var b) && category.Bytes>b)
                    yield return new("buildCategory","",category.Bytes,b,category.Category);
        if (budget.GrowthPercent is double growth && previous?.Header.OutputBytes > 0 && Header.OutputBytes is long current)
        {
            double percent = (current-previous.Header.OutputBytes.Value)*100d/previous.Header.OutputBytes.Value;
            if (percent>growth) yield return new("buildGrowth","",percent,growth);
        }
    }
}

public sealed class BuildAnalysis(EngineeringStore store)
{
    // A capture is append-only. Reuse a view already held by another page, without pinning
    // a large report in memory after the user closes it. Scope the cache to this database.
    readonly object sync = new();
    readonly Queue<WeakReference<BuildView>> recent = new();
    public Task<BuildView> LoadAsync(Capture capture, CancellationToken ct)
    {
        if(ct.IsCancellationRequested)return Task.FromCanceled<BuildView>(ct);
        lock(sync)
            foreach(var entry in recent)
                if(entry.TryGetTarget(out var view) && view.Capture==capture)return Task.FromResult(view);
        return Task.Run(()=>
        {
            var data=Analyze(capture,store.Rows(capture,ct).Select(Exchange.Read<BuildPart>),ct);
            if(capture.Header.Origin=="Folder" && !string.IsNullOrWhiteSpace(store.Preference(capture.Project,"output."+capture.Digest,"")))
                data=data with {LocalFolder=true};
            ct.ThrowIfCancellationRequested();
            lock(sync)
            {
                if(recent.Count>=8)recent.Dequeue();
                recent.Enqueue(new(data));
            }
            return data;
        },ct);
    }

    // Unity's anonymous PackedAssetInfo offsets and ordinals change when the set of containers changes.
    // Attribute those bytes to a type total, without inferring per-object identity across captures.
    static bool AnonymousEngine(BuildPart p) => p.Kind=="asset" && p.Guid.Length==0 &&
        p.Path.StartsWith("__Engine/",StringComparison.Ordinal) && p.Path.LastIndexOf('/')>9;

    internal static string Identity(BuildPart part) => part.Kind switch
    {
        "asset" when AnonymousEngine(part) => "engine/" + RelativePath.Parent(part.Path),
        "asset" when part.Guid.Length>0 => "guid/" + part.Guid,
        "asset" when part.Role == "BuiltIn" && part.Id.Length>0 => "builtin/" + part.Id,
        _ => "path/" + part.Path
    };

    public static BuildView Analyze(Capture capture, IEnumerable<BuildPart> rows, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Guard.Require(capture.Header.Family == EvidenceKind.Build);
        List<Contribution> files = [], bundles = [];
        Dictionary<string,BuildPart> assets = new(StringComparer.Ordinal);
        Dictionary<string,List<BuildPart>> multiple = new(StringComparer.Ordinal);
        List<BuildPart> steps = [], links = [];
        HashSet<string> scenes = new(StringComparer.Ordinal);
        Dictionary<string,HashSet<string>> edges = [], usage = [];
        int count=0;
        foreach (var row in rows)
        {
            ct.ThrowIfCancellationRequested();
            count++;
            switch (row.Kind)
            {
                case "file": files.Add(Entry(row)); break;
                case "bundle": bundles.Add(Entry(row)); break;
                case "step": steps.Add(row); break;
                case "asset":
                    var key = Identity(row);
                    if(!assets.TryAdd(key,row))
                    {
                        if(!multiple.TryGetValue(key,out var entries))multiple[key]=entries=[assets[key]];
                        entries.Add(row);
                    }
                    if (row.Container.Length>0) links.Add(row);
                    break;
                case "scene": scenes.Add(row.Path); break;
                case "usage": scenes.Add(row.Path); BundleAnalysis.Add(usage,row.Path,row.Target); break;
                case "edge": BundleAnalysis.Add(edges,row.Path,row.Target); break;
                default: links.Add(row); break;
            }
        }
        Guard.Require(count == capture.Count, "incomplete");
        var packed = new Contribution[assets.Count];
        int i=0;
        foreach (var (identity,first) in assets)
        {
            ct.ThrowIfCancellationRequested();
            if(!multiple.TryGetValue(identity,out var parts))
            {
                packed[i++]=Entry(first,identity);
                continue;
            }
            var main = parts.MaxBy(x=>x.Bytes)!;
            packed[i++] = Entry(main,identity) with
            {
                Bytes = parts.Sum(x=>x.Bytes!.Value),
                SourceBytes = Unique(parts.Select(x=>x.SourceBytes)),
                ImportedBytes = Unique(parts.Select(x=>x.ImportedBytes)),
                RawBytes = parts.All(x=>x.RawBytes.HasValue) ? parts.Sum(x=>x.RawBytes!.Value) : null,
                Containers = parts.Select(x=>x.Container).Where(x=>x.Length>0).Distinct().Order(StringComparer.Ordinal).ToArray(),
                Fingerprint = string.Join("|",parts.Select(x=>x.Fingerprint).Where(x=>x.Length>0).Distinct().Order(StringComparer.Ordinal)),
                Variants = parts.Max(x=>x.Variants)
            };
        }
        var graph = BundleAnalysis.Freeze(edges);
        return new(capture,[..files],packed,[..steps],graph,SceneAnalysis.Resolve([..scenes],graph,packed,ct,usage),
            BundleAnalysis.Analyze([..bundles],links,ct));
    }

    static Contribution Entry(BuildPart p,string? identity=null) => new(identity??Identity(p),AnonymousEngine(p)?RelativePath.Parent(p.Path):p.Path,p.Guid,p.Category,p.Bytes!.Value,p.SourceBytes,
        p.ImportedBytes,p.RawBytes,p.Fingerprint,p.Container.Length>0 ? [p.Container] : [],p.Location,p.Group,p.Role,p.Variants);
    static long? Unique(IEnumerable<long?> numbers)
    {
        var values = numbers.Where(x=>x.HasValue).Distinct().Take(2).ToArray();
        return values.Length == 1 ? values[0] : null;
    }
}
