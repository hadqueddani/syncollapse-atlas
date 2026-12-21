using System.Collections.Concurrent;
using Atlas.Core;
using Atlas.Infrastructure;
using Atlas.Storage;
using Atlas.Unity;

namespace Atlas.Analytics;

public sealed class DiagnosticService(AtlasDatabase db, ProjectProbe probe)
{
    public const string Problems = "checks", Opportunities = "optimize", Duplicates = "duplicates";

    public Task<int> CheckAsync(Project project, Preferences options, string topic, CancellationToken ct,
        IProgress<WorkProgress>? progress = null, bool reuseHashes = false) => Task.Run(async () =>
    {
        var actual = db.Get(project.Id);
        if (actual == null || actual.Root != project.Root || actual.ScannedUtc <= 0)
            throw new InvalidOperationException("Scan the project first.");
        var gate = new ProgressGate(progress);
        var settings = options.Validated();
        var root = SafeFileSystem.Root(actual.Root);
        gate.Report(topic, 0);
        try
        {
            if (topic == Duplicates) return await HashAsync(actual, ct, gate, reuseHashes).ConfigureAwait(false);
            var data = topic switch
            {
                Problems => CheckProject(actual, settings, ct),
                Opportunities => db.Opportunities(actual.Id, settings.LargeFileMiB * Units.MiB, ct),
                _ => throw new ArgumentOutOfRangeException(nameof(topic))
            };
            IEnumerable<Finding> Report()
            {
                int n = 0;
                foreach (var item in data)
                {
                    ct.ThrowIfCancellationRequested();
                    gate.Report(topic, ++n, item:item.Path);
                    yield return item;
                }
            }
            return db.SaveFindings(actual.Id, topic, actual.ScannedUtc, Report(), ct);
        }
        catch (Exception ex) when (ct.IsCancellationRequested && ex is not OperationCanceledException)
        { throw new OperationCanceledException("Cancelled.", ex, ct); }
    }, ct);

    IEnumerable<Finding> CheckProject(Project project, Preferences p, CancellationToken ct)
    {
        ProjectInfo? current;
        try { current = probe.Inspect(project.Root); }
        catch (Exception error) when (SafeFileSystem.Recoverable(error)) { current = null; }
        if (current == null || !current.HasAssets) yield return new("noAssets", "Assets", Severity.Error, Confidence.Confirmed);
        if (current == null || !current.HasSettings || current.Version.Length == 0)
            yield return new("noVersion","ProjectSettings/ProjectVersion.txt",Severity.Error,Confidence.Confirmed);
        foreach (var finding in PackageInspection.Check(project.Root)) yield return finding;
        bool git = current?.HasGit == true;
        if (git)
        {
            string? ignore = null, attributes = null;
            try
            {
                var path = SafeFileSystem.Child(project.Root, ".gitignore");
                if (File.Exists(path)) ignore = Streams.Text(path, 256 * 1024, true);
                path = SafeFileSystem.Child(project.Root, ".gitattributes");
                if (File.Exists(path)) attributes = Streams.Text(path, 256 * 1024, true);
            }
            catch (Exception error) when (SafeFileSystem.Recoverable(error)) { }
            if (ignore == null || !ignore.Split('\n').Any(line => line.Trim() is "Library/" or "/Library/" or "[Ll]ibrary/" or "/[Ll]ibrary/" or "Library"))
                yield return new("gitIgnore", ".gitignore", Severity.Warning, Confidence.Inferred);
            if (attributes == null || !attributes.Contains("filter=lfs",StringComparison.OrdinalIgnoreCase))
                yield return new("lfs", ".gitattributes", Severity.Information, Confidence.Inferred);
        }
        foreach (var item in db.IndexIssues(project.Id, project.Root.Length + 1, p.LargeFileMiB * Units.MiB,
            p.GitLimitMiB * Units.MiB, git, ct)) yield return item;
    }

    async Task<int> HashAsync(Project project, CancellationToken ct, ProgressGate progress, bool reuseHashes)
    {
        var failures = new ConcurrentQueue<Finding>();
        long count = 0, bytes = 0;
        var options = new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = 2 };
        foreach (var batch in db.HashCandidates(project.Id, ct).Where(f => !reuseHashes || f.Hash == null).Chunk(256))
        {
            await Parallel.ForEachAsync(Enumerable.Range(0, batch.Length), options, async (i, token) =>
            {
                var item = batch[i];
                try
                {
                    var expected = new Entry(item.Path, item.Bytes, item.ModifiedUtc);
                    SafeFileSystem.RequireUnchanged(project.Root, expected);
                    var path = SafeFileSystem.Child(project.Root, item.Path);
                    string hash = await Streams.HashAsync(path, token).ConfigureAwait(false);
                    SafeFileSystem.RequireUnchanged(project.Root, expected);
                    batch[i] = item with { Hash = hash };
                    Interlocked.Add(ref bytes, item.Bytes);
                }
                catch (Exception error) when (SafeFileSystem.Recoverable(error))
                {
                    batch[i] = item with { Hash = null };
                    failures.Enqueue(new("unreadable", item.Path, Severity.Warning, Confidence.Confirmed, Bytes:item.Bytes));
                }
                progress.Report(Duplicates, Interlocked.Increment(ref count), item:item.Path, bytes:Interlocked.Read(ref bytes));
            }).ConfigureAwait(false);
            db.StoreHashes(project.Id, batch, ct);
        }
        ct.ThrowIfCancellationRequested();
        return db.SaveFindings(project.Id, Duplicates, project.ScannedUtc, failures.Concat(db.HashGroups(project.Id,ct)), ct);
    }
}
