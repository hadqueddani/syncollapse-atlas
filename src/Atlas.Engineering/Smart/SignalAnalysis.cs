using Atlas.Core;

namespace Atlas.Engineering;

public sealed record FrameSignal(FrameVisit Visit,PerformanceFinding Finding,int Recorded,int Inferred,int Historical,bool Limited);
public sealed record GeometrySignal(SourceGeometry Source,int VertexLimit,UsageState Usage,bool Shared,int Incoming,
    long? EstimatedCpu,long? EstimatedGpu,int Objects,FrameVisit? Visit=null,Confidence? Association=null,bool Historical=false);
public sealed record AnalysisSources(long? Performance,FrameBudget? Budget,int Links,int ReadGaps,int DynamicGaps,ModelSurvey? Models);

public sealed partial class OptimizationAnalysis
{
    public const int SmartModels=64;

    async Task<AnalysisSources> InspectSignals(UsageGraph usage,AnalysisRequest request,MemoryResult memoryResult,
        OptimizationRules rules,CancellationToken ct,IProgress<WorkProgress>? progress)
    {
        var profile=request.Profile;
        FrameBudget? budget=null;
        ModelSurvey? survey=null;
        if(profile.Includes(Rule.GeometryReview))
            survey=await (geometry??new GeometryEvidence(new())).SurveyAsync(store,usage,ct,progress,SmartModels,exclude:request.Excluded);
        var dense=survey?.Rows.Where(m=>m.Shape?.Vertices>profile.Vertices).ToDictionary(m=>m.Path,StringComparer.Ordinal)??[];
        Dictionary<string,(FrameVisit Visit,Confidence Link,bool Historical)> associations=[];
        if(request.Performance is {} take && profile.Includes(Rule.FramePressure))
        {
            Guard.Require(take.Project==usage.ProjectId,"projectMismatch");
            Guard.Require(request.Device.Matches(take.Header.Platform),"platformMismatch");
            budget=request.Frames??new();
            budget.Validate();
            var series=await new PerformanceSessions(store).LoadAsync(take,ct);
            var stats=PerformanceStatistics.Measure(series,FrameSpan.All(series),budget,ct);
            foreach(var finding in Bottlenecks.Analyze(series,stats,budget,ct))
            {
                ct.ThrowIfCancellationRequested();
                if(finding.Problem is PerformanceProblem.Gaps or PerformanceProblem.FrameCap or PerformanceProblem.VSync)continue;
                var visit=FrameVisit.At(series,finding.At);
                var around=FrameResources.Find(usage,visit,ct);
                int historical=around.Assets.Count(x=>x.Historical);
                int recorded=around.Assets.Count(x=>x.Confidence==Confidence.Confirmed);
                var signal=new FrameSignal(visit,finding,recorded,around.Assets.Length-historical-recorded,historical,around.Limited);
                var certainty=finding.Confidence switch
                {
                    Confidence.Confirmed=>EvidenceQuality.Confirmed,Confidence.Inferred=>EvidenceQuality.Medium,_=>EvidenceQuality.Low
                };
                // The signal belongs to the session. Never populate its affected files from co-occurrence.
                rules.Add(Rule.FramePressure,"Performance",[],$"{finding.Metric} · ×{finding.Hits:N0}",finding.Problem.ToString(),
                    execution:Execution.Information,confidence:certainty,risk:Risk.Low,
                    key:take.Digest+"|"+finding.Problem+"|"+finding.Metric,frame:signal);
                if(finding.Problem is not (PerformanceProblem.DrawVolume or PerformanceProblem.RenderThread or PerformanceProblem.GpuBound)
                    && finding.Metric is not (FrameMetric.GpuUs or FrameMetric.Triangles))continue;
                foreach(var x in around.Assets)
                {
                    if(!dense.ContainsKey(x.Asset.Path))continue;
                    // Preserve the strongest witness, without affecting rank, threshold or estimated savings.
                    if(associations.TryGetValue(x.Asset.Path,out var prior) &&
                        (prior.Link==Confidence.Confirmed || prior.Link==Confidence.Inferred && x.Confidence!=Confidence.Confirmed))continue;
                    associations[x.Asset.Path]=(visit,x.Confidence,x.Historical);
                }
            }
        }
        if(dense.Count>0)
        {
            var memory=memoryResult.Items.Where(x=>dense.ContainsKey(x.Resource.Path)).ToLookup(x=>x.Resource.Path);
            foreach(var (path,model) in dense)
            {
                ct.ThrowIfCancellationRequested();
                var source=model.Shape!;
                var node=usage.Find(path)!;
                var objects=memory[path].Where(m=>m.Resource.Origin==DataOrigin.Editor).ToArray();
                // Never compare an unknown or partially sampled set of sub-assets as a complete footprint.
                long? Size(Func<MemoryEstimate,long?> measure)=>objects.Length==0 || objects.Any(x=>measure(x)==null)
                    ?null:MemoryTotals.Known(objects.Select(measure));
                bool linked=associations.TryGetValue(path,out var witness);
                var facts=new GeometrySignal(source,profile.Vertices,node.State,node.Shared,node.Incoming.Count,
                    Size(m=>m.Cpu),Size(m=>m.Gpu),objects.Length,linked?witness.Visit:null,linked?witness.Link:null,linked && witness.Historical);
                rules.Add(Rule.GeometryReview,"Geometry",[path],$"{source.Vertices:N0} > {profile.Vertices:N0}",
                    $"{source.Triangles:N0} △ · {Units.Size(source.BufferBytes)}",execution:Execution.Manual,
                    confidence:EvidenceQuality.Confirmed,risk:Risk.Moderate,quality:Impact.Potential,cost:Effort.Moderate,geometry:facts);
            }
        }
        return new(budget==null?null:request.Performance?.Id,budget,usage.Links,usage.ReadGaps,usage.DynamicGaps,survey);
    }
}
