namespace Atlas.Engineering;

public enum ImpactMeasure
{
    Output,Installed,Download,BuildMs,PeakMemory,ManagedPeak,GraphicsPeak,EstimatedCpu,EstimatedGpu,
    Fps,FrameMs,P95,P99,Allocation
}
public sealed record EvidenceDelta(ImpactMeasure Measure,Capture? A,Capture? B,double? Before,double? After,string[] Warnings,bool Regression=false)
{
    public double? Change=>After-Before;
    public bool Comparable=>Warnings.Length==0 && Change.HasValue;
    public bool Bytes=>Measure is not (ImpactMeasure.Fps or ImpactMeasure.FrameMs or ImpactMeasure.P95 or ImpactMeasure.P99 or ImpactMeasure.BuildMs);
    public string Unit=>Bytes?"B":Measure==ImpactMeasure.Fps?"FPS":"ms";
    public EvidenceKind Kind=>(A??B)!.Header.Family;
}

public sealed partial class EngineeringStore
{
    public Capture? FindCapture(long project,EvidenceKind kind,long id)
    {
        using var db=Open();
        using var q=db.Query("SELECT header,amount,issues,digest FROM evidence WHERE id=$i AND project=$p AND family=$k",
            null,("$p",project),("$i",id),("$k",(int)kind));
        using var r=q.ExecuteReader();
        return r.Read()?new(id,project,Exchange.Read<CaptureHeader>(r.GetString(0)),r.GetInt32(1),r.GetInt32(2),r.GetString(3)):null;
    }
}

