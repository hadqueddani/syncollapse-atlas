using Atlas.Core;
using Atlas.Infrastructure;
using Atlas.Storage;

namespace Atlas.Analytics;

public sealed record CleanupFile(string Path, long Size, long Modified, string Hash)
{
    public Entry Expected => new(Path, Size, Modified);
    public string Display => $"{Units.Size(Size),12}    {Path}";
}

public sealed record CleanupPlan(string Key, long Project, string Root, long Scanned, string Folder, CleanupFile[] Files)
{
    public long Bytes => Files.Sum(x => x.Size);
}

public sealed record RecoveryPlan(OperationRecord Record, CleanupPlan Plan, int[] Payloads)
{
    public long Bytes => Payloads.Sum(i => Plan.Files[i].Size);
}

public sealed class RecoveryService(AtlasDatabase db, LocalState state)
{
    public const int MaxFiles = 2000;
    public static IReadOnlyList<string> Allowed { get; } = Array.AsReadOnly(new[] { "Temp", "Logs", "Library/ShaderCache", "obj" });
    public Task<CleanupPlan> PrepareAsync(Project source, string folder, CancellationToken ct, IProgress<WorkProgress>? progress = null)
        => Task.Run(async () =>
        {
            if (!Allowed.Contains(folder)) throw new InvalidDataException("Only designated generated folders can be reviewed.");
            ValidateProject(source);
            var files = new List<CleanupFile>();
            var gate = new ProgressGate(progress);
            int offset = 0;
            do
            {
                ct.ThrowIfCancellationRequested();
                var query = new FileQuery(folder, true, Scope:Scope.Generated, Sort:FileOrder.Size, Descending:true, Offset:offset, Limit:500);
                var batch = db.Files(source.Id, query, ct);
                foreach (var row in batch.Items)
                {
                    if (files.Count >= MaxFiles) break;
                    if (!RecoveryRules.Eligible(row.Path) || !AssetRules.Cache(row.Path)) continue;
                    string path = SafeFileSystem.Child(source.Root, row.Path);
                    var entry = new Entry(row.Path, row.Bytes, row.ModifiedUtc);
                    SafeFileSystem.RequireUnchanged(source.Root, entry);
                    var hash = await Streams.HashAsync(path, ct).ConfigureAwait(false);
                    SafeFileSystem.RequireUnchanged(source.Root, entry);
                    files.Add(new(row.Path, row.Bytes, row.ModifiedUtc, hash));
                    gate.Report("review", files.Count, Math.Min(MaxFiles,batch.Total), row.Path);
                }
                if (!batch.More || files.Count >= MaxFiles) break;
                offset += batch.Items.Count;
            } while (true);
            return new CleanupPlan(Guid.NewGuid().ToString("N"), source.Id, source.Root, source.ScannedUtc, folder, files.ToArray());
        }, ct);

    void ValidateProject(Project source)
    {
        var active = db.Get(source.Id);
        if (active?.Root != source.Root || source.ScannedUtc != active.ScannedUtc || source.ScannedUtc == 0)
            throw new InvalidOperationException("The index changed. Prepare a new review.");
        var root = SafeFileSystem.Root(source.Root);
        SafeFileSystem.Separate(root, state.Home);
        if (SafeFileSystem.EditorActive(root)) throw new IOException("Close Unity before moving generated files.");
    }

    static void Validate(CleanupPlan plan, long project)
    {
        if (plan.Project != project || !Guid.TryParseExact(plan.Key, "N", out _) || !Allowed.Contains(plan.Folder) ||
            plan.Files is not { Length: > 0 and <= MaxFiles }) throw new InvalidDataException("Invalid recovery batch.");
        var keys = new HashSet<string>(RelativePath.Comparer);
        foreach (var item in plan.Files)
        {
            if (item == null || RelativePath.Validate(item.Path) != item.Path || !RecoveryRules.Eligible(item.Path) ||
                !item.Path.StartsWith(plan.Folder + "/", StringComparison.Ordinal) || !keys.Add(item.Path) ||
                !AssetRules.Cache(item.Path) || item.Hash is not { Length: 64 } || !item.Hash.All(char.IsAsciiHexDigit) ||
                item.Modified <= 0 || item.Modified > DateTime.MaxValue.Ticks || item.Size < 0)
                throw new InvalidDataException("Untrusted recovery item.");
        }
    }

