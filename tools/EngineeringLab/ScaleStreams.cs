using System.Diagnostics;
using System.Text.Json;
using Atlas.Core;
using Atlas.Engineering;
using Atlas.Infrastructure;
using Atlas.Storage;
using Atlas.Unity;
using static Atlas.Engineering.FrameMetric;

internal static partial class AdvancedVerification
{
    static async Task<object> LongSession(int count)
    {
        if(count is <10000 or >FramePacket.MaxFrames)throw new ArgumentOutOfRangeException(nameof(count));
        var interval=new Stopwatch();
        string file=Path.Combine(output,"synthetic.performance.json");
        var device=new PerformanceDevice(Key(0),"Fixture","Fixture","Windows","Synthetic","Test","Test",1920,1080,
            Vsync:0,Target:-1,Scene:"East",Timing:"Aligned");
        var header=new CaptureHeader("atlas.performance",1,"header",Units.Now,"Windows","DevelopmentPlayer",
            "6000.3.8f1","Synthetic lab","Development",Synthetic:true,Device:device);
        var format=new JsonSerializerOptions{PropertyNamingPolicy=JsonNamingPolicy.CamelCase,
            Converters={new System.Text.Json.Serialization.JsonStringEnumConverter(null,false)}};
        int packets=0,events=0;
        long time=0;
        interval.Start();
        using(var dest=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None))
        using(var json=new Utf8JsonWriter(dest))
        {
            json.WriteStartArray();
            JsonSerializer.Serialize(json,header,format);
            for(int start=0;start<count;start+=FramePacket.MaxBatch)
            {
                Ct.ThrowIfCancellationRequested();
                if(start%1024==0)
                {
                    var scene=(start/1024)%2==0?"East":"West";
                    JsonSerializer.Serialize(json,new PerformanceEvent("event",start,PerformanceEventType.Scene,scene,scene),format);
                    events++;
                }
                int n=Math.Min(count-start,FramePacket.MaxBatch);
                var data=new long[n*FramePacket.Stride];
                Array.Fill(data,-1);
                for(int i=0;i<n;i++)
                {
                    int frame=start+i,offset=i*FramePacket.Stride;
                    data[offset]=frame+1;
                    int duration=frame==count-1?210000:frame%1000==0?52000:frame%100==0?24000:16000;
                    data[offset+(int)FrameUs]=duration;
                    time+=duration;
                    data[offset+(int)MainUs]=duration-2000;
                    data[offset+(int)RenderUs]=6000;
                    data[offset+(int)DrawCalls]=400+frame%200;
                    data[offset+(int)Triangles]=2_000_000;
                    data[offset+(int)Used]=(1750+frame%50)*Units.MiB;
                    data[offset+(int)Collections]=frame/1000;
                    data[offset+(int)GcAlloc]=frame%1000==0?Units.MiB:0;
                    data[offset+(int)WaitUs]=0;
                }
                JsonSerializer.Serialize(json,new FramePacket("frames",start,data),format);
                packets++;
            }
            JsonSerializer.Serialize(json,new {kind="complete",count=packets+events},format);
            json.WriteEndArray();
        }
        double seedMs=interval.Elapsed.TotalMilliseconds;
        var state=new LocalState(Directory.CreateDirectory(Path.Combine(output,"Data")).FullName);
        var api=new PerformanceSessions(new EngineeringStore(state));
        var project=new Project(1,new(output,"6000.3.8f1","Test",false,Units.Now,true,true,true));
        var monitor=new Counter();
        interval.Restart();
        var capture=await api.ImportAsync(project,file,Ct,monitor);
        double importMs=interval.Elapsed.TotalMilliseconds;
        interval.Restart();
        var source=await api.LoadAsync(capture,Ct);
        double loadMs=interval.Elapsed.TotalMilliseconds;
        var span=FrameSpan.All(source);
        var budget=new FrameBudget();
        interval.Restart();
        var summary=PerformanceStatistics.Measure(source,span,budget,Ct);
        var findings=Bottlenecks.Analyze(source,summary,budget,Ct);
        double analysisMs=interval.Elapsed.TotalMilliseconds;
        interval.Restart();
        var plot=PerformanceStatistics.EnvelopeFor(source,span,FrameUs,1920,Ct);
        double plotMs=interval.Elapsed.TotalMilliseconds;
        if(!source.Capture.Header.Synthetic || source.Count!=count || source.Events.Count!=events ||
           source.Seconds!=time/1_000_000d || summary.Stutters!=(count+999)/1000+1 ||
           summary[GpuUs]!=null || plot.MaxBy(x=>x.High).HighIndex!=count-1 || summary.Peaks[0]!=count-1 ||
           source.SceneAt(1024)!="West" || summary.Low01==null)throw new InvalidDataException("Frame evidence mismatch.");
        return new {count,events,packets,bytes=new FileInfo(file).Length,source.Seconds,seedMs,importMs,loadMs,analysisMs,plotMs,
            summary.P99,summary.Low1,summary.Low01,summary.Stutters,peak=summary.Peaks[0],bins=plot.Length,
            insights=findings.Count(),monitor.Samples};
    }

    static Task<object> Bursts(int count)=>Task.Run<object>(()=>
    {
        if(count is <1024 or >3_000_000)throw new ArgumentOutOfRangeException(nameof(count));
        var inbox=new AutomationInbox();
        const AutomationEvent change=AutomationEvent.FileChanged;
        var rule=new AutomationRule(Key(17),"Review large texture",change,
            new(RuleFact.All,Children:[new(RuleFact.Extension,Value:"png"),new(RuleFact.SizeMiB,TestOp.AtLeast,"3")]),
            [new(AutoAction.Review)],Enabled:true,CooldownSeconds:0);
        var book=new RuleBook(new(Batch:64),[new(rule)]);
        long now=Units.Now;
        int total=0,matched=0,batches=0,added=0;
        var latencies=new List<double>();
        for(int index=0;index<count;index+=8000)
        {
            Ct.ThrowIfCancellationRequested();
            int size=Math.Min(count-index,8000);
            for(int j=0;j<size;j++)
            {
                int id=index+j;
                string path=$"Assets/地平線/Texture{id}."+(id%2==0?"png":"wav");
                inbox.Add(change,new(path,Bytes:1),now);
                inbox.Add(change,new(path,Bytes:Units.MiB),now+1);
                inbox.Add(change,new(path,Bytes:(id%4==0?4:2)*Units.MiB),now+2);
                added+=3;
            }
            now+=TimeSpan.TicksPerSecond*2;
            while(inbox.Count>0)
            {
                long tick=Stopwatch.GetTimestamp();
                var signals=inbox.Take(1,now,book.Policy);
                if(signals.Length==0)throw new InvalidDataException("Event queue stalled.");
                foreach(var signal in signals)
                {
                    var plan=RulePlanner.Plan(book,signal,now,false,Ct).Single();
                    if(plan.Block!="" || plan.Actions.Any(a=>a.Problem!="") ||
                        plan.Decisions.Any(d=>d.Result==Decision.Unknown))throw new InvalidDataException("Unexpected rule block.");
                    matched+=plan.Actions.Sum(a=>a.Paths.Length);
                    total+=plan.Decisions.Length;
                    batches++;
                }
                latencies.Add(Stopwatch.GetElapsedTime(tick).TotalMilliseconds);
            }
        }
        if(total!=count || matched!=(count+3)/4)throw new InvalidDataException($"Unexpected event totals {total} {matched}");
        for(int i=0;i<AutomationInbox.Limit+100;i++)inbox.Add(change,new($"Assets/{i}.txt"),now);
        int dropped=inbox.Overflow;
        var overflow=inbox.Take(1,now+TimeSpan.TicksPerSecond*2,book.Policy,1).Single();
        if(dropped!=100 || overflow.Block!="eventOverflow" || RulePlanner.Plan(book,overflow,now,false,Ct).Single().Block!="eventOverflow")
            throw new InvalidDataException("Unreported overflow.");
        latencies.Sort();
        return new {added,total,batches,matched,overloadInjected=AutomationInbox.Limit+100,dropped,overflow.Block,
            perEightBatchesP95Ms=latencies[(int)Math.Ceiling(latencies.Count*.95)-1],maxMs=latencies[^1]};
    },Ct);
}
