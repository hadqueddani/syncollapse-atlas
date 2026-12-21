using System.Text.Json;
using Atlas.Core;

namespace Atlas.Engineering;

public sealed record SamplePoint(string Kind,int Index,long ElapsedMs,long Frame,string Scene,long? UsedBytes=null,
    long? ReservedBytes=null,long? ManagedBytes=null,long? GraphicsBytes=null,long? GcFrameBytes=null,
    long? Collections=null,bool Inventory=false)
{
    internal void Check()
    {
        Guard.Text(Scene,512);
        Guard.Bytes(ElapsedMs,Frame,UsedBytes,ReservedBytes,ManagedBytes,GraphicsBytes,GcFrameBytes,Collections);
        Guard.Require(Index>=0 && Kind=="sample" && new[]{UsedBytes,ReservedBytes,ManagedBytes,GraphicsBytes,GcFrameBytes,Collections}.Any(x=>x.HasValue));
    }
}

public sealed record ObjectObservation(string Kind,int Index,string Id,string Name,string Type,long NativeBytes,string Path="",
    long? SharedBytes=null,long? RetainedBytes=null,string Method="")
{
    internal ObjectObservation Checked()
    {
        Guard.Text(Id,144,true); Guard.Text(Name,512); Guard.Text(Type,128,true); Guard.Text(Method,256);
        Guard.Bytes(NativeBytes,SharedBytes,RetainedBytes);
        Guard.Require(Kind=="object" && Index>=0 && (SharedBytes==null && RetainedBytes==null || Method.Length>0));
        return Path==""?this:this with {Path=Guard.Path(Path,true)};
    }
}

public sealed record CounterStats(int Count,long? First,long? Last,long? Peak,double? Average)
{
    public long? Delta => Last-First;
    public static CounterStats From(IEnumerable<long?> values)
    {
        int n=0;
        long? start=null,last=null,peak=null;
        double sum=0;
        foreach (var v in values)
        {
            if (v is not long value) continue;
            start??=value;
            last=value;
            peak=Math.Max(peak??0,value);
            n++;
            sum+=value;
        }
        return new(n,start,last,peak,n==0?null:sum/n);
    }
}

public sealed record SessionDifference(ObjectObservation[] Loaded,ObjectObservation[] Unloaded,
    (ObjectObservation Object,long Delta)[] Changed,bool Comparable,long? UsedChange,long? ManagedChange,long? CollectionChange);
public sealed record SessionComparison(long? PeakDelta,double? AverageDelta,long? ManagedPeakDelta,long? GraphicsPeakDelta,
    long? CollectionsDelta,string[] Warnings);

public sealed class SessionView
{
    public Capture Capture { get; }
    public SamplePoint[] Samples { get; }
    public IReadOnlyDictionary<int,ObjectObservation[]> Objects { get; }
    public CounterStats Used { get; }
    public CounterStats Managed { get; }
    public CounterStats Graphics { get; }
    public CounterStats Reserved { get; }
    public CounterStats Allocations { get; }
    public long? Collections { get; }
    public IReadOnlyDictionary<string,CounterStats> Scenes { get; }
    public bool SustainedGrowth { get; }

    internal SessionView(Capture capture, SamplePoint[] samples, Dictionary<int,List<ObjectObservation>> objects)
    {
        Capture=capture;
        Samples=samples;
        Guard.Require(samples.Length>0,"incomplete");
        Objects=objects.ToDictionary(p=>p.Key,p=>p.Value.ToArray());
        Used=CounterStats.From(samples.Select(s=>s.UsedBytes));
        Managed=CounterStats.From(samples.Select(s=>s.ManagedBytes));
        Graphics=CounterStats.From(samples.Select(s=>s.GraphicsBytes));
        Reserved=CounterStats.From(samples.Select(s=>s.ReservedBytes));
        Allocations=CounterStats.From(samples.Select(s=>s.GcFrameBytes));
        Collections=CounterStats.From(samples.Select(s=>s.Collections)).Delta;
        Scenes=samples.GroupBy(s=>s.Scene).ToDictionary(g=>g.Key,g=>CounterStats.From(g.Select(s=>s.UsedBytes)));
        // A review signal only. Require a stable scene, multiple collection events and rising window minima.
        if (samples.Length>=12 && Used.Count==samples.Length && Scenes.Count==1 && Collections>=2 &&
            samples[^1].ElapsedMs-samples[0].ElapsedMs>=10000)
        {
            int third=samples.Length/3;
            long Minimum(int start)=>samples.Skip(start).Take(third).Min(x=>x.UsedBytes!.Value);
            long a=Minimum(0), b=Minimum(third), c=Minimum(samples.Length-third);
            SustainedGrowth=b>a && c>b && c-a>=Math.Max(4*Units.MiB,a/20);
        }
    }

