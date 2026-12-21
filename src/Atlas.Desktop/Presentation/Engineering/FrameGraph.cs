using Atlas.Engineering;
using static Atlas.Engineering.FrameMetric;

namespace Atlas.Desktop;

public enum FrameGesture { Focus,Zoom,Scroll,Select,Reset,Step,Extend }
public sealed record FrameRequest(FrameGesture Gesture,int Anchor=0,double Amount=0);
public sealed record FrameTrace(FrameMetric Counter,bool Rate,string Title,Envelope[] Data)
{
    public double Scale(long n)=>Rate?1_000_000d/n:n;
}
public sealed record FrameGraph(FrameSeries Series,FrameSpan Span,FrameTrace[] Traces,int[] Markers,int[] Scenes,
    int[] Peaks,EngineeringLanguage Language,FrameBudget Budget)
{
    public static readonly (FrameMetric Metric,bool Fps)[] Channels=[(FrameUs,false),(FrameUs,true),
        (CpuUs,false),(GpuUs,false),(Used,false),(GcAlloc,false),(DrawCalls,false)];
    public static string[] Titles(EngineeringLanguage l)=>[l.T("Frame","Fotograma"),"FPS","CPU","GPU",
        l.T("Memory","Memoria"),"GC",l.T("Draw calls","Dibujo")];
    public static FrameGraph Make(FrameSeries series,FrameSpan span,int mask,EngineeringLanguage l,FrameBudget budget,
        int[] peaks,CancellationToken ct)
    {
        Dictionary<FrameMetric,Envelope[]> cache=[];
        var names=Titles(l);
        List<FrameTrace> traces=[];
        for(int i=0;i<Channels.Length;i++)
        {
            if((mask&(1<<i))==0)continue;
            var (k,fps)=Channels[i];
            if(!cache.TryGetValue(k,out var values))
                cache[k]=values=PerformanceStatistics.EnvelopeFor(series,span,k,1600,ct);
            traces.Add(new(k,fps,names[i],values));
        }
        var events=series.Events.Where(e=>e.Index>=span.Start && e.Index<span.End).ToArray();
        return new(series,span,[..traces],events.Where(e=>e.Type is PerformanceEventType.Marker or
                PerformanceEventType.Loading or PerformanceEventType.Shader or PerformanceEventType.Quality)
                .Select(e=>e.Index).Distinct().Take(512).ToArray(),
            events.Where(e=>e.Type==PerformanceEventType.Scene).Select(e=>e.Index).Distinct().Take(512).ToArray(),
            peaks.Where(i=>i>=span.Start && i<span.End).Take(64).ToArray(),l,budget);
    }
}
