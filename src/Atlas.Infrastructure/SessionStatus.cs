using System.Runtime.InteropServices;

namespace Atlas.Infrastructure;

/// <summary>Windows exposes the time of the last input for this session. No keystrokes, window or pointer data.</summary>
public readonly record struct SessionStatus(TimeSpan? Inactive,bool? OnPower)
{
    [StructLayout(LayoutKind.Sequential)]
    struct InputInfo { public uint Size,Time; }
    [StructLayout(LayoutKind.Sequential)]
    struct Power { public byte Line,Flag,Charge,Saver; public uint Remaining,Life; }

    [DllImport("user32.dll",ExactSpelling=true)] static extern int GetLastInputInfo(ref InputInfo info);
    [DllImport("kernel32.dll",ExactSpelling=true)] static extern int GetSystemPowerStatus(out Power status);

    public static SessionStatus Read()
    {
        if(!OperatingSystem.IsWindows())return default;
        var info=new InputInfo{Size=(uint)Marshal.SizeOf<InputInfo>()};
        TimeSpan? interval=null;
        if(GetLastInputInfo(ref info)!=0)
        {
            uint delta=unchecked((uint)Environment.TickCount-info.Time);
            if(delta<=int.MaxValue)interval=TimeSpan.FromMilliseconds(delta);
        }
        return new(interval,GetSystemPowerStatus(out var p)!=0 && p.Line<=1?p.Line==1:null);
    }
}
