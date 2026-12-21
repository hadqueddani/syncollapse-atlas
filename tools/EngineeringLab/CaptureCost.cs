using System.Globalization;
using Atlas.Core;
using Atlas.Engineering;
using Atlas.Infrastructure;
using Atlas.Storage;
using Atlas.Unity;

internal static partial class AdvancedVerification
{
    sealed record Block(int Number,bool Enabled,double OpenMs,double CloseMs,int GcCount,double MeanMs,double P50Ms,double P95Ms,
        double P99Ms,double MaxMs,int Samples,int? Captured=null,double? CounterReadMeanUs=null,long? CounterReadMaxUs=null,
        double? DrawCalls=null,double? GcAlloc=null,double? RecordedMeanMs=null,double? PublishMs=null,int? PublishFrames=null);

    static async Task<object> VerifyPause(string label)
    {
        string root=Lab(label);
        int expected=int.Parse(Streams.Text(SafeFileSystem.Child(root,".pause-passed"),64,true),CultureInfo.InvariantCulture);
        var state=new LocalState(Directory.CreateDirectory(Path.Combine(output,"Data")).FullName);
        var project=new AtlasDatabase(state).Register(new ProjectProbe().Inspect(root));
        var sessions=new PerformanceSessions(new EngineeringStore(state));
        var folder=SafeFileSystem.Root(SafeFileSystem.Child(root,"Library/SyncollapseAtlas"));
        var path=Directory.GetFiles(folder,"performance-*.json").Single();
        var capture=await sessions.ImportAsync(project,path,Ct);
        var series=await sessions.LoadAsync(capture,Ct);
        if(expected<128 || series.Count!=expected || capture.Issues!=0 || capture.Header.Origin!="Editor" ||
            series.Events.Count(e=>e.Type==PerformanceEventType.Marker && e.Detail=="Hold at the lighthouse")!=1 ||
            series.Events.Any(e=>e.Type==PerformanceEventType.Resident) || Directory.GetFiles(folder,"performance-*.live").Length!=0)
            throw new InvalidDataException("Pause transition corrupted recording.");
        return new {capture.Header.Origin,capture.Header.Unity,expected,series.Count,capture.Issues};
    }

    static async Task<object> VerifyTiming(string label)
    {
        string root=Lab(label);
        string folder=SafeFileSystem.Root(SafeFileSystem.Child(root,"Timing"));
        string[] lines=Streams.Text(SafeFileSystem.Child(folder,"intervals.txt"),1024*1024,true)
            .Split('\n',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
        long Number(string value)=>long.Parse(value,NumberStyles.None,CultureInfo.InvariantCulture);
        void Check(bool test){if(!test)throw new InvalidDataException("Incomplete paired measurement.");}
        Check(lines.Length==9);
        long hz=Number(lines[0]);
        Check(hz>0);
        double Ms(long ticks)=>ticks*1000d/hz;
        var state=new LocalState(Directory.CreateDirectory(Path.Combine(output,"Data")).FullName);
        var project=new AtlasDatabase(state).Register(new ProjectProbe().Inspect(root));
        var store=new EngineeringStore(state);
        var sessions=new PerformanceSessions(store);
        List<Block> blocks=[];
        string version="",api="";
        for(int i=0;i<8;i++)
        {
            var fields=lines[i+1].Split(' ');
            bool record=i%4 is 1 or 2;
            Check(fields.Length is 1029 or 1031 && Number(fields[0])==i && record==(fields[1]!="-"));
            bool deferred=fields.Length==1031;
            long[] raw=fields.Skip(deferred?7:5).Select(Number).Order().ToArray();
            Check(raw[0]>0);
            var entry=new Block(i,record,Ms(Number(fields[2])),Ms(Number(fields[3])),checked((int)Number(fields[4])),
                raw.Average()*1000d/hz,Ms(raw[511]),Ms(raw[972]),Ms(raw[1013]),Ms(raw[^1]),raw.Length);
            if(record)
            {
                if(deferred)
                {
                    entry=entry with {PublishMs=Ms(Number(fields[5])),PublishFrames=checked((int)Number(fields[6]))};
                    Check(entry.PublishMs>=entry.CloseMs && entry.PublishFrames>0);
                }
                string path=SafeFileSystem.Child(folder,RelativePath.ValidateName(fields[1]));
                var capture=await sessions.ImportAsync(project,path,Ct);
                var series=await sessions.LoadAsync(capture,Ct);
                var device=series.Device;
                Check(capture.Header.Origin=="DevelopmentPlayer" && !capture.Header.Synthetic && device.Vsync==0 && device.Target==-1
                    && capture.Issues==0 && series.Count>=raw.Length && (version=="" || capture.Header.Unity==version && device.Api==api));
                version=capture.Header.Unity;
                api=device.Api;
                var m=PerformanceStatistics.Measure(series,new(series.Count-raw.Length,series.Count),new(),Ct);
                var cost=m[FrameMetric.SampleUs];
                Check(m.Discontinuities==0 && cost?.Count==raw.Length && cost.Maximum>0 && m[FrameMetric.DrawCalls]?.Mean>0);
                entry=entry with {Captured=series.Count,CounterReadMeanUs=cost!.Mean,CounterReadMaxUs=cost.Maximum,
                    DrawCalls=m[FrameMetric.DrawCalls]?.Mean,GcAlloc=m[FrameMetric.GcAlloc]?.Mean,RecordedMeanMs=m.MeanMs};
            }
            else Check(entry.OpenMs==0 && entry.CloseMs==0);
            blocks.Add(entry);
        }
        Check(store.History(project.Id,EvidenceKind.Performance).Count==4);
        var pairs=blocks.Chunk(2).Select(rows=>
        {
            var off=rows.Single(b=>!b.Enabled);
            var on=rows.Single(b=>b.Enabled);
            return new {off=off.Number,on=on.Number,deltaMs=on.MeanMs-off.MeanMs,
                deltaPercent=(on.MeanMs/off.MeanMs-1)*100,p95ChangeMs=on.P95Ms-off.P95Ms};
        }).ToArray();
        var deltas=pairs.Select(p=>p.deltaMs).Order().ToArray();
        return new {version,api,hz,offscreen="960x540",target=-1,vsync=0,warmup=192,settle=128,
            measured=blocks.Sum(b=>b.Samples),blocks,pairs,medianPairedMs=(deltas[1]+deltas[2])/2};
    }
}
