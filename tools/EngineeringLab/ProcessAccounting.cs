using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

/// <summary>Lab process and its own future children only. No limits, names or changes to existing jobs.</summary>
internal sealed class ProcessAccounting : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    struct Cpu
    {
        public long User,Kernel,PeriodUser,PeriodKernel;
        public uint Faults,Total,Active,Terminated;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Limits
    {
        public long PerProcess,PerJob;
        public uint Flags;
        public nuint MinSet,MaxSet;
        public uint Active;
        public nuint Affinity;
        public uint Priority,Scheduling;
        public ulong Reads,Writes,Other,InBytes,OutBytes,OtherBytes;
        public nuint ProcessMax,JobMax,ProcessPeak,JobPeak;
    }
    [DllImport("kernel32.dll",ExactSpelling=true)]
    static extern SafeFileHandle CreateJobObjectW(nint attributes,nint name);
    [DllImport("kernel32.dll",ExactSpelling=true)]
    static extern bool AssignProcessToJobObject(SafeFileHandle job,nint process);
    [DllImport("kernel32.dll",EntryPoint="QueryInformationJobObject",ExactSpelling=true)]
    static extern bool Accounting(SafeFileHandle job,int type,out Cpu cpu,int size,nint length);
    [DllImport("kernel32.dll",EntryPoint="QueryInformationJobObject",ExactSpelling=true)]
    static extern bool Memory(SafeFileHandle job,int type,out Limits limits,int size,nint length);

    readonly SafeFileHandle? job;
    Cpu before;
    public ProcessAccounting(Process process)
    {
        if(!OperatingSystem.IsWindows() || !Environment.Is64BitProcess)return;
        var h=CreateJobObjectW(0,0);
        if(!h.IsInvalid && AssignProcessToJobObject(h,process.Handle) &&
            Accounting(h,1,out before,Marshal.SizeOf<Cpu>(),0))job=h;
        else h.Dispose();
    }
    public object? End(double wallMs)
    {
        if(job==null || !Accounting(job,1,out var after,Marshal.SizeOf<Cpu>(),0) ||
            !Memory(job,9,out var limits,Marshal.SizeOf<Limits>(),0))return null;
        double ms=(after.User+after.Kernel-before.User-before.Kernel)/(double)TimeSpan.TicksPerMillisecond;
        return new {processes=after.Total,stillActive=after.Active,peakJobMemory=(ulong)limits.JobPeak,
            cpuMs=ms,normalizedCpuPercent=ms*100/(Environment.ProcessorCount*wallMs)};
    }
    public void Dispose()=>job?.Dispose();
}

/// <summary>Optional device-level samples only. Never identify these as an application's GPU time.</summary>
internal sealed class DeviceSampler : IDisposable
{
    readonly List<(int Percent,int MiB)> samples=[];
    readonly Process? process;
    public DeviceSampler()
    {
        if(!OperatingSystem.IsWindows())return;
        var path=Path.Combine(Environment.SystemDirectory,"nvidia-smi.exe");
        if(!File.Exists(path))return;
        var psi=new ProcessStartInfo(path)
        {
            CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,UseShellExecute=false,
            RedirectStandardOutput=true,RedirectStandardError=true,
            ArgumentList={"--query-gpu=utilization.gpu,memory.used","--format=csv,noheader,nounits","-i","0","--loop-ms=500"}
        };
        try
        {
            process=Process.Start(psi);
            if(process==null)return;
            process.OutputDataReceived+=(_,e)=>
            {
                if(e.Data?.Split(',') is [string a,string b] && int.TryParse(a,CultureInfo.InvariantCulture,out int percent) &&
                    int.TryParse(b,CultureInfo.InvariantCulture,out int mib))lock(samples)samples.Add((percent,mib));
            };
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
        }
        catch(Win32Exception) { /* Optional instrumentation. */ }
    }
    public object? Summary()
    {
        lock(samples)return samples.Count==0?null:new
        {
            device=0,systemWide=true,count=samples.Count,meanPercent=samples.Average(s=>s.Percent),
            maxPercent=samples.Max(s=>s.Percent),maxUsedMiB=samples.Max(s=>s.MiB)
        };
    }
    public void Dispose()
    {
        if(process==null)return;
        try { if(!process.HasExited)process.Kill();process.WaitForExit(3000); }
        catch(InvalidOperationException) { }
        finally { process.Dispose(); }
    }
}
