using Atlas.Analytics;
using Atlas.Core;
using Atlas.Engineering;
using Atlas.Optimizer;

namespace Atlas.Desktop;

public sealed partial class PerformanceModel
{
    static bool Above(FrameBudget limits,FrameSummary summary)=>
        Enum.GetValues<FrameMetric>().Any(metric=>limits.Limit(metric).HasValue && summary[metric] is {Count:>0} m &&
            100d*m.Exceeded/m.Count>limits.AllowedOver);

    void PublishFrameEvent(AutomationEvent kind,Capture session,FrameSummary m)
    {
        if(session.Header.Synthetic)return;
        Shell.Signal(session.Project,kind,new(Platform:session.Header.Platform,OverBudget:Above(Budget,m),
            Evidence:EvidenceKind.Performance),session.Id);
    }

    async Task AddedCapture(Project p,Capture capture,CancellationToken ct)
    {
        bool regression=Shell.Listens(p.Id,AutomationEvent.Regression);
        if(capture.Header.Synthetic || !regression && !Shell.Listens(p.Id,AutomationEvent.BudgetExceeded))return;
        var limits=Budget;
        var series=await sessions.LoadAsync(capture,ct);
        var measurements=await Task.Run(()=>PerformanceStatistics.Measure(series,FrameSpan.All(series),limits,ct),ct);
        if(Above(limits,measurements))PublishFrameEvent(AutomationEvent.BudgetExceeded,capture,measurements);
        if(!regression)return;
        var before=await Task.Run(()=>Hub.Store.History(p.Id,EvidenceKind.Performance).FirstOrDefault(c=>c.Id!=capture.Id &&
            !c.Header.Synthetic && c.Header.Origin==capture.Header.Origin && c.Header.Platform==capture.Header.Platform &&
            c.Header.Utc<capture.Header.Utc),ct);
        if(before==null)return;
        var reference=await sessions.LoadAsync(before,ct);
        var delta=await Task.Run(()=>PerformanceComparison.Compare(reference,
            PerformanceStatistics.Measure(reference,FrameSpan.All(reference),limits,ct),series,measurements),ct);
        if(delta.Regression)PublishFrameEvent(AutomationEvent.Regression,capture,measurements);
    }
}

public sealed partial class ShellModel
{
    internal void DiffAlerts(EvidenceDelta[] linked)
    {
        foreach(var item in linked.Where(x=>x.Comparable && x.Regression && x.B!=null).DistinctBy(x=>x.B!.Id))
        {
            var current=item.B!;
            if(!current.Header.Synthetic)Signal(current.Project,AutomationEvent.Regression,
                new(Platform:current.Header.Platform,Evidence:item.Kind),current.Id);
        }
    }

    internal async Task CheckWithEventsAsync(DiagnosticService service,Project project,string topic,CancellationToken ct)
    {
        var id=project.Id;
        bool references=topic==DiagnosticService.Problems && Listens(id,AutomationEvent.BrokenReferences);
        Task<HashSet<(string Path,string Guid)>> Broken()=>Task.Run(()=>Db.ReadFindings(id,topic,ct)
            .Where(x=>x.Code=="unresolved" && AssetRules.IsAsset(x.Path)).Select(x=>(x.Path,x.Detail)).ToHashSet(),ct);
        var before=references?await Broken():null;
        int n=await service.CheckAsync(project,Options,topic,ct,Progress());
        if(before!=null)
        {
            var after=await Broken();
            after.ExceptWith(before);
            foreach(var key in after.Select(x=>x.Path).Distinct(RelativePath.Comparer))
                Signal(id,AutomationEvent.BrokenReferences,new(key,Diagnostic:Severity.Warning,Broken:after.Count));
        }
        if(n>0 && topic==DiagnosticService.Duplicates && Listens(id,AutomationEvent.Duplicates))
        {
            await Task.Run(()=>
            {
                foreach(var row in Db.ReadFindings(id,topic,ct).Where(x=>AssetRules.IsAsset(x.Path)))
                    Signal(id,AutomationEvent.Duplicates,new(row.Path,Diagnostic:row.Severity,Duplicates:n));
            },ct);
        }
    }

    internal void SuppressWrites(Project p,IEnumerable<string> paths)=>
        observer.Suppress(p.Id,paths,TimeSpan.FromSeconds(20));

    internal async Task BeforeConversionAsync(MediaPlan plan,CancellationToken ct)
    {
        if(!observer.Active)return;
        foreach(var group in plan.Jobs.Where(x=>x.Error==null && x.Source.Unity.Root!=null)
            .GroupBy(x=>x.Source.Unity.Root!,RelativePath.Comparer))
        {
            var project=Catalog.FirstOrDefault(p=>RelativePath.Comparer.Equals(p.Root,group.Key));
            if(project==null)continue;
            var keys=group.Select(x=>Path.GetRelativePath(project.Root,x.Source.Path).Replace('\\','/'));
            await BeforeChangesAsync(project,keys,ct);
        }
    }
}
