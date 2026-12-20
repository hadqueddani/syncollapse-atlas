using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Atlas.Optimizer;

public sealed record MediaUsage(double Cpu,long Memory,double? Gpu,int ActiveProcesses);

/// <summary>Sample off the UI thread. Include exited child CPU time, avoiding systematic undercount of short probes.</summary>
public sealed class ResourceMeter:IDisposable
{
    readonly Process current=Process.GetCurrentProcess();
    readonly ToolProcess tools;
    readonly GpuEngines engines=new();
    long lastTicks,stamp;

    public ResourceMeter(ToolProcess tools)
    {
        this.tools=tools;
        lastTicks=current.TotalProcessorTime.Ticks+tools.Usage().Cpu;
        stamp=Stopwatch.GetTimestamp();
    }

    public MediaUsage Sample()
    {
        var child=tools.Usage();
        current.Refresh();
        long cpu=current.TotalProcessorTime.Ticks+child.Cpu;
        long now=Stopwatch.GetTimestamp();
        double interval=Stopwatch.GetElapsedTime(stamp,now).TotalSeconds;
        double percent=Math.Clamp((cpu-lastTicks)*100d/TimeSpan.TicksPerSecond/
            Math.Max(.001,interval)/Environment.ProcessorCount,0,100);
        stamp=now;
        lastTicks=cpu;
        return new(percent,current.WorkingSet64+child.Memory,engines.Sample([current.Id,..child.Ids]),child.Ids.Length);
    }

    public void Dispose()
    {
        engines.Dispose();
        current.Dispose();
    }

    // The value is the busiest GPU engine used by this process tree. Drivers without per-PID
    // counters report an unavailable reading. English counter paths also work with localized Windows.
    sealed class GpuEngines:IDisposable
    {
        nint query,counter;
        const uint MoreData=0x800007d2, Double=0x200;
        [StructLayout(LayoutKind.Sequential)]
        readonly struct CounterItem
        {
            public readonly nint Name;
            public readonly uint Status;
            public readonly double Percent;
        }
        [DllImport("pdh.dll",CharSet=CharSet.Unicode)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern uint PdhOpenQueryW(string? source,nuint data,out nint query);
        [DllImport("pdh.dll",CharSet=CharSet.Unicode)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern uint PdhAddEnglishCounterW(nint query,string path,nuint data,out nint counter);
        [DllImport("pdh.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern uint PdhCollectQueryData(nint query);
        [DllImport("pdh.dll",CharSet=CharSet.Unicode)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern uint PdhGetFormattedCounterArrayW(nint counter,uint type,ref uint bytes,out uint count,nint data);
        [DllImport("pdh.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern uint PdhCloseQuery(nint query);

        public GpuEngines()
        {
            if(!OperatingSystem.IsWindows() || !Environment.Is64BitProcess)return;
            try
            {
                if(PdhOpenQueryW(null,0,out query)!=0)return;
                if(PdhAddEnglishCounterW(query,@"\GPU Engine(*)\Utilization Percentage",0,out counter)!=0 ||
                    PdhCollectQueryData(query)!=0)Dispose();
            }
            catch(Exception ex) when(ex is DllNotFoundException or EntryPointNotFoundException){Dispose();}
        }
        public double? Sample(int[] pids)
        {
            if(query==0 || counter==0 || PdhCollectQueryData(query)!=0)return null;
            uint size=0;
            if(PdhGetFormattedCounterArrayW(counter,Double,ref size,out _,0)!=MoreData || size is 0 or >16777216)return null;
            var data=Marshal.AllocHGlobal((int)size);
            try
            {
                if(PdhGetFormattedCounterArrayW(counter,Double,ref size,out uint count,data)!=0)return null;
                int stride=Marshal.SizeOf<CounterItem>();
                if((long)count*stride>size)return null;
                Dictionary<string,double> byEngine=[];
                for(int i=0;i<count;i++)
                {
                    var sample=Marshal.PtrToStructure<CounterItem>(data+i*stride);
                    if(sample.Status>1 || !double.IsFinite(sample.Percent))continue;
                    var name=Marshal.PtrToStringUni(sample.Name);
                    if(name==null || !name.StartsWith("pid_",StringComparison.OrdinalIgnoreCase))continue;
                    int end=name.IndexOf('_',4);
                    if(end<=4 || !int.TryParse(name.AsSpan(4,end-4),out int pid) || !pids.Contains(pid))continue;
                    var engine=name[end..];
                    byEngine[engine]=byEngine.GetValueOrDefault(engine)+sample.Percent;
                }
                return byEngine.Count==0?null:Math.Clamp(byEngine.Values.Max(),0,100);
            }
            finally { Marshal.FreeHGlobal(data); }
        }
        public void Dispose()
        {
            if(query!=0)PdhCloseQuery(query);
            query=counter=0;
        }
    }
}
