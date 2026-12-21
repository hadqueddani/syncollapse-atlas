using System.Text.Json;
using Atlas.Core;

namespace Atlas.Engineering;

// Stable v1 wire order. Times are integer microseconds. A negative one means unavailable.
// Frame and FrameUs refer to the previous completed frame. Timing manager samples can lag.
public enum FrameMetric
{
    Frame, FrameUs, MainUs, RenderUs, ScriptsUs, PhysicsUs, AnimationUs, UiUs, CustomUs, WaitUs,
    CpuUs, GpuUs, DrawCalls, Batches, SetPass, Triangles, Vertices, TargetChanges, Shadows, RenderOps,
    Used, Reserved, Managed, Native, GcAlloc, Collections, Graphics, LoadUs, ShaderUs, PresentUs, SampleUs
}

public sealed record PerformanceDevice(
    string Id, string Cpu, string Gpu, string System, string Api, string Pipeline, string Quality,
    int Width, int Height, int? RamMiB=null, double? RefreshHz=null, int? Vsync=null, int? Target=null,
    string Scene="", string CustomMarker="", string Timing="Unavailable", string[]? Counters=null, int? GpuMiB=null)
{
    internal void Validate()
    {
        Guard.Require(Id is { Length:32 } && Id.All(char.IsAsciiHexDigit),"schema");
        foreach(var item in new[]{Cpu,Gpu,System,Api,Pipeline,Quality,Scene,CustomMarker}) Guard.Text(item,512);
        Guard.Require(Width is >=0 and <=131072 && Height is >=0 and <=131072);
        Guard.Require(RamMiB is null or >0 && GpuMiB is null or >0 && RefreshHz is null or >0 and <=10000);
        Guard.Require(Vsync is null or >=0 and <=16 && Target is null or >=-1 and <=100000);
        Guard.Require(Timing is "Unavailable" or "Latest" or "Aligned","schema");
        Guard.Require(Counters==null || Counters.Length<=96);
        foreach(string c in Counters??[]) Guard.Text(c,256,true);
    }
}

public sealed record FramePacket(string Kind, int First, long[] Data)
{
    public const int Stride=(int)FrameMetric.SampleUs+1;
    public const int MaxFrames=1_200_000;
    public const int MaxBatch=256;
    public const int MaxEvents=50_000;
    internal int Length=>Data.Length/Stride;
}

public enum PerformanceEventType { Scene, Marker, Asset, Resident, Loading, Shader, Gap, Quality, Unload }
public sealed record PerformanceEvent(string Kind,int Index,PerformanceEventType Type,string Detail,
    string Scene="",string Path="",string Guid="",long? FileId=null)
{
    internal void Validate(int count)
    {
        Guard.Require(Index>=0 && Index<=count && Enum.IsDefined(Type),"timeline");
        Guard.Text(Detail,512);
        Guard.Text(Scene,512);
        Guard.Hex(Guid,32);
        if(Path!="")Guard.Path(Path,true);
        Guard.Require(Detail.Length>0 || Path.Length>0 || Guid.Length>0);
    }
}

internal sealed class CheckPerformance : IRecordCheck
{
    int events;
    long last=-1, collections=-1;
    public int Count { get; private set; }
    public string Check(string kind,JsonElement json,CaptureHeader header)
    {
        if(kind=="event")
        {
            var e=Exchange.Decode<PerformanceEvent>(json);
            Guard.Require(++events<=FramePacket.MaxEvents,"largeReport");
            e.Validate(Count);
            return Exchange.Pack(e);
        }
        Guard.Require(kind=="frames","schema");
        var p=Exchange.Decode<FramePacket>(json);
        Guard.Require(p.Data!=null && p.First==Count && p.Data.Length%FramePacket.Stride==0 &&
            p.Length is >0 and <=FramePacket.MaxBatch,"timeline");
        Guard.Require(Count+p.Length<=FramePacket.MaxFrames,"largeReport");
        for(int i=0;i<p.Data!.Length;i+=FramePacket.Stride)
        {
            long number=p.Data[i], duration=p.Data[i+1],gc=p.Data[i+(int)FrameMetric.Collections];
            Guard.Require(number>last && number<=int.MaxValue && duration is >0 and <=3_600_000_000 &&
                (gc==-1 || gc>=collections),"timeline");
            for(int j=2;j<FramePacket.Stride;j++)
            {
                long max=(FrameMetric)j switch
                {
                    FrameMetric.GcAlloc or FrameMetric.Used or FrameMetric.Reserved or FrameMetric.Managed or
                        FrameMetric.Graphics or FrameMetric.Native => 1L<<52,
                    >=FrameMetric.DrawCalls and <=FrameMetric.RenderOps => 1L<<44,
                    _ => 3_600_000_000
                };
                Guard.Require(p.Data[i+j]>=-1 && p.Data[i+j]<=max);
            }
            last=number;
            if(gc!=-1)collections=gc;
        }
        Count+=p.Length;
        return Exchange.Pack(p);
    }

