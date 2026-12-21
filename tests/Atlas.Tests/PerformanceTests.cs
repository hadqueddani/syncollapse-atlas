using Atlas.Core;
using Atlas.Engineering;
using static Atlas.Engineering.FrameMetric;
using static Atlas.Tests.EngineeringBuildTests;

namespace Atlas.Tests;

public class PerformanceTests
{
    static CancellationToken Ct=>TestContext.Current.CancellationToken;
    internal static readonly PerformanceDevice Device=new("d378eace5c904f9283778ef63c949a65","CPU","GPU","Windows",
        "D3D11","Built-in","Medium",1920,1080,8192,60,0,-1,"Signal Harbor",Timing:"Aligned");
    internal static CaptureHeader Header=>new("atlas.performance",1,"header",Units.Now,"Windows","DevelopmentPlayer",
        "6000.3.8f1","Harbor","Development",Device:Device);
    internal static FramePacket Packet(int start,int count,Func<int,long> duration,Action<int,long[],int>? set=null)
    {
        var data=new long[FramePacket.Stride*count];
        Array.Fill(data,-1);
        for(int n=0;n<count;n++)
        {
            int index=n*FramePacket.Stride;
            data[index]=start+n+1;
            data[index+1]=duration(start+n);
            set?.Invoke(start+n,data,index);
        }
        return new("frames",start,data);
    }
    internal static FrameSeries Series(int n,Func<int,long> duration,Action<int,long[],int>? set=null,PerformanceDevice? device=null)
    {
        var frame=new FrameSeries(new Capture(1,1,Header with {Device=device??Device},n,0,""));
        for(int start=0;start<n;start+=200)frame.Add(Packet(start,Math.Min(n-start,200),duration,set));
        return frame;
    }
    static FrameSummary Measure(FrameSeries s,FrameBudget? b=null)=>PerformanceStatistics.Measure(s,FrameSpan.All(s),b??new(),Ct);

    [Fact]
    public void FrameTimesAreNotAnArithmeticAverageOfInstantaneousFps()
    {
        var s=Series(100,i=>i<50?10000:30000);
        var m=Measure(s);
        Assert.Equal(50,m.AverageFps);
        Assert.Equal(100,m.MaximumFps);
        Assert.Equal(1000/30d,m.MinimumFps);
        Assert.Equal(10,m.StdDevMs);
        Assert.Equal(10,m.P50);
        Assert.Equal(30,m.P99);
        Assert.Equal(50,m.Over);
        Assert.Equal(50,m.OverPercent);
        Assert.Equal(2,s.Seconds,6);
        Assert.Equal(50,s.AtSecond(.5));
        Assert.Null(m.P999);
        Assert.Null(m.Low1);
        Assert.Null(m.Low01);
        Assert.Null(m[GpuUs]);
        var one=PerformanceStatistics.Measure(s,new(7,8),new(),Ct);
        Assert.Equal(100,one.CurrentFps);
        Assert.Null(one.AverageFps);
        Assert.Null(one.P50);
        Assert.Null(one.MeanMs);
        Assert.Throws<EngineeringException>(()=>new FrameBudget(0).Validate());
        Assert.Throws<EngineeringException>(()=>new FrameBudget(GpuMs:double.NaN).Validate());
        Assert.Throws<EngineeringException>(()=>PerformanceStatistics.Measure(s,new(-1,1),new(),Ct));
    }

    [Fact]
    public void LongSessionKeepsSlowestTailsAndExtremaInEveryDecimatedBucket()
    {
        var s=Series(100000,i=>i==95123?110000:i%1000==0?40000:i%100==0?20000:10000);
        var m=Measure(s);
        Assert.Equal(10,m.P90);
        Assert.Equal(10,m.P95);
        Assert.Equal(20,m.P99);
        Assert.Equal(40,m.P999);
        Assert.Equal(1000d/(110+100*40+899*20)*1000,m.Low1!.Value,8);
        Assert.Equal(1000d/(110+99*40)*100,m.Low01!.Value,8);
        Assert.Equal(101,m.Stutters);
        Assert.Equal(95123,m.Peaks[0]);
        Assert.Equal(256,m.Peaks.Length);
        var plotted=PerformanceStatistics.EnvelopeFor(s,FrameSpan.All(s),FrameUs,203,Ct);
        Assert.Equal(203,plotted.Length);
        Assert.Equal(95123,plotted.MaxBy(b=>b.High).HighIndex);
        Assert.All(PerformanceStatistics.EnvelopeFor(s,FrameSpan.All(s),GpuUs,31,Ct),b=>Assert.False(b.Available));
        using var stop=new CancellationTokenSource();
        stop.Cancel();
        Assert.Throws<OperationCanceledException>(()=>PerformanceStatistics.Measure(s,FrameSpan.All(s),new(),stop.Token));
    }

