using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Atlas.Validation;

// Process requests as counted by Windows, including cached I/O. Neither physical disk
// transfers nor a breakdown by file or child process.
internal sealed record ProcessIo(ulong Reads,ulong Writes,ulong ReadBytes,ulong WrittenBytes)
{
    [StructLayout(LayoutKind.Sequential)]
    struct IoCounters
    {
        public ulong Read,Write,Other,InBytes,OutBytes,OtherBytes;
    }

    [DllImport("kernel32.dll",ExactSpelling=true)]
    static extern bool GetProcessIoCounters(nint process,out IoCounters counters);

    public static ProcessIo? Observe(Process process)=>OperatingSystem.IsWindows() &&
        GetProcessIoCounters(process.Handle,out var value)?
        new(value.Read,value.Write,value.InBytes,value.OutBytes):null;

    public ProcessIo? Elapsed(Process process)=>Observe(process) is {} end &&
        end.Reads>=Reads && end.Writes>=Writes && end.ReadBytes>=ReadBytes && end.WrittenBytes>=WrittenBytes?
        new(end.Reads-Reads,end.Writes-Writes,end.ReadBytes-ReadBytes,end.WrittenBytes-WrittenBytes):null;
}
