using Atlas.Core;

namespace Atlas.Engineering;

public sealed record PlanStep(string Path,string[] Recommendations,Suggestion[] Changes,Execution Execution,
    Signature? Signature,Risk Risk,Savings Estimate, string[] Dependencies);
public sealed record OptimizationPlan(string Id,long Project,long Scanned,long Created,string Revision,
    OptimizationProfile Profile,PlatformProfile Platform,Advice[] Selected,PlanStep[] Steps,Savings Potential,Savings AuthorizedScope,
    string[] Conflicts,GitEvidence Git,long? BuildId=null,Savings? Before=null,UsageReview? AssetReview=null)
{
    public bool Ready => Steps.Length>0 && Conflicts.Length==0;
    public bool Editor => Steps.Any(s=>s.Execution==Execution.EditorReview);
}

public static class OptimizationPlanner
{
    static readonly ChangeAction[] Order = [ChangeAction.Quarantine, ChangeAction.TextureLimit, ChangeAction.TextureEncoding,
        ChangeAction.DisableMips, ChangeAction.AudioFrequency, ChangeAction.AudioLoad, ChangeAction.MeshCompression];

    public static OptimizationPlan Make(AnalysisBatch source,IEnumerable<string> ids,CancellationToken ct=default)
    {
        ct.ThrowIfCancellationRequested();
        var chosen=ids.ToHashSet(StringComparer.Ordinal);
        Guard.Require(chosen.Count>0,"nothingSelected");
        var selected=source.Items.Where(a=>chosen.Contains(a.Id)).ToArray();
        Guard.Require(selected.Length==chosen.Count,"stale");
        var memory=source.Memory.Items.ToDictionary(m=>m.Resource.Key);
        List<PlanStep> steps=[];
        List<Savings> totals=[];
        HashSet<string> conflicts=[];
        if(source.Synthetic)conflicts.Add("syntheticPlan");
        HashSet<string> countedFiles=new(RelativePath.Comparer);
        foreach (var group in selected.GroupBy(a=>a.OutputPath?"\0"+a.Path:a.Path,RelativePath.Comparer))
        {
            ct.ThrowIfCancellationRequested();
            var items=group.ToArray();
            var changes=items.Where(x=>x.Applicable).ToArray();
            // Only actionable suggestions enter the execution list. Manual opportunities stay in the report.
            if (changes.Length>0)
            {
                var first=changes.First();
                bool multiple=changes.Any(a=>a.Signature!=first.Signature || a.Execution!=first.Execution);
                if (multiple || first.Signature==null || changes.Any(a=>a.Suggestion.Action==ChangeAction.None)) conflicts.Add("incompatible");
                var ordered=changes.Select(x=>x.Suggestion).Distinct().OrderBy(x=>Array.IndexOf(Order,x.Action)).ToArray();
                if (ordered.GroupBy(x=>x.Action).Any(g=>g.Count()>1)) conflicts.Add("conflictingValues");
                if (first.Execution==Execution.LocalReview && (!RecoveryRules.Eligible(group.Key) || ordered.Any(s=>s.Action!=ChangeAction.Quarantine)))
                    conflicts.Add("incompatible");
                if (first.Execution==Execution.EditorReview && (!AssetRules.IsAsset(group.Key) || ordered.Any(s=>s.Action==ChangeAction.Quarantine)))
                    conflicts.Add("incompatible");
                // Both controlled actions preserve the original bytes under Assets/.
                var projected=Project(changes,memory,source.Device) with {Source=0};
                steps.Add(new(group.Key,changes.Select(x=>x.Id).ToArray(),ordered,first.Execution,
                    first.Signature,changes.Max(a=>a.Risk),projected,
                    changes.SelectMany(a=>a.Dependencies).Distinct().ToArray()));
            }
            var values=Project(items,memory,source.Device);
            if (values.Source.HasValue || values.Local.HasValue || values.Build.HasValue)
            {
                var paths=items.SelectMany(x=>x.Files.Select(f=>x.OutputPath?"\0"+f:f)).Distinct(RelativePath.Comparer).ToArray();
                if (paths.Any(countedFiles.Contains))
                    values=values with {Source=null,Local=null,Build=null};
                else countedFiles.UnionWith(paths);
            }
            totals.Add(values);
        }
        if (steps.Select(x=>x.Execution).Distinct().Count()>1) conflicts.Add("splitTargets");
        if (steps.Count>2000) conflicts.Add("splitBatch");
        if (steps.Count>0 && source.Git.State is "conflict" or "untrusted") conflicts.Add("gitReview");
        var changed=source.Git.Paths?.ToHashSet(RelativePath.Comparer);
        if(changed!=null && steps.Any(s=>changed.Contains(s.Path) || changed.Contains(s.Path+".meta"))) conflicts.Add("gitPending");
        return new(Guid.NewGuid().ToString("N"),source.Project,source.Scanned,Units.Now,source.Revision,source.Profile,
            source.Device,selected,[..steps],Savings.Combine(totals),Savings.Combine(steps.Select(s=>s.Estimate)),[..conflicts],source.Git,source.BuildId,source.Before);
    }

    static Savings Project(Advice[] group,Dictionary<string,MemoryEstimate> original,PlatformProfile device)
    {
        var sums=new List<Savings>();
        foreach (var objects in group.GroupBy(x=>x.ObjectKey))
        {
            // A row may have resolution, format and mip changes. Re-evaluate its final shape once.
            if (objects.Key!="" && original.TryGetValue(objects.Key,out var before))
            {
                var sim=new Simulation();
                bool changed=false;
                foreach (var item in objects.OrderBy(x=>Array.IndexOf(Order,x.Suggestion.Action)))
                {
                    var s=item.Suggestion;
                    var next=s.Action switch
                    {
                        ChangeAction.TextureLimit=>sim with {Maximum=int.Parse(s.Value,System.Globalization.CultureInfo.InvariantCulture)},
                        ChangeAction.TextureEncoding=>sim with {Format=s.Value},
                        ChangeAction.DisableMips=>sim with {Mipmaps=false},
                        ChangeAction.AudioLoad=>sim with {Load=Enum.Parse<LoadPolicy>(s.Value)},
                        ChangeAction.AudioFrequency=>sim with {Frequency=int.Parse(s.Value,System.Globalization.CultureInfo.InvariantCulture)},
                        _ when item.Rule is Rule.TextureReadable or Rule.MeshReadable=>sim with {Readable=false},
                        _=>sim
                    };
                    if (next!=sim) changed=true;
                    sim=next;
                }
                if (changed)
                {
                    var after=MemoryEstimator.Simulate(before,device,sim);
                    sums.Add(new(Cpu:after.CpuSaving,Gpu:after.GpuSaving));
                }
            }
            else sums.Add(new(Cpu:objects.Max(x=>x.Savings.Cpu),Gpu:objects.Max(x=>x.Savings.Gpu)));
        }
        var cost=Savings.Combine(sums);
        return cost with { Source=group.Max(x=>x.Savings.Source), Local=group.Max(x=>x.Savings.Local), Build=group.Max(x=>x.Savings.Build) };
    }
}
