using System.Diagnostics;
using Atlas.Core;

namespace Atlas.Infrastructure;

public sealed class LocalState
{
    public string Home { get; }
    public string Database => SafeFileSystem.Child(Home, "atlas.sqlite3");
    public string Recovery => SafeFileSystem.Child(Home, "Recovery");

    public LocalState(string home)
    {
        Home = SafeFileSystem.Root(home, false);
        Directory.CreateDirectory(Home);
        SafeFileSystem.Root(Home);
    }

    public static LocalState Default() => ForApplication(AppContext.BaseDirectory,
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

    public static LocalState ForApplication(string application, string profile)
    {
        var root = SafeFileSystem.Root(application);
        var marker = SafeFileSystem.Child(root, "portable.flag");
        var home = File.Exists(marker)
            ? SafeFileSystem.Child(root, "Data")
            : SafeFileSystem.Child(SafeFileSystem.Root(profile), "SYNCOLLAPSE/Atlas");
        return new LocalState(home);
    }

    readonly object gate = new();
    public void Log(string operation, Exception error)
    {
        try
        {
            var code = new string(operation.Where(x => char.IsAsciiLetterOrDigit(x) || x is '-' or '_').Take(32).ToArray());
            lock (gate)
            {
                var log = SafeFileSystem.Child(Home, "operations.log");
                if (File.Exists(log) && new FileInfo(log).Length > 2 * Units.MiB)
                    File.Move(log, SafeFileSystem.Child(Home, "operations.previous.log"), true);
                File.AppendAllText(log, $"{DateTime.UtcNow:O} {code} {error.GetType().Name} {error.HResult:X8}{Environment.NewLine}");
            }
        }
        catch (Exception ex) when (SafeFileSystem.Recoverable(ex)) { /* Logging must not mask the original error. */ }
    }
}

public sealed class ProgressGate(IProgress<WorkProgress>? sink, int intervalMs = 120)
{
    readonly Stopwatch watch = Stopwatch.StartNew();
    string? stage;
    public void Report(string step, long done, long? total = null, string item = "", long bytes = 0, bool force = false)
    {
        if (sink == null) return;
        lock (watch)
        {
            if (!force && step == stage && watch.ElapsedMilliseconds < intervalMs) return;
            stage = step;
            watch.Restart();
            sink.Report(new(step, done, total, item, bytes));
        }
    }
}