    [Fact]
    public void LimitingFactorsRequireCountersAndKnownClockConditions()
    {
        static void Slow(int i,long[] d,int j)
        {
            d[j+(int)MainUs]=24000;
            d[j+(int)GpuUs]=9000;
            d[j+(int)WaitUs]=d[j+(int)PresentUs]=0;
            d[j+(int)PhysicsUs]=12000;
            d[j+(int)GcAlloc]=i==9?Units.MiB:0;
            d[j+(int)DrawCalls]=2500;
            d[j+(int)ShaderUs]=i==15?4600:0;
        }
        var budget=new FrameBudget(DrawCalls:2000);
        PerformanceProblem[] Findings(FrameSeries s)=>Bottlenecks.Analyze(s,Measure(s,budget),budget,Ct).Select(x=>x.Problem).ToArray();
        var slow=Findings(Series(100,_=>25000,Slow));
        Assert.Contains(PerformanceProblem.CpuBound,slow);
        Assert.Contains(PerformanceProblem.ShaderCompilation,slow);
        Assert.Contains(PerformanceProblem.AllocationSpike,slow);
        Assert.Contains(PerformanceProblem.DrawVolume,slow);
        Assert.DoesNotContain(PerformanceProblem.GpuBound,slow);
        Assert.DoesNotContain(PerformanceProblem.CpuBound,Findings(Series(100,_=>25000,(i,d,j)=>{Slow(i,d,j);d[j+(int)WaitUs]=-1;})));
        Assert.DoesNotContain(PerformanceProblem.CpuBound,Findings(Series(100,_=>25000,(i,d,j)=>{Slow(i,d,j);d[j+(int)PresentUs]=16000;})));
        Assert.Contains(PerformanceProblem.GpuBound,Findings(Series(100,_=>25000,(i,d,j)=>
        { Slow(i,d,j);d[j+(int)GpuUs]=24000;d[j+(int)MainUs]=10000; })));
        var cap=Findings(Series(100,_=>25000,Slow,Device with {Target=40}));
        Assert.DoesNotContain(PerformanceProblem.CpuBound,cap);
        Assert.Contains(PerformanceProblem.FrameCap,cap);
        var sync=Findings(Series(100,_=>25000,Slow,Device with {Vsync=1,RefreshHz=40}));
        Assert.Contains(PerformanceProblem.VSync,sync);
        Assert.DoesNotContain(PerformanceProblem.CpuBound,sync);
        Assert.DoesNotContain(PerformanceProblem.CpuBound,Findings(Series(100,_=>25000,Slow,Device with {Target=null})));
        Assert.DoesNotContain(PerformanceProblem.ShaderCompilation,Findings(Series(100,_=>100000)));
    }

    [Fact]
    public void IntervalsHardwareAndQualityAffectInterpretationOfDeltas()
    {
        var s=Series(500,i=>i<250?20000:24000);
        var a=PerformanceStatistics.Measure(s,new(0,250),new(),Ct);
        var b=PerformanceStatistics.Measure(s,new(250,500),new(),Ct);
        var direct=PerformanceComparison.Compare(s,a,s,b);
        Assert.True(direct.Regression);
        Assert.Equal(4,direct.P95);
        Assert.True(PerformanceComparison.Compare(s,b,s,a).Improvement);
        var changed=Series(250,_=>24000,device:Device with {Gpu="another",Quality="Ultra"});
        var diff=PerformanceComparison.Compare(s,a,changed,Measure(changed));
        Assert.False(diff.Regression);
        Assert.Contains("hardware",diff.Differences);
        Assert.Contains("quality",diff.Differences);
    }

