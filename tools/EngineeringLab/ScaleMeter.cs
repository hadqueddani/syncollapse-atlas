using System.Diagnostics;
using System.Runtime.ExceptionServices;
using Atlas.Core;
using Atlas.Validation;

internal static partial class AdvancedVerification
{
    sealed class Counter(Action<WorkProgress>? onProgress=null):IProgress<WorkProgress>
    {
        long last;
        string stage="";
        public int Samples {get;private set;}
        public void Report(WorkProgress mark)
        {
            lock(this)
            {
                Samples++;
                long now=Environment.TickCount64;
                if(mark.Stage!=stage || now-last>=15000)
                {
                    Console.WriteLine($"{mark.Stage} {mark.Done}/{mark.Total}");
                    last=now;stage=mark.Stage;
                }
            }
            onProgress?.Invoke(mark);
        }
    }

    static void Collect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    static async Task MeasureScale(string name,Func<Task<object>> run)
    {
        // The device probe starts before job assignment, so its CPU and memory are not included.
        using var device=new DeviceSampler();
        using var host=Process.GetCurrentProcess();
        using var done=new CancellationTokenSource();
        Collect();
        List<double> excess=[];
        var allocated=GC.GetTotalAllocatedBytes();
        var startWorkingSet=host.WorkingSet64;
        var startHandles=host.HandleCount;
        var startManaged=GC.GetTotalMemory(false);
        long peakManaged=startManaged,peakPrivate=host.PrivateMemorySize64;
        var cpu=host.TotalProcessorTime;
        using var family=new ProcessAccounting(host);
        var initial=ProcessIo.Observe(host);
        var timer=Stopwatch.StartNew();
        var monitor=Pulse();
        ExceptionDispatchInfo? failure=null;
        object? result=null;
        try{result=await run();}
        catch(Exception e){failure=ExceptionDispatchInfo.Capture(e);}
        timer.Stop();
        var io=initial?.Elapsed(host);
        var elapsed=timer.Elapsed.TotalMilliseconds;
        var cpuMs=(host.TotalProcessorTime-cpu).TotalMilliseconds;
        var job=family.End(elapsed);
        var gpu=device.Summary();
        done.Cancel();
        await monitor;
        host.Refresh();
        var endWorkingSet=host.WorkingSet64;
        var highWater=host.PeakWorkingSet64;
        long bytes=GC.GetTotalAllocatedBytes()-allocated;
        Collect();
        host.Refresh();
        excess.Sort();
        double? Quantile(double q)=>excess.Count==0?null:excess[(int)Math.Ceiling(excess.Count*q)-1];
        Save(name,new
        {
            synthetic=true,workload=name,result,error=failure?.SourceException.GetType().Name,
            durationMs=elapsed,processCpuMs=cpuMs,logicalCpuCount=Environment.ProcessorCount,
            normalizedCpuPercent=cpuMs*100/(elapsed*Environment.ProcessorCount),
            startWorkingSet,lifetimePeakWorkingSet=highWater,endWorkingSet,sampledPeakPrivate=peakPrivate,
            startManaged,sampledPeakManaged=peakManaged,managedAllocated=bytes,startHandles,
            afterCollection=new {managed=GC.GetTotalMemory(false),workingSet=host.WorkingSet64,handles=host.HandleCount},
            processTree=job,deviceGpu=gpu,io,
            threadPoolExtraMs=new {interval=50,samples=excess.Count,p50=Quantile(.50),p95=Quantile(.95),p99=Quantile(.99),max=Quantile(1)}
        });
        failure?.Throw();

        async Task Pulse()
        {
            while(!done.IsCancellationRequested)
            {
                var start=Stopwatch.GetTimestamp();
                try {await Task.Delay(50,done.Token);}
                catch(OperationCanceledException) when(done.IsCancellationRequested){break;}
                excess.Add(Math.Max(0,Stopwatch.GetElapsedTime(start).TotalMilliseconds-50));
                host.Refresh();
                peakManaged=Math.Max(peakManaged,GC.GetTotalMemory(false));
                peakPrivate=Math.Max(peakPrivate,host.PrivateMemorySize64);
            }
        }
    }
}
