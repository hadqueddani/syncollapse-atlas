namespace Atlas.Engineering;

public sealed record ResourceChange(ChangeKind Kind, Contribution? Before, Contribution? After)
{
    public string Path => (After ?? Before!).Path;
    public long Delta => (After?.Bytes ?? 0) - (Before?.Bytes ?? 0);
    public double? Percent => Before?.Bytes>0 ? Delta*100d/Before.Bytes : null;
}

public sealed record LinkChange(string Path, string Target, bool Added);
public sealed record BuildDelta(Capture From, Capture To, BuildMetric Metric, ResourceChange[] Changes,
    Dictionary<BuildCategory,long> Categories, LinkChange[] Links, string[] Warnings, string[] Settings)
{
    public long? OutputDelta => To.Header.OutputBytes - From.Header.OutputBytes;
    public long? DurationDelta => To.Header.DurationMs - From.Header.DurationMs;
    public double? Percent => From.Header.OutputBytes>0 ? OutputDelta*100d/From.Header.OutputBytes : null;
}

public static class BuildComparison
{
    public static IEnumerable<BuildDelta> Compare(BuildView baseline, IEnumerable<BuildView> targets, BuildMetric metric, CancellationToken ct)
    {
        foreach (var other in targets) yield return Compare(baseline,other,metric,ct);
    }

    public static BuildDelta Compare(BuildView before, BuildView after, BuildMetric metric, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Guard.Require(before.Capture.Project == after.Capture.Project,"projectMismatch");
        List<string> warnings = [], settings = [];
        if (before.Header.Platform != after.Header.Platform || before.Header.Platform=="Unknown") warnings.Add("platformMismatch");
        if (before.Header.Configuration != after.Header.Configuration || string.IsNullOrEmpty(before.Header.Configuration))
            warnings.Add("configurationMismatch");
        if (before.Header.Unity != after.Header.Unity) settings.Add("unity");
        if (before.Header.Configuration != after.Header.Configuration) settings.Add("configuration");
        if (before.Header.Options != after.Header.Options) settings.Add("options");
        if (before.Header.Platform != after.Header.Platform) settings.Add("platform");
        if (before.Scope != after.Scope || before.Scope is BuildScope.Partial or BuildScope.FolderOnly ||
            before.Capture.Issues + after.Capture.Issues>0) warnings.Add("coverageMismatch");
        if (before.Header.Synthetic || after.Header.Synthetic) warnings.Add("synthetic");

        var left = before.Items(metric);
        var right = after.Items(metric);
        List<ResourceChange> changes = [];
        Dictionary<BuildCategory,long> categories = [];
        if (left.Length == 0 || right.Length == 0) warnings.Add("missingMetric");
        else
        {
            var remaining = left.ToDictionary(x=>x.Key);
            List<Contribution> missing=[];
            // Consume every stable identity before considering a fallback. A new anonymous item
            // at the old name of a moved asset must not steal its GUID match.
            foreach(var item in right)
            {
                ct.ThrowIfCancellationRequested();
                if(remaining.Remove(item.Key,out var prior))Classify(prior,item);
                else missing.Add(item);
            }
            if(missing.Count!=0)
            {
                var paths=new Dictionary<string,Contribution?>(StringComparer.Ordinal);
                foreach(var asset in remaining.Values)
                    if(!paths.TryAdd(asset.Path,asset))paths[asset.Path]=null;
                var seen=new HashSet<string>(StringComparer.Ordinal);
                foreach(var asset in missing)
                    if(!seen.Add(asset.Path))paths.Remove(asset.Path);
                foreach(var item in missing)
                {
                    ct.ThrowIfCancellationRequested();
                    Contribution? former=null;
                    if(paths.TryGetValue(item.Path,out var match) && match!=null &&
                        (item.Key.StartsWith("path/",StringComparison.Ordinal) || match.Key.StartsWith("path/",StringComparison.Ordinal)))
                        remaining.Remove(match.Key,out former);
                    Classify(former,item);
                }
            }
            void Classify(Contribution? former,Contribution item)
            {
                if (former == null) changes.Add(new(ChangeKind.Added,null,item));
                else if (former.Bytes != item.Bytes || former.Category != item.Category || former.Role != item.Role ||
                         former.Location != item.Location || former.Group != item.Group || former.Variants != item.Variants ||
                         !former.Containers.SequenceEqual(item.Containers) ||
                         former.Fingerprint.Length>0 && item.Fingerprint.Length>0 && former.Fingerprint!=item.Fingerprint)
                    changes.Add(new(ChangeKind.Modified,former,item));
                else if (former.Path!=item.Path) changes.Add(new(ChangeKind.Moved,former,item));
            }
            changes.AddRange(remaining.Values.Select(x=>new ResourceChange(ChangeKind.Removed,x,null)));
            foreach (var c in before.Distribution(metric)) categories[c.Category] = -c.Bytes;
            foreach (var c in after.Distribution(metric)) categories[c.Category] = checked(categories.GetValueOrDefault(c.Category)+c.Bytes);
        }
        List<LinkChange> links = [];
        CompareEdges(before.Dependencies,after.Dependencies);
        if(links.Count>1 && before.Packed.Length>0 && after.Packed.Length>0)
            ReconcileMoves(links,before.Packed,after.Packed,ct);
        CompareEdges(before.Layout.Dependencies,after.Layout.Dependencies);
        CompareEdges(before.Layout.Members,after.Layout.Members);
        void CompareEdges(Dictionary<string,string[]> a,Dictionary<string,string[]> b)
        {
            // A v1 capture without edge records cannot prove that a graph was collected and empty.
            if ((a.Count==0 || b.Count==0) && a.Count!=b.Count)
            {
                warnings.Add("missingGraph"); return;
            }
            foreach (var path in a.Keys.Union(b.Keys))
            {
                ct.ThrowIfCancellationRequested();
                var original = a.GetValueOrDefault(path) ?? [];
                var updated = b.GetValueOrDefault(path) ?? [];
                links.AddRange(updated.Except(original).Select(x=>new LinkChange(path,x,true)));
                links.AddRange(original.Except(updated).Select(x=>new LinkChange(path,x,false)));
            }
        }
        return new(before.Capture,after.Capture,metric,
            changes.OrderByDescending(c=>Math.Abs(c.Delta)).ThenBy(c=>c.Path,StringComparer.Ordinal).ToArray(),
            categories,[..links],[..warnings.Distinct()],[..settings]);
    }

