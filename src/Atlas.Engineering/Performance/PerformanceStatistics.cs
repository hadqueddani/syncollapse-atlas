using Atlas.Core;

namespace Atlas.Engineering;

public sealed record FrameBudget(double Target=60,double? CpuMs=null,double? GpuMs=null,
    double? MemoryMiB=null,long? AllocationBytes=null,long? DrawCalls=null,long? Triangles=null,double AllowedOver=5)
{
    public static IReadOnlyList<int> Rates {get;}=[30,60,90,120,144,165,240];
    public double Milliseconds=>1000/Target;
    public void Validate()
    {
        Guard.Require(Target is >=1 and <=1000 && AllowedOver is >=0 and <=100 &&
            CpuMs is null or >0 and <=60000 && GpuMs is null or >0 and <=60000 &&
            MemoryMiB is null or >0 and <=1_000_000_000 && AllocationBytes is null or >=0 and <=1L<<50 &&
            DrawCalls is null or >0 and <=1L<<40 && Triangles is null or >0 and <=1L<<40,"budget");
    }
    public double? Limit(FrameMetric metric)=>metric switch
    {
        FrameMetric.FrameUs=>Milliseconds*1000,
        FrameMetric.CpuUs=>CpuMs*1000,
        FrameMetric.GpuUs=>GpuMs*1000,
        FrameMetric.Used=>MemoryMiB*Units.MiB,
        FrameMetric.GcAlloc=>AllocationBytes,
        FrameMetric.DrawCalls=>DrawCalls,
        FrameMetric.Triangles=>Triangles,
        _=>null
    };
}

public readonly record struct FrameSpan(int Start,int End)
{
    public int Count=>End-Start;
    public static FrameSpan All(FrameSeries source)=>new(0,source.Count);
    public void Check(FrameSeries source)=>Guard.Require(Start>=0 && Start<End && End<=source.Count,"timeline");
}

public sealed record MetricSummary(int Count,long Minimum,long Maximum,double Mean,long First,long Last,int PeakIndex,int Exceeded);
public sealed record FrameSummary(FrameSpan Span,double Seconds,double CurrentFps,double? AverageFps,double? MinimumFps,
    double? MaximumFps,double? Low1,double? Low01,double? MeanMs,double? StdDevMs,double? P50,double? P90,
    double? P95,double? P99,double? P999,int Over,int Stutters,int Discontinuities,int[] Peaks,MetricSummary?[] Metrics)
{
    public MetricSummary? this[FrameMetric counter]=>Metrics[(int)counter];
    public double OverPercent=>100d*Over/Span.Count;
    public long? MemoryGrowth=>this[FrameMetric.Used] is {} m && m.Count>1?m.Last-m.First:null;
}

public readonly record struct Envelope(int Start,int End,int LowIndex,int HighIndex,long Low,long High)
{
    public bool Available=>LowIndex>=0;
}

public static class PerformanceStatistics
{
    struct Accumulator
    {
        int count,peak,exceeded;
        long first,last,min,max;
        double total;
        internal void Push(long sample,int i,double? limit)
        {
            if(sample<0)return;
            if(count==0) first=min=sample;
            if(count==0 || sample>max){ peak=i; max=sample; }
            if(sample<min)min=sample;
            last=sample;
            total+=sample;
            count++;
            if(sample>limit)exceeded++;
        }
        internal readonly MetricSummary? Finish()=>count==0?null:new(count,min,max,total/count,first,last,peak,exceeded);
    }

