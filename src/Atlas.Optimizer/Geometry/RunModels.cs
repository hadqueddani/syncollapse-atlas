using Atlas.Core;
using Atlas.Infrastructure;
using Atlas.Optimizer.Geometry;

namespace Atlas.Optimizer;

public sealed partial class MediaQueue
{
    sealed class NotifyModel(Action<MeshProgress> forward) : IProgress<MeshProgress>
    {
        public void Report(MeshProgress value) => forward(value);
    }

    public Task<BatchSummary> RunModelsAsync(MeshPlan plan, IProgress<MeshEvent>? progress, CancellationToken ct) =>
        Task.Run(async () =>
        {
            ct.ThrowIfCancellationRequested();
            lock (gate)
            {
                if (running) throw new MediaException("in-use");
                running = true;
            }
            try
            {
                using var lease = transaction.Lease();
                using var journal = store.BeginBatch();
                plan.Claim(store.ModelsPending().ToDictionary(x=>x.Id));
                int finished = 0, failed = 0, cancelled = 0;
                long delta = 0, bytes = 0;
                foreach (var entry in plan.Jobs)
                {
                    if (ct.IsCancellationRequested) break;
                    using var item = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    while (!ct.IsCancellationRequested)
                    {
                        Task wait;
                        lock (gate)
                        {
                            if (!paused) { active.Add(entry.Id,item); break; }
                            wait = wake.Task;
                        }
                        try { await wait.WaitAsync(ct).ConfigureAwait(false); }
                        catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
                    }
                    try
                    {
                        if (ct.IsCancellationRequested) break;
                        var job = entry with { Batch = plan.Batch, Status = MediaStatus.Running, Updated = Units.Now };
                        store.SaveModels([job]);
                        progress?.Report(new(job.Id,0,"checking",Job:job));
                        try
                        {
                            var result = await GeometryEngine.RunAsync(() =>
                            {
                                var token = item.Token;
                                var path = job.Destination!;
                                var root = SafeFileSystem.Root(plan.Root);
                                var relative = Path.GetRelativePath(root,path);
                                if (SafeFileSystem.Child(root,relative) != path || ProjectPaths.UnityRoot(root) != null ||
                                    ProjectPaths.Reserved(path,store.Local.Home)) throw new MediaException("unsafe");
                                var imported = GeometryEngine.Read(job.Source.Path,token);
                                if (!imported.Sources.SequenceEqual(job.Source.Files)) throw new MediaException("changed");
                                progress?.Report(new(job.Id,8,"measuring"));
                                var review = GeometryEngine.Analyze(imported,token);
                                token.ThrowIfCancellationRequested();
                                var parent = Path.GetDirectoryName(path)!;
                                if (ProjectPaths.UnityRoot(parent) != null) throw new MediaException("unsafe");
                                Directory.CreateDirectory(parent);
                                var reporter = new NotifyModel(status => progress?.Report(
                                    new(job.Id,15 + status.Percent * 83 / 100,status.Stage,status.Level)));
                                return Exporter.Export(review,job.Options,path,job.Id,token,reporter, pending =>
                                {
                                    job = job with { Pending = pending, Updated = Units.Now };
                                    store.SaveModels([job]);
                                }, candidate =>
                                {
                                    job = job with { Status = MediaStatus.Publishing, Output = candidate, Updated = Units.Now };
                                    store.SaveModels([job]);
                                });
                            }, item.Token).ConfigureAwait(false);
                            job = job with { Output = result, Status = MediaStatus.Complete, Error = null };
                            finished++;
                            bytes += result.Bytes;
                            delta += job.Source.Bytes - result.Bytes;
                        }
                        catch (Exception ex) when (ex is not (OutOfMemoryException or Microsoft.Data.Sqlite.SqliteException))
                        {
                            var reason = MediaException.Reason(ex);
                            if (ex is OperationCanceledException) cancelled++;
                            else { failed++; store.Local.Log("mesh-"+reason,ex); }
                            job = job with { Error = reason, Output = null,
                                Status = ex is OperationCanceledException ? MediaStatus.Cancelled : MediaStatus.Failed };
                        }
                        job = job with { Updated = Units.Now, Pending = null };
                        store.SaveModels([job]);
                        progress?.Report(new(job.Id,100,"done",Job:job));
                    }
                    finally
                    {
                        lock (gate) { active.Remove(entry.Id); Signal(); }
                    }
                }
                store.TrimModels(store.ModelSettings().History);
                return new BatchSummary(finished,failed,cancelled,delta,bytes,plan.Jobs.Count-finished-failed-cancelled);
            }
            finally { lock (gate) { running = false; paused = false; Signal(); } }
        },CancellationToken.None);
}

public sealed partial class MediaTransaction
{
    async Task<int> RecoverModelsAsync(CancellationToken ct)
    {
        var interrupted = store.ModelsUnfinished();
        foreach (var job in interrupted)
        {
            ct.ThrowIfCancellationRequested();
            bool verified = false;
            try
            {
                if (job.Pending != null) MeshStage.Recover(job.Pending,state);
                if (job.Status == MediaStatus.Publishing && job.Output != null && Directory.Exists(job.Destination))
                {
                    var root = SafeFileSystem.Root(job.Destination!);
                    verified = true;
                    foreach (var file in job.Output.Files)
                    {
                        var path = SafeFileSystem.Child(root,RelativePath.ValidateName(file.Name));
                        if (!File.Exists(path) || new FileInfo(path).Length != file.Bytes ||
                            await Streams.HashAsync(path,ct).ConfigureAwait(false) != file.Sha256)
                        { verified = false; break; }
                    }
                }
            }
            catch (Exception ex) when (SafeFileSystem.Recoverable(ex) || ex is MediaException)
            { verified = false; state.Log("mesh-rescue",ex); }
            store.SaveModels([job with { Status = MediaStatus.Interrupted, Pending = null, Updated = Units.Now,
                Output = verified ? job.Output : null, Error = verified ? "published-check" : "interrupted" }]);
        }
        return interrupted.Length;
    }
}
