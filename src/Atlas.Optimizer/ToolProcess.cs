using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Atlas.Infrastructure;

namespace Atlas.Optimizer;

public sealed record ToolPair(string FFmpeg, string FFprobe, bool Bundled)
{
    public static ToolPair? Preferred(string? configured=null,string? application=null)
    {
        try { return Resolve(configured,application); }
        catch(Exception error) when(!string.IsNullOrWhiteSpace(configured) &&
            (SafeFileSystem.Recoverable(error) || error is MediaException))
        {
            return Resolve(null,application);
        }
    }

    public static ToolPair? Resolve(string? configured=null, string? application=null)
    {
        bool builtIn = string.IsNullOrWhiteSpace(configured);
        string extension = OperatingSystem.IsWindows() ? ".exe" : "";
        var path = builtIn ? SafeFileSystem.Child(SafeFileSystem.Root(application ?? AppContext.BaseDirectory),
            $"MediaKit/ffmpeg{extension}") : configured!;
        if (builtIn && !File.Exists(path)) return null;
        path = SafeFileSystem.ExistingFile(path);
        if (!Path.GetFileName(path).Equals("ffmpeg"+extension, StringComparison.OrdinalIgnoreCase)
            || ProjectPaths.UnityRoot(path)!=null)
            throw new MediaException("unsafe-tool");
        var probe = SafeFileSystem.ExistingFile(Path.Combine(Path.GetDirectoryName(path)!,"ffprobe"+extension));
        return new(path,probe,builtIn);
    }
}

public sealed record ToolResponse(int ExitCode, string Text, string Diagnostic)
{
    public void Require(string code)
    {
        if (ExitCode != 0)
        {
            string hint=Diagnostic.ToLowerInvariant() switch
            {
                var x when x.Contains("no space left") => "space",
                var x when x.Contains("permission denied") => "access",
                var x when x.Contains("invalid data found") || x.Contains("corrupt") => "corrupt",
                var x when x.Contains("unknown encoder") || x.Contains("decoder not found") => "unavailable",
                var x when x.Contains("not supported") || x.Contains("incompatible") => "unsupported",
                _ => code
            };
            throw new MediaException(hint,"exit "+ExitCode.ToString(CultureInfo.InvariantCulture));
        }
    }
}

/// <summary>All helper processes run with an argument list and bounded captured output. No shell or network URLs.</summary>
public sealed class ToolProcess
{
    readonly ConcurrentDictionary<int,Process> children = new();
    public int Active => children.Count;
    long completedTicks;
    internal (long Cpu,long Memory,int[] Ids) Usage()
    {
        lock(children)
        {
            long cpu=completedTicks,memory=0;
            foreach(var p in children.Values)
            {
                try {p.Refresh();cpu+=p.TotalProcessorTime.Ticks;memory+=p.WorkingSet64;}
                catch(Exception ex) when(ex is InvalidOperationException or System.ComponentModel.Win32Exception){ }
            }
            return (cpu,memory,children.Keys.ToArray());
        }
    }

    public async Task<ToolResponse> RunAsync(string executable, IEnumerable<string> args, CancellationToken ct,
        TimeSpan? timeout = null, Action<string>? progress = null,
        Func<Stream,CancellationToken,Task>? read = null, int maximum = 1024*1024)
    {
        ct.ThrowIfCancellationRequested();
        var full = SafeFileSystem.ExistingFile(executable);
        var start=new ProcessStartInfo(full)
        {
            WorkingDirectory=Path.GetDirectoryName(full)!, UseShellExecute=false, CreateNoWindow=true,
            RedirectStandardOutput=true, RedirectStandardError=true, RedirectStandardInput=true,
            StandardErrorEncoding=Encoding.UTF8, StandardOutputEncoding=Encoding.UTF8
        };
        start.Environment.Remove("FFREPORT");
        start.Environment.Remove("AV_LOG_FORCE_COLOR");
        start.Environment["AV_LOG_FORCE_NOCOLOR"]="1";
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var p = new Process { StartInfo=start };
        if(!p.Start()) throw new MediaException("engine");
        int id = p.Id;
        children.TryAdd(id,p);
        void Kill()
        {
            try { if(!p.HasExited) p.Kill(true); }
            catch (Exception ex) when(ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
            {
                try { if (!p.HasExited) p.Kill(); }
                catch (Exception x) when (x is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            }
        }
        using var lifetime=CancellationTokenSource.CreateLinkedTokenSource(ct);
        if(timeout.HasValue) lifetime.CancelAfter(timeout.Value);
        var token=lifetime.Token;
        using var registration=token.Register(Kill);
        string data="";
        async Task DrainOutput()
        {
            try
            {
                if(read!=null) await read(p.StandardOutput.BaseStream,token).ConfigureAwait(false);
                else data=await Capture(p.StandardOutput,maximum,progress,token).ConfigureAwait(false);
            }
            catch { Kill(); throw; }
        }
        try
        {
            p.StandardInput.Close();
            var error=Capture(p.StandardError,8192,null,token);
            await Task.WhenAll(DrainOutput(),error,p.WaitForExitAsync(token)).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            return new(p.ExitCode,data,await error.ConfigureAwait(false));
        }
        catch(Exception) when(ct.IsCancellationRequested){throw new OperationCanceledException(ct);}
        catch(Exception) when(token.IsCancellationRequested){throw new TimeoutException();}
        finally
        {
            Kill();
            if(!p.HasExited) await p.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            lock(children)
            {
                try{completedTicks+=p.TotalProcessorTime.Ticks;}
                catch(Exception ex) when(ex is InvalidOperationException or System.ComponentModel.Win32Exception){ }
                children.TryRemove(id,out _);
            }
        }
    }

    static async Task<string> Capture(StreamReader reader, int limit, Action<string>? line, CancellationToken ct)
    {
        var sb=new StringBuilder();
        var buffer=new char[4096];
        int n;
        while ((n=await reader.ReadAsync(buffer.AsMemory(),ct).ConfigureAwait(false))>0)
        {
            if(line==null)
            {
                if(sb.Length<limit) sb.Append(buffer,0,Math.Min(n,limit-sb.Length));
                continue;
            }
            for(int i=0;i<n;i++)
            {
                if(buffer[i]=='\n')
                {
                    line(sb.ToString().TrimEnd('\r'));
                    sb.Clear();
                }
                else if(sb.Length<1024) sb.Append(buffer[i]);
            }
        }
        return sb.ToString();
    }
}