    public Task<OperationRecord> QuarantineAsync(Project project, CleanupPlan plan, bool confirmed, CancellationToken ct,
        IProgress<WorkProgress>? progress = null) => Task.Run(async () =>
    {
        if (!confirmed) throw new InvalidOperationException("Explicit confirmation required.");
        Validate(plan, project.Id);
        ValidateProject(project);
        if (plan.Root != project.Root || plan.Scanned != project.ScannedUtc) throw new InvalidOperationException("Review has expired.");
        foreach (var item in plan.Files)
        {
            ct.ThrowIfCancellationRequested();
            SafeFileSystem.RequireUnchanged(project.Root, item.Expected);
        }
        Directory.CreateDirectory(state.Recovery);
        var store = SafeFileSystem.NewDirectory(state.Recovery, plan.Key);
        var record = new OperationRecord(plan.Key, project.Id, Units.Now, "cleanup", store, "quarantining", plan.Bytes, plan.Files.Length, plan.Folder);
        db.Record(record);
        var gate = new ProgressGate(progress);
        try
        {
            Directory.CreateDirectory(store);
            Streams.AtomicJson(SafeFileSystem.Child(store, "batch.json"), plan);
            // Complete and verify all copies before a single source path is removed.
            for (int i = 0; i < plan.Files.Length; i++)
            {
                ct.ThrowIfCancellationRequested();
                var file = plan.Files[i];
                var input = SafeFileSystem.Child(project.Root, file.Path);
                var output = Payload(store, i);
                var result = await Streams.CopyNewAsync(input, output + ".partial", ct).ConfigureAwait(false);
                if (result.Hash != file.Hash || result.Size != file.Size ||
                    await Streams.HashAsync(output + ".partial", ct).ConfigureAwait(false) != file.Hash)
                    throw new IOException("Recovery copy verification failed. Refresh the index.");
                File.Move(output + ".partial", output);
                gate.Report("quarantine", i + 1, plan.Files.Length * 2, file.Path);
            }
            ValidateProject(project);
            for (int i = 0; i < plan.Files.Length; i++)
            {
                ct.ThrowIfCancellationRequested();
                var file = plan.Files[i];
                SafeFileSystem.RequireUnchanged(project.Root, file.Expected);
                var input = SafeFileSystem.Child(project.Root, file.Path);
                using var locked = new FileStream(input, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
                    16384, FileOptions.SequentialScan | FileOptions.Asynchronous);
                var current = Convert.ToHexStringLower(await System.Security.Cryptography.SHA256.HashDataAsync(locked, ct));
                if (current != file.Hash || !File.Exists(Payload(store,i))) throw new IOException("File changed after review.");
                ct.ThrowIfCancellationRequested();
                File.Delete(input);
                gate.Report("quarantine", plan.Files.Length + i + 1, plan.Files.Length * 2, file.Path);
            }
            record = record with { Status = "quarantined" };
            db.Record(record);
            return record;
        }
        catch (Exception ex)
        {
            state.Log("quarantine",ex);
            db.Record(record with { Status = ex is OperationCanceledException ? "interrupted" : "failed" });
            throw;
        }
    }, ct);

    static string Payload(string store, int i) => SafeFileSystem.Child(store, i.ToString("D5") + ".payload");

    public RecoveryPlan Review(long project, string key)
    {
        var record = db.Operation(key);
        if (record is not { Type:"cleanup" } || record.Project != project || !Guid.TryParseExact(key,"N",out _))
            throw new InvalidDataException("Unknown batch.");
        string store = SafeFileSystem.Child(SafeFileSystem.Root(state.Recovery),key);
        if (record.Location != store) throw new InvalidDataException("Unexpected recovery location.");
        var plan = Streams.ReadJson<CleanupPlan>(SafeFileSystem.Child(store, "batch.json"), 64 * Units.MiB);
        Validate(plan,project);
        if (key != plan.Key) throw new InvalidDataException("Invalid batch identifier.");
        return new(record, plan, Enumerable.Range(0, plan.Files.Length).Where(i => File.Exists(Payload(store,i))).ToArray());
    }

    public Task ApplyAsync(Project project, RecoveryPlan review, bool purge, bool confirmed, CancellationToken ct,
        IProgress<WorkProgress>? progress = null) => Task.Run(async () =>
    {
        if (!confirmed) throw new InvalidOperationException("Explicit confirmation required.");
        var fresh = Review(project.Id,review.Record.Key);
        if (!fresh.Payloads.SequenceEqual(review.Payloads) || !fresh.Plan.Files.SequenceEqual(review.Plan.Files))
            throw new IOException("Recovery contents changed. Review them again.");
        if (!purge) ValidateProject(project);
        var record = fresh.Record;
        var gate = new ProgressGate(progress);
        var store = record.Location;
        db.Record(record with { Status = purge ? "purging" : "restoring" });
        try
        {
            int n = 0;
            foreach (int i in fresh.Payloads)
            {
                ct.ThrowIfCancellationRequested();
                var file = fresh.Plan.Files[i];
                var input = Payload(store,i);
                if (await Streams.HashAsync(input,ct).ConfigureAwait(false) != file.Hash)
                    throw new InvalidDataException("Corrupt recovery payload.");
                if (purge)
                {
                    ct.ThrowIfCancellationRequested();
                    File.Delete(input);
                }
                else
                {
                    var output = SafeFileSystem.Child(project.Root,file.Path);
                    if (File.Exists(output))
                    {
                        if (await Streams.HashAsync(output, ct).ConfigureAwait(false) != file.Hash)
                            throw new IOException("A newer file occupies the recovery destination. No files were overwritten.");
                    }
                    else
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
                        output = SafeFileSystem.Child(project.Root,file.Path);
                        var pending = Path.Combine(Path.GetDirectoryName(output)!, $".atlas-{Guid.NewGuid():N}.pending");
                        var result = await Streams.CopyNewAsync(input,pending,ct).ConfigureAwait(false);
                        if (result.Hash != file.Hash || await Streams.HashAsync(pending,ct).ConfigureAwait(false) != file.Hash)
                            throw new IOException("Recovery verification failed.");
                        File.SetLastWriteTimeUtc(pending, new(file.Modified,DateTimeKind.Utc));
                        ct.ThrowIfCancellationRequested();
                        File.Move(pending,output);
                    }
                }
                gate.Report("recover",++n,fresh.Payloads.Length,file.Path);
            }
            db.Record(record with { Status = purge ? "purged" : "restored" });
        }
        catch (Exception error)
        {
            state.Log("recover",error);
            db.Record(record with { Status = error is OperationCanceledException ? "interrupted" : "failed" });
            throw;
        }
    }, ct);
}