    [Theory]
    [InlineData("Editor")]
    [InlineData("DevelopmentPlayer")]
    public async Task InstrumentationCostRemainsAnIndependentMeasuredChannel(string source)
    {
        using var lab=new Lab();
        var service=new PerformanceSessions(lab.Store);
        var saved=await service.ImportAsync(lab.Project,Path.Combine(SampleTests.Sample,"Atlas Reports",
            $"MarkerRun.{source}.performance.json"),Ct);
        var data=await service.LoadAsync(saved,Ct);
        var observed=PerformanceStatistics.Measure(data,FrameSpan.All(data),new(),Ct);
        var timings=Enumerable.Range(0,data.Count).Select(i=>data[i,SampleUs]!.Value).ToArray();
        var cost=observed[SampleUs]!;
        Assert.False(saved.Header.Synthetic);
        Assert.Equal(data.Count,cost.Count);
        Assert.True(cost.Maximum>0);
        Assert.Equal(timings.Min(),cost.Minimum);
        Assert.Equal(timings.Max(),cost.Maximum);
        Assert.Equal(timings.Average(),cost.Mean,8);
        // Keep the player's observed wall time including any instrumentation overhead.
        Assert.Equal(data.Seconds*1000/data.Count,observed.MeanMs!.Value,8);
        var control=Series(2000,_=>16000);
        var probe=Series(2000,_=>16000,(_,v,j)=>v[j+(int)SampleUs]=120);
        var a=PerformanceStatistics.Measure(control,FrameSpan.All(control),new(),Ct);
        var b=PerformanceStatistics.Measure(probe,FrameSpan.All(probe),new(),Ct);
        Assert.Null(a[SampleUs]);
        Assert.Equal(120,b[SampleUs]!.Mean);
        Assert.Equal(a.AverageFps,b.AverageFps);
        Assert.Equal(a.Low1,b.Low1);
    }

    [Fact]
    public async Task ImportsAreAtomicMissingValuesAreDistinctAndCorruptPacketsAreRejected()
    {
        using var lab=new Lab();
        var api=new PerformanceSessions(lab.Store);
        var packet=Packet(0,70,_=>12000,(i,d,j)=>d[j+(int)Used]=i*200);
        var h=Header;
        var path=lab.F.Put("Perf.json",Json(h,packet,new PerformanceEvent("event",20,PerformanceEventType.Scene,"Station")));
        var saved=await api.ImportAsync(lab.Project,path,Ct);
        Assert.Equal(saved.Id,(await api.ImportAsync(lab.Project,path,Ct)).Id);
        var s=await api.LoadAsync(saved,Ct);
        Assert.Equal("Signal Harbor",s.SceneAt(19));
        Assert.Equal("Station",s.SceneAt(20));
        Assert.Equal(0,s[0,Used]);
        Assert.Null(s[0,GpuUs]);
        Assert.Equal(13800,Measure(s).MemoryGrowth);
        string[] invalid=[
            Json(h,packet)[..^12],Json(h,packet,packet),Json(h,Packet(2,1,_=>10000)),
            Json(h,Packet(0,1,_=>0)),Json(h,new FramePacket("frames",0,[1,2])),
            Json(h,packet,new PerformanceEvent("event",7,PerformanceEventType.Asset,"Bad",Path:"Assets/../../user")),
            Json(h,Packet(0,257,_=>1)),Json(h,Packet(0,2,_=>300,(i,d,j)=>d[j]=4)),
            Json(h with {Device=Device with {Id="1"}},packet),Json(h,new{kind="frames",first=0,data=(object?)null}),
            Json(h with {Device=null},packet)
        ];
        foreach(string row in invalid)
        {
            string file=lab.F.Put("Bad.json",row);
            await Assert.ThrowsAnyAsync<IOException>(()=>api.ImportAsync(lab.Project,file,Ct));
        }
        Assert.Single(lab.Store.History(lab.Project.Id,EvidenceKind.Performance));
    }