    // Blocks include both extrema in original temporal order. An empty bucket leaves a visible gap.
    public static Envelope[] EnvelopeFor(FrameSeries source,FrameSpan span,FrameMetric metric,int pixels,CancellationToken ct=default)
    {
        span.Check(source);
        int bins=Math.Clamp(pixels,1,Math.Min(span.Count,16384));
        var result=new Envelope[bins];
        for(int k=0;k<bins;k++)
        {
            ct.ThrowIfCancellationRequested();
            int from=span.Start+(int)((long)k*span.Count/bins),to=span.Start+(int)((k+1L)*span.Count/bins);
            int lo=-1,hi=-1;
            long low=long.MaxValue,high=-1;
            for(int i=from;i<to;i++)
            {
                long n=source.Raw(i,metric);
                if(n<0)continue;
                if(n>high){hi=i;high=n;}
                if(n<low){lo=i;low=n;}
            }
            result[k]=new(from,to,lo,hi,low,high);
        }
        return result;
    }

    public static bool IsStutter(long micros,double medianMs,FrameBudget budget)=>
        micros>Math.Max(2*budget.Milliseconds,2*medianMs)*1000;

    public static FrameSummary Measure(FrameSeries source,FrameSpan span,FrameBudget budget,CancellationToken ct=default)
    {
        ct.ThrowIfCancellationRequested();
        span.Check(source);
        budget.Validate();
        int n=span.Count;
        var times=new long[n];
        int gaps=0;
        var counters=new Accumulator[FramePacket.Stride];
        var limits=Enumerable.Range(0,counters.Length).Select(i=>budget.Limit((FrameMetric)i)).ToArray();
        long totalUs=0;
        double mean=0, squares=0;
        for(int i=span.Start;i<span.End;i++)
        {
            if((i&1023)==0)ct.ThrowIfCancellationRequested();
            if(i>span.Start && source.Raw(i,FrameMetric.Frame)!=source.Raw(i-1,FrameMetric.Frame)+1)gaps++;
            long value=times[i-span.Start]=source.Raw(i,FrameMetric.FrameUs);
            totalUs+=value;
            double delta=value-mean;
            mean+=delta/(i-span.Start+1);
            squares+=delta*(value-mean);
            for(int j=0;j<counters.Length;j++)counters[j].Push(source.Raw(i,(FrameMetric)j),i,limits[j]);
        }
        Array.Sort(times);
        ct.ThrowIfCancellationRequested();
        // Nearest rank. Each reported tail has at least one observation beyond its boundary.
        double? P(int permille)=>n<20 || n*(1000L-permille)<1000?null:
            times[(int)((permille*(long)n+999)/1000)-1]/1000d;
        double? Low(int divisor)
        {
            if(n<divisor*5)return null;
            int k=(n+divisor-1)/divisor;
            double sum=0;
            for(int i=n-k;i<n;i++)sum+=times[i];
            return k*1_000_000d/sum;
        }
        PriorityQueue<int,long> peaks=new();
        int stutters=0;
        double? median=P(500);
        for(int i=span.Start;i<span.End;i++)
        {
            if((i&4095)==0)ct.ThrowIfCancellationRequested();
            long duration=source.Raw(i,FrameMetric.FrameUs);
            if(median.HasValue && IsStutter(duration,median.Value,budget))stutters++;
            if(duration<=limits[1])continue;
            if(peaks.Count<256)peaks.Enqueue(i,duration);
            else peaks.EnqueueDequeue(i,duration);
        }
        var metrics=counters.Select(m=>m.Finish()).ToArray();
        return new(span,totalUs/1_000_000d,
            1_000_000d/source.Raw(span.End-1,FrameMetric.FrameUs),
            n>=20?n*1_000_000d/totalUs:null,n>=20?1_000_000d/times[^1]:null,n>=20?1_000_000d/times[0]:null,
            Low(100),Low(1000),n>=20?totalUs/(n*1000d):null,n>=20?Math.Sqrt(Math.Max(0,squares/n))/1000:null,
            median,P(900),P(950),P(990),P(999),metrics[1]!.Exceeded,stutters,gaps,
            peaks.UnorderedItems.OrderByDescending(x=>x.Priority).ThenBy(x=>x.Element).Select(x=>x.Element).ToArray(),metrics);
    }
}

