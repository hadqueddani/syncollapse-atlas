using System.Diagnostics;
using System.Text;
using Atlas.Core;
using Atlas.Infrastructure;

namespace Atlas.VersionControl;

internal sealed record Output(string Text, bool Truncated, int Exit);

public sealed class GitFailure(string reason, int exitCode) : IOException(reason)
{
    public int ExitCode { get; } = exitCode;
}

internal sealed class GitProcess(string root, string executable)
{
    internal static string Included => Path.Combine(AppContext.BaseDirectory,"GitKit","bin","git.exe");

    public static string Locate(string configured)
    {
        var name = OperatingSystem.IsWindows() ? "git.exe" : "git";
        string[] candidates = !string.IsNullOrWhiteSpace(configured) ? [configured] : OperatingSystem.IsWindows() ?
            [Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"Git","cmd",name),
             Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","Git","cmd",name),
             Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),"Git","cmd",name),Included] :
            ["/usr/bin/git","/usr/local/bin/git","/opt/homebrew/bin/git"];
        foreach (var file in candidates)
        {
            if (!Path.GetFileName(file).Equals(name, RelativePath.Comparison) || !Path.IsPathFullyQualified(file)) continue;
            var full = SafeFileSystem.Root(Path.GetDirectoryName(file)!, false);
            if (File.Exists(Path.Combine(full,name))) return SafeFileSystem.ExistingFile(file);
        }
        throw new FileNotFoundException("Git is unavailable. Select the Git executable in Settings.");
    }

    const int LogLimit = 32768;
    public async Task<Output> ExecuteAsync(string[] args, CancellationToken ct, int limit = 1024 * 1024,
        bool network = false, bool optional = false, bool allowTruncated = false)
    {
        ct.ThrowIfCancellationRequested();
        var info = StartInfo(args,network);
        using var process = new Process { StartInfo = info };
        if (!process.Start()) throw new IOException("Could not start Git.");
        process.StandardInput.Close();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(network ? 10 : 2));
        return await ReadText(process,timeout,ct,limit,optional,allowTruncated).ConfigureAwait(false);
    }

    ProcessStartInfo StartInfo(string[] args,bool network)
    {
        var info = new ProcessStartInfo(SafeFileSystem.ExistingFile(executable))
        {
            WorkingDirectory = SafeFileSystem.Root(root), UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var key in info.Environment.Keys.Where(x => x.StartsWith("GIT_",StringComparison.OrdinalIgnoreCase)).ToArray())
            info.Environment.Remove(key);
        if(OperatingSystem.IsWindows() && RelativePath.Comparer.Equals(info.FileName,Included))
        {
            var location=Path.GetDirectoryName(info.FileName)!;
            info.Environment["GIT_EXEC_PATH"]=location;
            info.Environment["PATH"]=location+Path.PathSeparator+Environment.SystemDirectory+
                Path.PathSeparator+Path.Combine(Environment.SystemDirectory,"OpenSSH");
        }
        info.Environment["GIT_TERMINAL_PROMPT"] = "0";
        info.Environment["GCM_INTERACTIVE"] = "Never";
        info.Environment["GIT_OPTIONAL_LOCKS"] = "0";
        info.Environment["GIT_NO_LAZY_FETCH"] = "1";
        info.Environment["GIT_ALLOW_PROTOCOL"] = network ? "https:ssh:file" : "";
        info.Environment["LC_ALL"] = "C";
        if (!network) info.Environment["GIT_LFS_SKIP_SMUDGE"] = "1";
        string[] common = ["--no-pager","--literal-pathspecs","-c","core.fsmonitor=false","-c","core.quotePath=false",
            "-c","color.ui=false","-c","log.showSignature=false","-c","maintenance.auto=false","-c","gc.auto=0",
            "-c","remote.origin.mirror=false","-c","push.followTags=false","-c","push.recurseSubmodules=no",
            "-c","fetch.prune=false","-c","fetch.pruneTags=false","-c","fetch.recurseSubmodules=false"];
        foreach (var item in common.Concat(args)) info.ArgumentList.Add(item);
        return info;
    }

    static async Task<Output> ReadText(Process process,CancellationTokenSource timeout,CancellationToken ct,int limit,
        bool optional,bool allowTruncated)
    {
        var output = Capture(process.StandardOutput, limit, timeout.Token);
        var error = Capture(process.StandardError, LogLimit, timeout.Token);
        try
        {
            await Task.WhenAll(process.WaitForExitAsync(timeout.Token),output,error).WaitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree:true); }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            ct.ThrowIfCancellationRequested();
            if (timeout.IsCancellationRequested) throw new IOException("Git timed out. Check the repository before retrying.");
            throw;
        }
        var (text,truncated) = await output.ConfigureAwait(false);
        if (!optional && process.ExitCode != 0)
            throw new GitFailure(Explain((await error.ConfigureAwait(false)).Value),process.ExitCode);
        if (!allowTruncated && truncated) throw new InvalidDataException("Git output exceeds the inspection limit.");
        return new(text,truncated,process.ExitCode);
    }

    // A binary command shares the same trusted executable, root, environment and network isolation.
    // Killing a blocked reader on cancellation unblocks both Windows anonymous pipes.
    public async Task PipeAsync(string[] args,Action<Stream,Stream,CancellationToken> transfer,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var process=new Process {StartInfo=StartInfo(args,false)};
        if(!process.Start())throw new IOException("Could not start Git.");
        void Stop()
        {
            try{if(!process.HasExited)process.Kill(true);}
            catch(Exception e) when(e is InvalidOperationException or System.ComponentModel.Win32Exception){}
        }
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(30));
        using var cancel=timeout.Token.Register(Stop);
        var error=Capture(process.StandardError,LogLimit,CancellationToken.None);
        try
        {
            await Task.Run(()=>
            {
                using var data=new BufferedStream(process.StandardOutput.BaseStream,64*1024);
                transfer(process.StandardInput.BaseStream,data,timeout.Token);
                process.StandardInput.Close();
                if(data.ReadByte()!=-1)throw new InvalidDataException("Unexpected data after the Git response.");
            },timeout.Token).ConfigureAwait(false);
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            var stderr=await error.ConfigureAwait(false);
            if(process.ExitCode!=0)throw new GitFailure(Explain(stderr.Value),process.ExitCode);
        }
        catch
        {
            Stop();
            try{await error.ConfigureAwait(false);}catch(IOException){}
            ct.ThrowIfCancellationRequested();
            if(timeout.IsCancellationRequested)throw new IOException("Git timed out during inspection.");
            throw;
        }
    }

    static async Task<(string Value, bool Truncated)> Capture(StreamReader reader, int limit, CancellationToken ct)
    {
        var text = new StringBuilder();
        var buffer = new char[16384];
        int read;
        bool truncated = false;
        while ((read = await reader.ReadAsync(buffer,ct).ConfigureAwait(false)) > 0)
        {
            int n = Math.Min(read, limit - text.Length);
            text.Append(buffer,0,n);
            truncated |= n < read;
        }
        return (text.ToString(),truncated);
    }

    // Neither remote URLs nor stderr are written to logs, exceptions or settings.
    static string Explain(string error)
    {
        bool Has(string value) => error.Contains(value,StringComparison.OrdinalIgnoreCase);
        if (Has("would be overwritten")) return "Git found a local file in the way. Protect local and ignored files before pulling.";
        if (Has("non-fast-forward") || Has("rejected") || Has("fast-forward")) return "Git refused the update. Review divergence before retrying.";
        if (Has("authentication") || Has("permission denied") || Has("read Username")) return "Git authentication failed. Check your external credential manager.";
        if (Has("identity unknown") || Has("email address")) return "Set your Git author name and email externally before committing.";
        if (Has("index.lock")) return "The Git index is locked. Check for another Git operation.";
        if (Has("dubious ownership")) return "Git rejected repository ownership. Check it outside Atlas.";
        if (Has("no such remote") || Has("remote repository") || Has("couldn't find remote ref")) return "Check the origin remote, branch, access and connectivity.";
        if (Has("not a git repository")) return "The selected directory is no longer a Git worktree.";
        if (Has("signing failed") || Has("failed to sign")) return "The configured Git signing tool could not sign this commit.";
        return "Git could not complete the command. Check the repository, configuration, hooks and credentials in Git.";
    }
}