    sealed class TestClock : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow()=>Now;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FinalPublicationWinsOverAbandonedRecordingAfterPause(bool footerAlreadyRead)
    {
        using var lab=new Lab();
        var clock=new TestClock();
        var stream=new UnityTelemetry(lab.Project.Root,clock);
        string abandoned=lab.F.Put("performance-"+new string('a',32)+".live","[\n");
        File.SetLastWriteTimeUtc(abandoned,DateTime.UtcNow.AddDays(-1));
        string path=lab.F.Put("performance-"+Device.Id+".live","[\n"+Exchange.Pack(Header)+"\n,"+
            Exchange.Pack(Packet(0,3,_=>12000))+"\n");
        Assert.Equal(3,stream.Read(Ct).Received);
        File.AppendAllText(path,","+Exchange.Pack(new EndRecord("complete",1))+"\n]\n");
        if(footerAlreadyRead)Assert.Equal(ConnectionState.Receiving,stream.Read(Ct).State);
        File.Move(path,Path.ChangeExtension(path,"json"));
        if(!footerAlreadyRead)clock.Now=clock.Now.AddSeconds(6);
        var final=stream.Read(Ct);
        Assert.Equal(ConnectionState.Finalized,final.State);
        Assert.Equal(Device.Id,final.Session);
        Assert.Equal(3,final.Received);
    }

    [Fact]
    public void DisconnectionCannotSwitchToOlderAbandonedStreamButCanFollowNewProducer()
    {
        using var lab=new Lab();
        var clock=new TestClock();
        var stream=new UnityTelemetry(lab.Project.Root,clock);
        var start=DateTime.UtcNow.AddMinutes(-10);
        string first=lab.F.Put("performance-"+Device.Id+".live","[\n"+Exchange.Pack(Header)+"\n");
        File.SetLastWriteTimeUtc(first,start);
        string abandoned=lab.F.Put("performance-"+new string('a',32)+".live","[\n");
        File.SetLastWriteTimeUtc(abandoned,start.AddHours(-1));
        Assert.Equal(Device.Id,stream.Read(Ct).Session);
        File.Move(first,first+".lost");
        clock.Now=clock.Now.AddSeconds(8);
        var waiting=stream.Read(Ct);
        Assert.Equal(ConnectionState.Disconnected,waiting.State);
        Assert.Equal(Device.Id,waiting.Session);
        string next=new string('b',32);
        var header=Header with {Device=Device with {Id=next}};
        lab.F.Put("performance-"+next+".live","[\n"+Exchange.Pack(header)+"\n");
        var reconnected=stream.Read(Ct);
        Assert.Equal(ConnectionState.Receiving,reconnected.State);
        Assert.Equal(next,reconnected.Session);
    }

    [Fact]
    public void TailSurvivesTornLinesDisconnectAndReconnectWithBoundedHistory()
    {
        using var lab=new Lab();
        var clock=new TestClock();
        var stream=new UnityTelemetry(lab.Project.Root,clock);
        Assert.Equal(ConnectionState.Waiting,stream.Read(Ct).State);
        string path=lab.F.Put("performance-"+Device.Id+".live","[\n"+Exchange.Pack(Header)+"\n,");
        var first=stream.Read(Ct);
        Assert.Equal(ConnectionState.Receiving,first.State);
        Assert.Null(first.Latest);
        for(int i=0;i<12;i++)
            File.AppendAllText(path,Exchange.Pack(Packet(i*200,200,n=>1000+n))+"\n,");
        var next=stream.Read(Ct);
        Assert.Equal(2400,next.Received);
        Assert.Equal(2048,next.Durations.Length);
        clock.Now=clock.Now.AddSeconds(5);
        Assert.Equal(ConnectionState.Disconnected,stream.Read(Ct).State);
        string moved=path+".paused";
        File.Move(path,moved);
        Assert.Equal(ConnectionState.Disconnected,stream.Read(Ct).State);
        File.Move(moved,path);
        File.AppendAllText(path,Exchange.Pack(Packet(2400,1,_=>3333))+"\n");
        Assert.Equal(2401,stream.Read(Ct).Received);
        File.AppendAllText(path,","+Exchange.Pack(new EndRecord("complete",13))+"\n]\n");
        File.Move(path,Path.ChangeExtension(path,"json"));
        var result=stream.Read(Ct);
        Assert.Equal(ConnectionState.Finalized,result.State);
        Assert.Equal(3333,result.Latest![(int)FrameUs]);
        Assert.True(File.Exists(result.CompletedPath));
        using var stop=new CancellationTokenSource();
        stop.Cancel();
        Assert.Throws<OperationCanceledException>(()=>stream.Read(stop.Token));
    }
}