    public void Finish()=>Guard.Require(Count>0,"incomplete");
}

/// <summary>Raw counters stay in contiguous validated blocks. No per-frame object graph or rounding on import.</summary>
public sealed class FrameSeries
{
    readonly List<FramePacket> blocks=[];
    readonly List<int> lookup=[];
    readonly List<long> time=[];
    readonly List<PerformanceEvent> events=[];
    PerformanceEvent[] transitions=[];
    public Capture Capture {get;}
    public PerformanceDevice Device=>Capture.Header.Device!;
    public int Count=>time.Count;
    public IReadOnlyList<PerformanceEvent> Events=>events;
    public double Seconds=>Count==0?0:time[^1]/1_000_000d;

    internal FrameSeries(Capture capture)=>Capture=capture;

    internal void Add(FramePacket packet)
    {
        Guard.Require(packet.First==Count && packet.Length>0 && Count+packet.Length<=FramePacket.MaxFrames,"timeline");
        long t=Count>0?time[^1]:0;
        for(int i=0;i<packet.Length;i++)
        {
            lookup.Add(blocks.Count);
            t+=packet.Data[i*FramePacket.Stride+1];
            time.Add(t);
        }
        blocks.Add(packet);
    }
    internal void Add(PerformanceEvent e)=>events.Add(e);
    public double SecondsAt(int i)=>i<=0?0:time[Math.Min(i,Count)-1]/1_000_000d;
    public int AtSecond(double seconds)
    {
        if(Count==0)return -1;
        int n=time.BinarySearch((long)(Math.Clamp(seconds,0,Seconds)*1_000_000));
        return Math.Min(Count-1,n<0?~n:n+1);
    }
    internal long Raw(int index,FrameMetric key)
    {
        var block=blocks[lookup[index]];
        return block.Data[(index-block.First)*FramePacket.Stride+(int)key];
    }
    public long? this[int index,FrameMetric key]=>Raw(index,key) is var v && v>=0?v:null;
    public string SceneAt(int index)=>SceneRange(index).Name;

    // Cursor movement can trigger this hundreds of times per second. Ignore the often
    // much larger object inventories and preserve the last transition at a given index.
    internal (int Start,int End,string Name) SceneRange(int index)
    {
        int l=0,r=transitions.Length;
        while(l<r)
        {
            int k=(l+r)/2;
            if(transitions[k].Index<=index)l=k+1;else r=k;
        }
        var prev=l==0?null:transitions[l-1];
        return (prev?.Index??0,l==transitions.Length?Count:transitions[l].Index,
            prev==null?Device.Scene:prev.Scene.Length>0?prev.Scene:prev.Detail);
    }

    internal void Seal()
    {
        Guard.Require(Count>0,"incomplete");
        // Stable event order for two scene transitions at the same frame.
        var ordered=events.OrderBy(e=>e.Index).ToArray();
        events.Clear();
        events.AddRange(ordered);
        transitions=ordered.Where(e=>e.Type==PerformanceEventType.Scene).ToArray();
    }
}

public sealed class PerformanceSessions(EngineeringStore store)
{
    public Task<Capture> ImportAsync(Project project,string path,CancellationToken ct,IProgress<WorkProgress>? progress=null)=>
        ReportImport.LoadAsync(store,project,path,EvidenceKind.Performance,new CheckPerformance(),ct,progress);

    public Task<FrameSeries> LoadAsync(Capture item,CancellationToken ct)=>Task.Run(()=>
    {
        Guard.Require(item.Header.Family==EvidenceKind.Performance && item.Header.Device!=null,"schema");
        var series=new FrameSeries(item);
        foreach(var (kind,json) in store.Tagged(item,ct))
        {
            if(kind=="frames")series.Add(Exchange.Read<FramePacket>(json));
            else if(kind=="event")series.Add(Exchange.Read<PerformanceEvent>(json));
            else throw new EngineeringException("schema");
        }
        series.Seal();
        return series;
    },ct);

    public IEnumerable<PerformanceEvent> Events(Capture item,CancellationToken ct)
    {
        Guard.Require(item.Header.Family==EvidenceKind.Performance,"schema");
        foreach(var (_,row) in store.Tagged(item,ct,"event"))
            yield return Exchange.Read<PerformanceEvent>(row);
    }
}