    // Only reconcile changed asset links when both endpoints are provably the same.
    // Bundle edges have a different namespace and cannot be inferred from project GUIDs.
    static void ReconcileMoves(List<LinkChange> links,Contribution[] before,Contribution[] after,CancellationToken ct)
    {
        if(!links.Any(x=>x.Added) || !links.Any(x=>!x.Added))return;
        var names=new HashSet<string>(StringComparer.Ordinal);
        foreach(var link in links){names.Add(link.Path);names.Add(link.Target);}
        Dictionary<string,string> Ids(Contribution[] entries)
        {
            var values=new Dictionary<string,string>(StringComparer.Ordinal);
            foreach(var entry in entries)
            {
                ct.ThrowIfCancellationRequested();
                if(names.Contains(entry.Path) && !values.TryAdd(entry.Path,entry.Guid))values[entry.Path]="";
            }
            return values;
        }
        var left=Ids(before);
        var right=Ids(after);
        string Identity(string path,bool added)
        {
            var own=(added?right:left).GetValueOrDefault(path);
            return string.IsNullOrEmpty(own)?path:"\0"+own;
        }
        (string Owner,string Target) Pair(LinkChange item)=>(Identity(item.Path,item.Added),Identity(item.Target,item.Added));
        var added=links.Where(l=>l.Added).Select(Pair).ToHashSet();
        added.IntersectWith(links.Where(l=>!l.Added).Select(Pair));
        links.RemoveAll(x=>added.Contains(Pair(x)));
    }
}
