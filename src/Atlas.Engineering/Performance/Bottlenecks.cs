using Atlas.Core;
using static Atlas.Engineering.FrameMetric;

namespace Atlas.Engineering;

public enum PerformanceProblem
{
    OverBudget, CounterLimit, Pacing, VSync, FrameCap, CpuBound, GpuBound, RenderThread,
    DrawVolume, Physics, MemoryPressure, AllocationSpike, Collection, Loading, ShaderCompilation, Gaps
}

public sealed record PerformanceFinding(PerformanceProblem Problem,Confidence Confidence,FrameSpan Span,int At,
    FrameMetric Metric,double Observed,double? Threshold,int Hits,FrameMetric[] Related);

/// <summary>Counter co-occurrence is evidence for an investigation. It never identifies a responsible asset.</summary>
public static class Bottlenecks
{
    public static PerformanceFinding[] Analyze(FrameSeries s,FrameSummary summary,FrameBudget budget,CancellationToken ct=default)
    {
        var span=summary.Span;
        span.Check(s);
        budget.Validate();
        ct.ThrowIfCancellationRequested();
        List<PerformanceFinding> output=[];
        var device=s.Device;
        int n=span.Count;
        double targetUs=budget.Milliseconds*1000;
        const Confidence fact=Confidence.Confirmed, likely=Confidence.Inferred,possible=Confidence.Uncertain;
        void Add(PerformanceProblem key,Confidence certainty,int at,FrameMetric metric,double observed,double? threshold,int count,params FrameMetric[] others)
        {
            if(count>0) output.Add(new(key,certainty,span,at,metric,observed,threshold,count,others));
        }
        var time=summary[FrameUs]!;
        if(summary.Discontinuities>0 || s.Capture.Issues>0)
            Add(PerformanceProblem.Gaps,possible,span.Start,Frame,summary.Discontinuities,null,summary.Discontinuities+s.Capture.Issues);
        if(n>=20 && summary.OverPercent>budget.AllowedOver)
            Add(PerformanceProblem.OverBudget,fact,time.PeakIndex,FrameUs,time.Maximum,targetUs,summary.Over);
        foreach(FrameMetric metric in Enum.GetValues<FrameMetric>())
        {
            if(metric==FrameUs || summary[metric] is not {Exceeded:>0} m)continue;
            Add(metric==DrawCalls?PerformanceProblem.DrawVolume:PerformanceProblem.CounterLimit,
                fact,m.PeakIndex,metric,m.Maximum,budget.Limit(metric),m.Exceeded,FrameUs);
        }
        if(n<20 || summary.P50 is not double median)return [..output];
        if(summary.Stutters>0)
            Add(PerformanceProblem.Pacing,likely,time.PeakIndex,FrameUs,time.Maximum,Math.Max(2*median*1000,2*targetUs),summary.Stutters,WaitUs,GcAlloc);
        bool stable=summary.StdDevMs<median*.08;
        if(device.Vsync>0 && device.RefreshHz>0 && stable)
        {
            double period=1_000_000d*device.Vsync.Value/device.RefreshHz.Value;
            if(Math.Abs(median*1000-period)<=period*.05)
                Add(PerformanceProblem.VSync,likely,span.Start,FrameUs,median*1000,period,n,PresentUs,WaitUs);
        }
        if(device.Target>0 && device.Vsync==0 && stable)
        {
            double period=1_000_000d/device.Target.Value;
            if(Math.Abs(median*1000-period)<=period*.05)
                Add(PerformanceProblem.FrameCap,likely,span.Start,FrameUs,median*1000,period,n,WaitUs);
        }
        if(summary[Used] is { } usage)
        {
            double? softLimit=budget.Limit(Used)??device.RamMiB*Units.MiB*.8;
            if(usage.Maximum>=softLimit)
                Add(PerformanceProblem.MemoryPressure,possible,usage.PeakIndex,Used,usage.Maximum,softLimit,1,Reserved,Graphics,Managed);
        }

        // Fixed caps, v-sync and missing wait counters would turn frame pacing into a false compute diagnosis.
        bool clockKnown=device.Vsync==0 && device.Target<=0 && summary.Discontinuities==0 &&
            s.Capture.Issues==0 && !s.Events.Any(e=>e.Type==PerformanceEventType.Quality && e.Index<span.End);
        bool Covered(FrameMetric k)=>summary[k]?.Count>=n*.8;
        bool balance=clockKnown && device.Timing!="Unavailable" && Covered(MainUs) && Covered(GpuUs)
            && Covered(WaitUs) && Covered(PresentUs);
        double allocThreshold=budget.AllocationBytes??Math.Max(64*1024,4*(summary[GcAlloc]?.Mean??0));
        int cpu=0,gpu=0,physics=0,render=0,allocated=0,collected=0,loading=0,shaders=0;
        int cpuAt=-1,gpuAt=-1,physicsAt=-1,renderAt=-1,allocatedAt=-1,collectedAt=-1,loadingAt=-1,shaderAt=-1;
        void Mark(int i,ref int count,ref int at)
        {
            count++;
            if(at<0 || s.Raw(at,FrameUs)<s.Raw(i,FrameUs))at=i;
        }
        for(int i=span.Start;i<span.End;i++)
        {
            if((i&2047)==0)ct.ThrowIfCancellationRequested();
            long duration=s.Raw(i,FrameUs);
            if(duration<=targetUs)continue;
            long main=s.Raw(i,MainUs),graphics=s.Raw(i,GpuUs),wait=s.Raw(i,WaitUs),present=s.Raw(i,PresentUs);
            if(balance && main>0 && graphics>0 && wait>=0 && present>=0 && wait+present<duration*.12)
            {
                if(main-wait-present>=duration*.8 && graphics<duration*.7)Mark(i,ref cpu,ref cpuAt);
                if(graphics>=duration*.8 && main<duration*.7)Mark(i,ref gpu,ref gpuAt);
            }
            if(clockKnown && wait>=0 && present>=0 && wait+present<duration*.12 && s.Raw(i,RenderUs)>=duration*.8)
                Mark(i,ref render,ref renderAt);
            if(s.Raw(i,PhysicsUs)>duration*.4)Mark(i,ref physics,ref physicsAt);
            if(s.Raw(i,GcAlloc)>allocThreshold)Mark(i,ref allocated,ref allocatedAt);
            if(i>span.Start && s.Raw(i-1,Collections)>=0 && s.Raw(i,Collections)>s.Raw(i-1,Collections))Mark(i,ref collected,ref collectedAt);
            if(s.Raw(i,LoadUs)>duration*.2)Mark(i,ref loading,ref loadingAt);
            if(s.Raw(i,ShaderUs)>duration*.1)Mark(i,ref shaders,ref shaderAt);
        }
        int minimum=Math.Max(5,(int)Math.Ceiling(.2*n));
        var certainty=device.Timing=="Aligned"?likely:possible;
        if(cpu>=minimum && gpu<minimum)
            Add(PerformanceProblem.CpuBound,certainty,cpuAt,MainUs,s.Raw(cpuAt,MainUs),.8*s.Raw(cpuAt,FrameUs),cpu,GpuUs,WaitUs,PresentUs,FrameUs);
        if(gpu>=minimum && cpu<minimum)
            Add(PerformanceProblem.GpuBound,certainty,gpuAt,GpuUs,s.Raw(gpuAt,GpuUs),.8*s.Raw(gpuAt,FrameUs),gpu,MainUs,WaitUs,PresentUs,FrameUs);
        if(render>=minimum)
            Add(PerformanceProblem.RenderThread,possible,renderAt,RenderUs,s.Raw(renderAt,RenderUs),.8*s.Raw(renderAt,FrameUs),render,DrawCalls,SetPass,GpuUs);
        if(physics>0)
            Add(PerformanceProblem.Physics,possible,physicsAt,PhysicsUs,s.Raw(physicsAt,PhysicsUs),.4*s.Raw(physicsAt,FrameUs),physics,FrameUs);
        if(allocated>0)
            Add(PerformanceProblem.AllocationSpike,possible,allocatedAt,GcAlloc,s.Raw(allocatedAt,GcAlloc),allocThreshold,allocated,FrameUs,Collections);
        if(collected>0)
            Add(PerformanceProblem.Collection,possible,collectedAt,FrameUs,s.Raw(collectedAt,FrameUs),targetUs,collected,Collections,Managed,GcAlloc);
        if(loading>0)
            Add(PerformanceProblem.Loading,possible,loadingAt,LoadUs,s.Raw(loadingAt,LoadUs),.2*s.Raw(loadingAt,FrameUs),loading,FrameUs);
        if(shaders>0)
            Add(PerformanceProblem.ShaderCompilation,possible,shaderAt,ShaderUs,s.Raw(shaderAt,ShaderUs),.1*s.Raw(shaderAt,FrameUs),shaders,FrameUs);
        foreach(var type in new[]{PerformanceEventType.Shader,PerformanceEventType.Loading})
        {
            if(type==PerformanceEventType.Shader?shaders>0:loading>0)continue;
            var hits=s.Events.Where(e=>e.Type==type && e.Index>=span.Start && e.Index<span.End &&
                PerformanceStatistics.IsStutter(s.Raw(e.Index,FrameUs),median,budget)).ToArray();
            if(hits.Length>0)
            {
                var at=hits[0].Index;
                Add(type==PerformanceEventType.Shader?PerformanceProblem.ShaderCompilation:PerformanceProblem.Loading,
                    possible,at,FrameUs,s.Raw(at,FrameUs),targetUs,hits.Length);
            }
        }
        return [..output];
    }
}
