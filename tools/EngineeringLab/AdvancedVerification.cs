using System.Diagnostics;
using System.Text.Json;
using Atlas.Core;
using Atlas.Engineering;
using Atlas.Infrastructure;
using Atlas.Storage;
using Atlas.Unity;

internal static partial class AdvancedVerification
{
    static readonly JsonSerializerOptions Json=new(){WriteIndented=true};
    static readonly CancellationTokenSource Stop=new();
    static CancellationToken Ct=>Stop.Token;
    static string output="";
    static string Lab(string label)
    {
        string path=SafeFileSystem.Child(SafeFileSystem.Root(Path.GetFullPath("artifacts/UnityLab")),RelativePath.ValidateName(label));
        if(!label.StartsWith("Atlas130",StringComparison.Ordinal) || !File.Exists(SafeFileSystem.Child(path,".atlas-lab-only")) ||
            !File.Exists(SafeFileSystem.Child(path,"Assets/Harbor/Scenes/Signal Harbor.unity")))throw new InvalidDataException("Lab expected.");
        return path;
    }
    static void Save(string name,object data)
    {
        var file=SafeFileSystem.Child(output,RelativePath.ValidateName(name+".json"));
        using var stream=new FileStream(file,FileMode.CreateNew);
        JsonSerializer.Serialize(stream,data,Json);
        Console.WriteLine(file);
    }
    static async Task Measure(string name,Func<Task<object>> run)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        using var process=Process.GetCurrentProcess();
        var baseline=process.WorkingSet64;
        var cpu=process.TotalProcessorTime;
        var before=GC.GetTotalMemory(false);
        var allocated=GC.GetTotalAllocatedBytes();
        var clock=Stopwatch.StartNew();
        var result=await run();
        clock.Stop();
        process.Refresh();
        var elapsed=clock.Elapsed.TotalMilliseconds;
        var cpuMs=(process.TotalProcessorTime-cpu).TotalMilliseconds;
        var peak=process.PeakWorkingSet64;
        var heap=GC.GetTotalAllocatedBytes()-allocated;
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        process.Refresh();
        Save(name,new {result,durationMs=elapsed,processCpuMs=cpuMs,
            logicalCpuCount=Environment.ProcessorCount,normalizedCpuPercent=cpuMs*100/(Environment.ProcessorCount*elapsed),
            startWorkingSet=baseline,lifetimePeakWorkingSet=peak,endWorkingSet=process.WorkingSet64,
            managedAllocated=heap,managedBefore=before,managedAfterCollection=GC.GetTotalMemory(false),gpuMeasured=false});
    }

    internal static async Task Run(string[] args)
    {
        Console.CancelKeyPress+=(_,e)=>{e.Cancel=true;Stop.Cancel();};
        var home=SafeFileSystem.Root(Path.GetFullPath("artifacts/Advanced"));
        output=Directory.CreateDirectory(SafeFileSystem.NewDirectory(home,args[0]+"-"+Guid.NewGuid().ToString("N")[..10])).FullName;
        Console.WriteLine(output);
        switch(args[0])
        {
            case "beacon": await Measure("beacon",Beacon);break;
            case "lease": await Measure("lease",()=>VerifyLease(args[1],args[2]));break;
            case "capture": await Measure("capture",()=>VerifyCapture(args[1],args.Length>2 && args[2]=="watch"));break;
            default: throw new ArgumentException();
        }
    }

    static async Task<object> VerifyCapture(string label,bool watch)
    {
        var root=Lab(label);
        var state=new LocalState(Directory.CreateDirectory(Path.Combine(output,"Data")).FullName);
        var project=new AtlasDatabase(state).Register(new ProjectProbe().Inspect(root));
        var store=new EngineeringStore(state);
        var api=new PerformanceSessions(store);
        string file=Path.Combine(root,"player-performance.json");
        var folder=Path.Combine(root,"Library/SyncollapseAtlas");
        int polls=0,last=0;
        if(watch)
        {
            var link=new UnityTelemetry(folder);
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(Ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(4));
            await link.FollowAsync(r=>
            {
                if(r.State==ConnectionState.Receiving && r.Received>last){polls++;last=r.Received;}
                if(r.State==ConnectionState.Finalized)file=r.CompletedPath;
                return Task.CompletedTask;
            },timeout.Token);
            if(polls==0)throw new InvalidDataException("Missing live packets.");
        }
        else if(!File.Exists(file))file=Directory.GetFiles(folder,"performance-*.json").Single();
        var capture=await api.ImportAsync(project,file,Ct);
        var f=await api.LoadAsync(capture,Ct);
        FrameBudget b=new();
        var m=PerformanceStatistics.Measure(f,FrameSpan.All(f),b,Ct);
        var findings=Bottlenecks.Analyze(f,m,b,Ct);
        if(f.Count<20 || !f.Events.Any(e=>e.Type==PerformanceEventType.Scene && e.Scene=="Tidal Station") ||
            !f.Events.Any(e=>e.Type==PerformanceEventType.Resident) || m[FrameMetric.SampleUs]==null || m[FrameMetric.DrawCalls]?.Count<f.Count*.8 || m[FrameMetric.GcAlloc]?.Count<f.Count*.8 ||
            m[FrameMetric.DrawCalls]==null || m[FrameMetric.GcAlloc]==null)
            throw new InvalidDataException("Incomplete scene or counter evidence.");
        var reports=new EngineeringReports(store,new(state));
        var roundtrip=await reports.CopyCaptureAsync(capture,output,Ct);
        if((await api.ImportAsync(project,roundtrip,Ct)).Id!=capture.Id)throw new InvalidDataException("Capture changed on import");
        foreach(var format in Enum.GetValues<EngineeringFormat>())
            await reports.WriteAsync(output,format,()=>EngineeringBook.Performance(new(true),f,m,b,findings),Ct);
        return new {capture.Header.Origin,capture.Header.Unity,capture.Header.Platform,capture.Header.Configuration,capture.Issues,
            f.Count,f.Seconds,liveUpdates=polls,events=f.Events.GroupBy(e=>e.Type).ToDictionary(g=>g.Key.ToString(),g=>g.Count()),
            m.P50,m.P95,m.P99,m.Over,m.Stutters,m.Discontinuities,measurements=Enum.GetValues<FrameMetric>().ToDictionary(x=>x.ToString(),x=>m[x]),
            findings=findings.Select(x=>x.Problem.ToString()).ToArray()};
    }
}