public sealed record PerformanceComparison(long BaseId,long CurrentId,FrameSummary Baseline,FrameSummary Current,string[] Differences)
{
    public double? Fps=>Current.AverageFps-Baseline.AverageFps;
    public double? MeanMs=>Current.MeanMs-Baseline.MeanMs;
    public double? P50=>Current.P50-Baseline.P50;
    public double? P90=>Current.P90-Baseline.P90;
    public double? P95=>Current.P95-Baseline.P95;
    public double? P99=>Current.P99-Baseline.P99;
    public double? P999=>Current.P999-Baseline.P999;
    public long? PeakMemory=>Current[FrameMetric.Used]?.Maximum-Baseline[FrameMetric.Used]?.Maximum;
    public double? GcAlloc=>Current[FrameMetric.GcAlloc]?.Mean-Baseline[FrameMetric.GcAlloc]?.Mean;
    public bool Comparable=>Differences.Length==0;
    public bool Regression=>Comparable && (MeanMs>Baseline.MeanMs*.05 || P95>Baseline.P95*.1);
    public bool Improvement=>Comparable && !Regression && MeanMs< -Baseline.MeanMs*.05 && P95<=Baseline.P95*.05;

    public static PerformanceComparison Compare(FrameSeries baseline,FrameSummary a,FrameSeries current,FrameSummary b)
    {
        Guard.Require(baseline.Capture.Project==current.Capture.Project,"projectMismatch");
        a.Span.Check(baseline);
        b.Span.Check(current);
        var x=baseline.Device; var y=current.Device;
        var p=baseline.Capture.Header; var q=current.Capture.Header;
        List<string> changes=[];
        if(p.Synthetic || q.Synthetic)changes.Add("synthetic");
        if(p.Origin!=q.Origin || p.Configuration!=q.Configuration)changes.Add("origin");
        if(p.Unity!=q.Unity)changes.Add("unity");
        if(p.Platform!=q.Platform || x.System!=y.System)changes.Add("platform");
        if((x.Cpu,x.Gpu,x.RamMiB,x.GpuMiB)!=(y.Cpu,y.Gpu,y.RamMiB,y.GpuMiB))changes.Add("hardware");
        if((x.Width,x.Height,x.RefreshHz)!=(y.Width,y.Height,y.RefreshHz))changes.Add("display");
        if((x.Api,x.Pipeline,x.Quality)!=(y.Api,y.Pipeline,y.Quality))changes.Add("quality");
        if((x.Vsync,x.Target,x.Timing,x.CustomMarker)!=(y.Vsync,y.Target,y.Timing,y.CustomMarker))changes.Add("limits");
        if(x.Cpu.Length==0 || x.Gpu.Length==0 || x.Vsync==null || x.Target==null || x.Width==0 || x.Height==0)changes.Add("unknown");
        if(baseline.Capture.Issues>0 || current.Capture.Issues>0 || a.Discontinuities+b.Discontinuities>0)changes.Add("gaps");
        if(a.Span.Count<20 || b.Span.Count<20 || Math.Abs(a.Seconds-b.Seconds)>Math.Max(a.Seconds,b.Seconds)*.25)changes.Add("duration");
        static IEnumerable<string> Scenes(FrameSeries s,FrameSpan range)=>
            s.Events.Where(e=>e.Type==PerformanceEventType.Scene && e.Index>range.Start && e.Index<range.End)
                .Select(e=>e.Detail).Prepend(s.SceneAt(range.Start));
        if(!Scenes(baseline,a.Span).SequenceEqual(Scenes(current,b.Span)))changes.Add("scenes");
        if(baseline.Events.Any(e=>e.Type==PerformanceEventType.Quality && e.Index<a.Span.End) ||
            current.Events.Any(e=>e.Type==PerformanceEventType.Quality && e.Index<b.Span.End))changes.Add("transition");
        return new(baseline.Capture.Id,current.Capture.Id,a,b,[..changes]);
    }
}
