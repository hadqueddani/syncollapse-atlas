using Atlas.Analytics;
using Atlas.Core;
using Atlas.Storage;

namespace Atlas.Engineering;

public sealed class EventReports(EngineeringStore store,EngineeringReports writer,Scanner scanner,DiagnosticService diagnostics,
    BuildAnalysis builds,PerformanceSessions sessions,AtlasDatabase db)
{
    public async Task<EngineeringBook> Generate(AutoReport type,ExecutionContextInfo context,ReportOptions options,CancellationToken ct)
    {
        var t=context.Target;
        var p=t.Project;
        var progress=context.Progress;
        ct.ThrowIfCancellationRequested();
        var eventId=context.Signal.Capture;
        Capture? Current(EvidenceKind family,long? selected)
        {
            if(eventId.HasValue && store.FindCapture(p.Id,family,eventId.Value) is {} exact)return exact;
            return (selected.HasValue?store.FindCapture(p.Id,family,selected.Value):null)??store.History(p.Id,family,1).FirstOrDefault();
        }

        if(type==AutoReport.Diagnostics)
        {
            await scanner.ScanAsync(p,ct,progress);
            await diagnostics.CheckAsync(p,t.Options,DiagnosticService.Problems,ct,progress);
            return EngineeringBook.Diagnostics(options,db.ReadFindings(p.Id,DiagnosticService.Problems,ct).ToArray());
        }
        BuildView? build=null;
        if(type is AutoReport.Build or AutoReport.Summary)
        {
            var source=Current(EvidenceKind.Build,t.Selections?.Build);
            if(source!=null)build=await builds.LoadAsync(source,ct);
            if(type==AutoReport.Build)
                return EngineeringBook.Build(options,build??throw new EngineeringException("needBuild"),t.BuildBudget);
        }
        var budget=t.Frames??new();
        FrameSeries? series=null;
        FrameSummary? metrics=null;
        if(type is AutoReport.Performance or AutoReport.Summary)
        {
            if(Current(EvidenceKind.Performance,t.Selections?.Performance) is {} recording)
            {
                series=await sessions.LoadAsync(recording,ct);
                metrics=PerformanceStatistics.Measure(series,FrameSpan.All(series),budget,ct);
            }
            if(type==AutoReport.Performance)
            {
                if(series==null || metrics==null)throw new EngineeringException("needFrames");
                return EngineeringBook.Performance(options,series,metrics,budget,Bottlenecks.Analyze(series,metrics,budget,ct));
            }
        }
        Guard.Require(type is AutoReport.Summary or AutoReport.Storage,"invalidAction");
        var scan=await scanner.ScanAsync(p,ct,progress);
        return EngineeringBook.ProjectSummary(options,scan,type==AutoReport.Summary,context.Signal.Event,
            build,t.BuildBudget,series?.Capture,metrics,budget);
    }

    public Task<string> Export(EngineeringBook book,string folder,CancellationToken ct,IProgress<WorkProgress>? progress)=>
        writer.WriteAsync(folder,EngineeringFormat.Html,()=>book,ct,progress);
}