/// <summary>Links are explicit because an imported session near a commit time does not prove
/// which code it measured. Preserve platform, coverage and sampling caveats alongside deltas.</summary>
public sealed class DiffEvidence(EngineeringStore store,PerformanceSessions frames,MemoryImporter memory)
{
    public Task<EvidenceDelta[]> CompareAsync(ProjectComparison pair,VersionEvidence? prior,VersionEvidence? next,
        CancellationToken ct)=>Task.Run(async()=>
    {
        var x=prior??pair.A.Stamp.Evidence??new();
        var y=next??pair.B.Stamp.Evidence??new();
        List<EvidenceDelta> rows=[];
        await Add(EvidenceKind.Build,x.Build,y.Build);
        await Add(EvidenceKind.Inventory,x.Inventory,y.Inventory);
        await Add(EvidenceKind.Session,x.Memory,y.Memory);
        await Add(EvidenceKind.Performance,x.Performance,y.Performance);
        return rows.ToArray();

        async Task Add(EvidenceKind k,long? idA,long? idB)
        {
            if(!idA.HasValue && !idB.HasValue)return;
            ct.ThrowIfCancellationRequested();
            var a=idA.HasValue?store.FindCapture(pair.A.Project,k,idA.Value):null;
            var b=idB.HasValue?store.FindCapture(pair.B.Project,k,idB.Value):null;
            if(a==null && b==null)throw new EngineeringException("stale");
            var warnings=new HashSet<string>();
            if(a==null || b==null)warnings.Add("missingSide");
            else
            {
                if(a.Id==b.Id)warnings.Add("sameCapture");
                if(a.Header.Configuration!=b.Header.Configuration || a.Header.Options!=b.Header.Options ||
                    a.Header.Origin!=b.Header.Origin)warnings.Add("origin");
                if(a.Header.Platform!=b.Header.Platform)warnings.Add("platform");
                if(a.Header.Unity!=b.Header.Unity)warnings.Add("unity");
            }
            void Validate(VersionTree tree,Capture? item)
            {
                if(item==null)return;
                if(item.Header.Synthetic)warnings.Add("synthetic");
                if(item.Issues>0)warnings.Add("gaps");
                if(item.Header.Unity.Length>0 && tree.Stamp.Unity.Length>0 && item.Header.Unity!=tree.Stamp.Unity)
                    warnings.Add("versionConflict");
                if(item.Header.Result is "Failed" or "Cancelled")warnings.Add("failedBuild");
            }
            Validate(pair.A,a);Validate(pair.B,b);
            void Row(ImpactMeasure metric,double? left,double? right,bool regression=false)
            {
                if(!left.HasValue && !right.HasValue)return;
                rows.Add(new(metric,a,b,left,right,[..warnings],regression && warnings.Count==0));
            }
            switch(k)
            {
                case EvidenceKind.Build:
                    Row(ImpactMeasure.Output,a?.Header.OutputBytes,b?.Header.OutputBytes);
                    Row(ImpactMeasure.Installed,a?.Header.InstalledBytes,b?.Header.InstalledBytes);
                    Row(ImpactMeasure.Download,a?.Header.DownloadBytes,b?.Header.DownloadBytes);
                    Row(ImpactMeasure.BuildMs,a?.Header.DurationMs,b?.Header.DurationMs);
                    break;
                case EvidenceKind.Session:
                {
                    var old=a!=null?await memory.LoadAsync(a,ct):null;
                    var current=b!=null?await memory.LoadAsync(b,ct):null;
                    if(old!=null && current!=null && current.Compare(old).Warnings.Contains("durationMismatch"))warnings.Add("duration");
                    Row(ImpactMeasure.PeakMemory,old?.Used.Peak,current?.Used.Peak);
                    Row(ImpactMeasure.ManagedPeak,old?.Managed.Peak,current?.Managed.Peak);
                    Row(ImpactMeasure.GraphicsPeak,old?.Graphics.Peak,current?.Graphics.Peak);
                    break;
                }
                case EvidenceKind.Inventory:
                {
                    MemoryTotals? Estimate(Capture? item)
                    {
                        if(item==null)return null;
                        var p=PlatformProfile.Defaults.FirstOrDefault(z=>z.Matches(item.Header.Platform));
                        if(p==null){warnings.Add("unknown");return null;}
                        return MemoryTotals.Of(memory.Inventory(item,ct).Select(r=>MemoryEstimator.Estimate(r,p)));
                    }
                    var old=Estimate(a);
                    var current=Estimate(b);
                    void Estimated(ImpactMeasure metric,long? l,long? r,int? lc,int? rc)
                    {
                        if(lc!=old?.Count || rc!=current?.Count)warnings.Add("partialInventory");
                        Row(metric,l,r);
                        warnings.Remove("partialInventory");
                    }
                    Estimated(ImpactMeasure.EstimatedCpu,old?.Cpu,current?.Cpu,old?.CpuKnown,current?.CpuKnown);
                    Estimated(ImpactMeasure.EstimatedGpu,old?.Gpu,current?.Gpu,old?.GpuKnown,current?.GpuKnown);
                    break;
                }
                case EvidenceKind.Performance:
                {
                    var fa=a!=null?await frames.LoadAsync(a,ct):null;
                    var fb=b!=null?await frames.LoadAsync(b,ct):null;
                    FrameSummary? Stats(FrameSeries? s)=>s==null?null:PerformanceStatistics.Measure(s,FrameSpan.All(s),new(),ct);
                    var old=Stats(fa);
                    var current=Stats(fb);
                    if(fa!=null && fb!=null)warnings.UnionWith(PerformanceComparison.Compare(fa,old!,fb,current!).Differences);
                    Row(ImpactMeasure.Fps,old?.AverageFps,current?.AverageFps);
                    Row(ImpactMeasure.FrameMs,old?.MeanMs,current?.MeanMs,current?.MeanMs>old?.MeanMs*1.05);
                    Row(ImpactMeasure.P95,old?.P95,current?.P95,current?.P95>old?.P95*1.10);
                    Row(ImpactMeasure.P99,old?.P99,current?.P99);
                    Row(ImpactMeasure.Allocation,old?[FrameMetric.GcAlloc]?.Mean,current?[FrameMetric.GcAlloc]?.Mean);
                    break;
                }
            }
        }
    },ct);
}
