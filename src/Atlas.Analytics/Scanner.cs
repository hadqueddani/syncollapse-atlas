using System.Diagnostics;
using Atlas.Core;
using Atlas.Infrastructure;
using Atlas.Storage;
using Atlas.Unity;

namespace Atlas.Analytics;

/// <summary>Enumerate metadata once, parse changed files in bounded batches, then atomically publish.</summary>
public sealed class Scanner(AtlasDatabase db, SerializationReader serialized, ProjectProbe probe)
{
    const int BatchSize = 384;
    // Bound retained GUID sets by source length as well as file count. Oversized files stream alone.
    const long SerializedBudget = 12 * Units.MiB;
    sealed class Counter
    {
        public long Bytes, Count;
        public void Add(long size, long files = 1) { Bytes = checked(Bytes + size); Count += files; }
    }

    public Task<ScanSummary> ScanAsync(Project project, CancellationToken ct, IProgress<WorkProgress>? progress = null,
        bool rebuild = false) => Task.Run(() => Scan(project, ct, progress, rebuild), ct);

    ScanSummary Scan(Project project, CancellationToken ct, IProgress<WorkProgress>? progress, bool rebuild)
    {
        var watch = Stopwatch.StartNew();
        var root = SafeFileSystem.Root(project.Root);
        var previous = db.Get(project.Id);
        if (previous?.Root != root) throw new InvalidOperationException("Select the project again.");
        var info = probe.Inspect(root);
        db.Register(info);
        var gate = new ProgressGate(progress);
        gate.Report("scan", 0);
        long count = 0, bytes = 0, generated = 0, reused = 0, modified = info.ModifiedUtc;
        var directories = new Dictionary<string, Counter>(StringComparer.Ordinal) { [""] = new() };
        var categories = Enum.GetValues<AssetKind>().ToDictionary(k => k, _ => new Counter());
        using var writer = db.BeginIndex(project.Id);
        var pending = new List<Entry>(BatchSize);
        long serializedBytes = 0;
        var parallel = new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 3, 1, 4), CancellationToken = ct };
        var readings = new AssetEvidence?[BatchSize];
        void Flush()
        {
            if (pending.Count == 0) return;
            Parallel.For(0, pending.Count, parallel, i =>
            {
                var item = pending[i];
                readings[i] = serialized.Read(root, item, ct);
            });
            for (int i = 0; i < pending.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var item = pending[i];
                var data = readings[i]!;
                writer.Put(new(item.Relative, item.Bytes, item.Utc, AssetRules.Classify(item.Relative),
                    AssetRules.OriginOf(item.Relative), data.Guid, Hash: data.Hash, ReadIssue: data.Issue), data.References);
                readings[i] = null;
            }
            pending.Clear();
            serializedBytes = 0;
        }

        foreach (var entry in SafeFileSystem.Walk(root, ct, issue =>
        {
            if (issue.Path == "") throw new IOException("Unable to read the project folder.");
            writer.Problem(issue);
        }, includeDirectories: true))
        {
            if (entry.Directory)
            {
                directories.TryAdd(entry.Relative, new Counter());
                continue;
            }
            var key = entry.Relative;
            count++;
            bytes = checked(bytes + entry.Bytes);
            if (AssetRules.Cache(key)) generated += entry.Bytes;
            else if (AssetRules.OriginOf(key) == Origin.Source) modified = Math.Max(modified, entry.Utc);
            directories[RelativePath.Parent(key)].Add(entry.Bytes);
            categories[AssetRules.Classify(key)].Add(entry.Bytes);
            if (writer.Visit(key, entry.Bytes, entry.Utc, rebuild || previous.ScannedUtc == 0)) reused++;
            else
            {
                var weight = AssetRules.OriginOf(key) == Origin.Source && AssetRules.CanSerialize(key) ? entry.Bytes : 0;
                if (weight > SerializedBudget - serializedBytes) Flush();
                pending.Add(entry);
                serializedBytes += weight;
                if (pending.Count == BatchSize || serializedBytes >= SerializedBudget) Flush();
            }
            gate.Report("scan", count, item: key, bytes: bytes);
        }
        Flush();
        ct.ThrowIfCancellationRequested();
        var top = new List<Slice>();
        var loose = directories[""];
        if (loose.Count > 0) top.Add(new("", loose.Bytes, loose.Count, ""));
        foreach (var folder in directories.Keys.OrderDescending(StringComparer.Ordinal))
        {
            ct.ThrowIfCancellationRequested();
            if (folder == "") continue;
            var current = directories[folder];
            var parent = RelativePath.Parent(folder);
            var part = new Slice(folder, current.Bytes, current.Count, folder);
            if (parent == "") top.Add(part);
            else directories[parent].Add(current.Bytes, current.Count);
            writer.Folder(part);
        }
        var split = categories.Where(k => k.Value.Count > 0).Select(k => new Slice(k.Key.ToString(), k.Value.Bytes, k.Value.Count))
            .OrderByDescending(s => s.Bytes).ToList();
        var summary = new ScanSummary(0, project.Id, Units.Now, bytes, count, generated, reused, watch.ElapsedMilliseconds, 0, split,
            top.OrderByDescending(x => x.Bytes).Take(1024).ToList());
        var result = writer.Publish(summary, modified, ct);
        gate.Report("scan", count, count, bytes: bytes, force: true);
        return result;
    }
}