    public SessionDifference Between(int from,int to)
    {
        var a=Samples[from]; var b=Samples[to];
        var usage=b.UsedBytes-a.UsedBytes;
        var managed=b.ManagedBytes-a.ManagedBytes;
        var collections=b.Collections-a.Collections;
        if (!a.Inventory || !b.Inventory)
            return new([],[],[],false,usage,managed,collections);
        var prior=(Objects.GetValueOrDefault(from)??[]).ToDictionary(x=>x.Id);
        List<ObjectObservation> loaded=[];
        List<(ObjectObservation,long)> changed=[];
        foreach (var item in Objects.GetValueOrDefault(to)??[])
        {
            if (!prior.Remove(item.Id,out var old)) loaded.Add(item);
            else if (item.Name!=old.Name || item.Type!=old.Type)
            {
                prior.Add(old.Id,old); loaded.Add(item);
            }
            else if (item.NativeBytes!=old.NativeBytes) changed.Add((item,item.NativeBytes-old.NativeBytes));
        }
        return new([..loaded],[..prior.Values],[..changed],true,usage,managed,collections);
    }

    public SessionComparison Compare(SessionView baseline)
    {
        Guard.Require(baseline.Capture.Project==Capture.Project,"projectMismatch");
        List<string> warnings=[];
        var a=baseline.Capture.Header; var b=Capture.Header;
        if (a.Origin!=b.Origin) warnings.Add("originMismatch");
        if (a.Platform!=b.Platform) warnings.Add("platformMismatch");
        if (a.Configuration!=b.Configuration || a.Unity!=b.Unity) warnings.Add("configurationMismatch");
        if (a.Synthetic || b.Synthetic) warnings.Add("synthetic");
        if (Samples.Length!=baseline.Samples.Length || Samples[^1].ElapsedMs!=baseline.Samples[^1].ElapsedMs)
            warnings.Add("durationMismatch");
        return new(Used.Peak-baseline.Used.Peak,Used.Average-baseline.Used.Average,
            Managed.Peak-baseline.Managed.Peak,Graphics.Peak-baseline.Graphics.Peak,
            Collections-baseline.Collections,[..warnings]);
    }
}

public sealed class MemoryImporter(EngineeringStore store)
{
    public Task<Capture> ImportAsync(Project project,string path,EvidenceKind kind,CancellationToken ct,
        IProgress<WorkProgress>? progress=null)
    {
        Guard.Require(kind is EvidenceKind.Inventory or EvidenceKind.Session);
        return ReportImport.LoadAsync(store,project,path,kind,new CheckMemory(),ct,progress);
    }

    internal IEnumerable<ResourceSpec> Inventory(Capture capture,CancellationToken ct)
    {
        Guard.Require(capture.Header.Family==EvidenceKind.Inventory);
        foreach (var row in store.Rows(capture,ct)) yield return Exchange.Read<ResourceSpec>(row);
    }

    public Task<SessionView> LoadAsync(Capture capture,CancellationToken ct) => Task.Run(() =>
    {
        Guard.Require(capture.Header.Family==EvidenceKind.Session);
        List<SamplePoint> samples=[];
        Dictionary<int,List<ObjectObservation>> objects=[];
        foreach (var (kind,row) in store.Tagged(capture,ct))
        {
            if (kind=="sample")
            {
                var s=Exchange.Read<SamplePoint>(row);
                samples.Add(s);
                if (s.Inventory) objects[s.Index]=[];
            }
            else
            {
                var o=Exchange.Read<ObjectObservation>(row);
                objects[o.Index].Add(o);
            }
        }
        return new SessionView(capture,[..samples],objects);
    },ct);

    sealed class CheckMemory : IRecordCheck
    {
        readonly HashSet<string> ids=[];
        SamplePoint? sample;
        public string Check(string kind,JsonElement json,CaptureHeader header)
        {
            if (header.Family==EvidenceKind.Inventory)
            {
                var row=Exchange.Decode<ResourceSpec>(json).Checked() with { Platform=header.Platform,Synthetic=header.Synthetic };
                Guard.Require(ids.Add(row.Key),"repeated");
                return Exchange.Pack(row);
            }
            if (kind=="sample")
            {
                var s=Exchange.Decode<SamplePoint>(json);
                s.Check();
                Guard.Require(s.Index==(sample?.Index??-1)+1 && s.ElapsedMs>=(sample?.ElapsedMs??0) && s.Frame>=(sample?.Frame??0)
                    && (sample?.Collections==null || s.Collections==null || s.Collections>=sample.Collections),"timeline");
                ids.Clear();
                sample=s;
                return Exchange.Pack(s);
            }
            if (kind!="object" || sample?.Inventory!=true) throw new EngineeringException("timeline");
            var obj=Exchange.Decode<ObjectObservation>(json).Checked();
            Guard.Require(obj.Index==sample.Index && ids.Add(obj.Id),"timeline");
            return Exchange.Pack(obj);
        }

        public void Finish() => Guard.Require(sample!=null || ids.Count>0,"incomplete");
    }
}
