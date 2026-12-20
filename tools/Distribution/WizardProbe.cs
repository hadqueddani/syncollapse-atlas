using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Collections.Generic;
using System.ComponentModel;

// Integration harness for the Atlas MSI only. It never switches the user's input desktop.
// Each child process receives a fresh desktop and all interaction is restricted to that PID.
public static class AtlasWizardProbe
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Startup
    {
        public int Size;
        public string Reserved, Desktop, Title;
        public uint X,Y,Width,Height,Columns,Rows,Fill,Flags;
        public short Show, Reserved2;
        public IntPtr Data, In, Out, Error;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Child { public IntPtr Process,Thread; public uint Pid,Tid; }
    [StructLayout(LayoutKind.Sequential)]
    struct Rect { public int Left,Top,Right,Bottom; }
    delegate bool Visit(IntPtr hwnd,IntPtr context);

    [DllImport("user32",CharSet=CharSet.Unicode, SetLastError=true)] static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, uint flags,uint access,IntPtr attrs);
    [DllImport("user32")] static extern bool CloseDesktop(IntPtr desk);
    [DllImport("kernel32",CharSet=CharSet.Unicode, SetLastError=true)] static extern bool CreateProcess(string app, StringBuilder command, IntPtr procAttributes, IntPtr threadAttributes,bool inherit,uint flags, IntPtr environment,string folder,ref Startup startup, out Child child);
    [DllImport("kernel32")] static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
    [DllImport("kernel32")] static extern bool GetExitCodeProcess(IntPtr handle,out uint code);
    [DllImport("kernel32")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("user32")] static extern bool EnumDesktopWindows(IntPtr desk,Visit callback,IntPtr arg);
    [DllImport("user32")] static extern bool EnumChildWindows(IntPtr window,Visit callback,IntPtr arg);
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
    [DllImport("user32")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32")] static extern bool IsWindowEnabled(IntPtr hwnd);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern IntPtr SendMessageTimeout(IntPtr h,uint message,IntPtr wParam,StringBuilder text,uint flags,uint ms,out IntPtr result);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern bool PostMessage(IntPtr h,uint message,IntPtr wParam,IntPtr lParam);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h,StringBuilder text,int count);
    [DllImport("user32")] static extern bool GetWindowRect(IntPtr window,out Rect bounds);
    [DllImport("user32")] static extern IntPtr GetWindowDC(IntPtr window);
    [DllImport("user32")] static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("user32")] static extern bool PrintWindow(IntPtr window, IntPtr dc, uint flags);
    [DllImport("gdi32")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32")] static extern IntPtr CreateCompatibleBitmap(IntPtr dc,int width,int height);
    [DllImport("gdi32")] static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32")] static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32")] static extern int GetDIBits(IntPtr dc,IntPtr bitmap,uint start,uint rows,byte[] bits,byte[] info,uint usage);

    static bool Owned(IntPtr h,uint pid)
    {
        uint actual;
        GetWindowThreadProcessId(h,out actual);
        return actual==pid && IsWindowVisible(h);
    }
    static string Label(IntPtr control)
    {
        var text=new StringBuilder(2048);
        IntPtr copied;
        SendMessageTimeout(control,13,(IntPtr)text.Capacity,text,2,300,out copied);
        return text.ToString().Replace("&","").Trim();
    }

    static void Capture(IntPtr hwnd,string file)
    {
        Rect r;
        if(!GetWindowRect(hwnd,out r)) return;
        int w=r.Right-r.Left,h=r.Bottom-r.Top;
        if(w<100 || h<100 || w>4096 || h>4096) return;
        var dc=GetWindowDC(hwnd);
        var surface=CreateCompatibleDC(dc);
        var buffer=CreateCompatibleBitmap(dc,w,h);
        var previous=SelectObject(surface,buffer);
        try
        {
            if(!PrintWindow(hwnd,surface,2)) return;
            Thread.Sleep(90);
            if(!PrintWindow(hwnd,surface,0)) return;
            SelectObject(surface,previous);
            var bits=new byte[((w*3+3)&~3)*h];
            byte[] info;
            using(var mem=new MemoryStream())
            {
                using(var writer=new BinaryWriter(mem))
                {
                    writer.Write(40);writer.Write(w);writer.Write(h);
                    writer.Write((short)1);writer.Write((short)24);writer.Write(0);writer.Write(bits.Length);
                    writer.Write(new byte[16]);
                }
                info=mem.ToArray();
            }
            if(GetDIBits(dc,buffer,0,(uint)h,bits,info,0)!=h) return;
            using(var output=new BinaryWriter(new FileStream(file,FileMode.CreateNew,FileAccess.Write)))
            {
                output.Write((ushort)0x4d42);output.Write(54+bits.Length);output.Write(0);output.Write(54);output.Write(info);output.Write(bits);
            }
        }
        finally {SelectObject(surface,previous);DeleteObject(buffer);DeleteDC(surface);ReleaseDC(hwnd,dc);}
    }

    public static string[] Exercise(string msi,string destination,string action,string log,bool defaultLocation)
    {
        if (action!="Install" && action!="Cancel" && action!="Repair" && action!="Remove") throw new ArgumentException("Unsupported action");
        foreach(var item in new[]{msi,destination,log})
            if (!Path.IsPathFullyQualified(item) || item.Contains("\"") || item.Contains("\r") || item.Contains("\n")) throw new ArgumentException("Invalid path");
        if (!File.Exists(msi) || !msi.EndsWith(".msi",StringComparison.OrdinalIgnoreCase) || File.Exists(log)) throw new InvalidOperationException("New test inputs required.");
        var deskName="AtlasQA_"+Guid.NewGuid().ToString("N");
        var desk=CreateDesktop(deskName,IntPtr.Zero,IntPtr.Zero,0,0x00c3,IntPtr.Zero);
        if(desk==IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
        var events=new List<string>();
        var child=new Child();
        try
        {
            var si=new Startup {Size=Marshal.SizeOf(typeof(Startup)),Desktop=deskName};
            var client=Path.Combine(Environment.SystemDirectory,"msiexec.exe");
            string pathOption=defaultLocation ? "" : " INSTALLDIR=\""+destination+"\"";
            var command=new StringBuilder("\""+client+"\" /i \""+msi+"\""+pathOption+" /norestart /l*v \""+log+"\"");
            if(!CreateProcess(client,command,IntPtr.Zero,IntPtr.Zero,false,0,IntPtr.Zero,Path.GetDirectoryName(msi),ref si,out child))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            var clock=Stopwatch.StartNew();
            var captured=new HashSet<string>();
            var sent=new HashSet<string>();
            string last="";
            bool passed=false,alert=false;
            string start=(action=="Install" || action=="Cancel") ? "Install Atlas" : "Manage Atlas";
            string finish=action=="Cancel" ? "Setup cancelled" : "Setup complete";
            while(WaitForSingleObject(child.Process,120)==258)
            {
                var windows=new List<IntPtr>();
                EnumDesktopWindows(desk,(hwnd,p)=>{if(Owned(hwnd,child.Pid)) windows.Add(hwnd);return true;},IntPtr.Zero);
                foreach(var window in windows)
                {
                    var title=Label(window);
                    if(title.Length==0) continue;
                    var fields=new List<string>();
                    var buttons=new Dictionary<string,IntPtr>();
                    EnumChildWindows(window,(ctrl,p)=>
                    {
                        if(!Owned(ctrl,child.Pid)) return true;
                        string label=Label(ctrl);
                        if(label.Length==0) return true;
                        fields.Add(label);
                        var type=new StringBuilder(128);
                        GetClassName(ctrl,type,type.Capacity);
                        if(IsWindowEnabled(ctrl) && type.ToString().Equals("Button",StringComparison.OrdinalIgnoreCase)) buttons[label]=ctrl;
                        return true;
                    },IntPtr.Zero);
                    string contents=title+" / "+String.Join(" / ",fields);
                    if(contents!=last) {last=contents;File.AppendAllText(log+".steps",contents+Environment.NewLine);}
                    if(title=="SYNCOLLAPSE Atlas" && buttons.Count==1 && buttons.TryGetValue("OK",out var ok)
                        && fields.Exists(t=>t.StartsWith("Could not set file security for file '",StringComparison.Ordinal)
                            && t.Contains(":\\Config.Msi\\") && t.Contains(".rbf'. Error: 5.")) && Owned(ok,child.Pid))
                    {
                        // An OK-only Windows Installer notification is always a failed test.
                        alert=true;
                        PostMessage(ok,0xf5,IntPtr.Zero,IntPtr.Zero);
                        continue;
                    }
                    if(title!="SYNCOLLAPSE Atlas Setup") continue;
                    string page=fields.Find(t=>t==start || t==finish || t=="Setup could not finish" || t=="Updating Atlas");
                    if(page==null) continue;
                    if(page=="Install Atlas" && (!fields.Exists(t=>t.StartsWith("Setup leaves",StringComparison.Ordinal))
                        || !fields.Exists(t=>t.TrimEnd('\\').Equals(destination,StringComparison.OrdinalIgnoreCase)))) continue;
                    if(page=="Manage Atlas" && !fields.Exists(t=>t.StartsWith("Repair the installed",StringComparison.Ordinal))) continue;
                    if(captured.Add(page))
                    {
                        events.Add(page);
                        Thread.Sleep(155);
                        if(Owned(window,child.Pid)) Capture(window,log+"."+page.Replace(" ","-")+".bmp");
                    }
                    passed|=page==finish;
                    string button=page==start ? action : (page==finish || page=="Setup could not finish" ? "Close" : null);
                    IntPtr handle;
                    if(button!=null && buttons.TryGetValue(button,out handle) && !sent.Contains(page) && Owned(handle,child.Pid))
                    {
                        if(PostMessage(handle,0xf5,IntPtr.Zero,IntPtr.Zero)) sent.Add(page);
                    }
                }
                if(clock.Elapsed.TotalSeconds>70)
                {
                    foreach(var window in windows)
                        if(Owned(window,child.Pid)) PostMessage(window,16,IntPtr.Zero,IntPtr.Zero);
                    WaitForSingleObject(child.Process,6000);
                    throw new TimeoutException("Atlas wizard did not reach the expected page. Inspect "+log+".steps");
                }
            }
            uint exit;
            GetExitCodeProcess(child.Process,out exit);
            if(alert || exit!=(action=="Cancel"?1602u:0u) || !sent.Contains(start) || !passed)
                throw new InvalidOperationException("Wizard failed "+action+" with exit "+exit+". Check "+log);
            return events.ToArray();
        }
        finally
        {
            if(child.Process!=IntPtr.Zero) CloseHandle(child.Process);
            if(child.Thread!=IntPtr.Zero) CloseHandle(child.Thread);
            CloseDesktop(desk);
        }
    }
}
