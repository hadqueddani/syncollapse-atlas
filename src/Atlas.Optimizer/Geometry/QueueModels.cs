using Atlas.Core;
using Atlas.Infrastructure;
using Atlas.Optimizer.Geometry;

namespace Atlas.Optimizer;

public sealed partial class MediaQueue
{
    MeshExporter Exporter => geometry ?? new(store.Local,new(store.Local),store);

    public Task<MeshImport> AddModelsAsync(IEnumerable<string> sources, MeshRecipe recipe, CancellationToken ct,
        IProgress<WorkProgress>? progress = null, int priority = 0) => Task.Run(async () =>
    {
        recipe.Validate();
        var imports = new List<(string File,string Relative)>();
        var errors = new List<ImportProblem>();
        int skipped = 0;
        var seen = new HashSet<string>(RelativePath.Comparer);
        var reporter = new ProgressGate(progress);
        void Add(string path,string relative)
        {
            if (!GeometryEngine.CanRead(path) || !seen.Add(path)) { skipped++; return; }
            if (imports.Count >= 10000) throw new MediaException("mesh-limit");
            imports.Add((path,relative));
        }
        foreach (string item in sources)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if (Directory.Exists(item))
                {
                    var folder = SafeFileSystem.Root(item);
                    bool project = RelativePath.Comparer.Equals(ProjectPaths.UnityRoot(folder),folder);
                    foreach (var entry in SafeFileSystem.Walk(folder,ct,
                        issue => { if (errors.Count < 1000) errors.Add(new(issue.Path,issue.Code)); },
                        key => key.Split('/').Any(n => n is ".git" or ".svn" or ".hg" || n.StartsWith(".atlas-mesh-",StringComparison.Ordinal))
                            || project && ProjectPaths.Classify(key) is Location.Generated or Location.Library or Location.Temp or Location.Build))
                    {
                        if (!GeometryEngine.CanRead(entry.Relative)) continue;
                        Add(SafeFileSystem.Child(folder,entry.Relative),entry.Relative);
                    }
                }
                else Add(SafeFileSystem.ExistingFile(item),Path.GetFileName(item));
            }
            catch (Exception ex) when (SafeFileSystem.Recoverable(ex)) { errors.Add(new(item, MediaException.Reason(ex))); }
        }

        if (recipe.Regions.Length > 0 && imports.Count > 1) throw new MediaException("mesh-regions");
        var additions = new List<MeshJob>();
        var engine = new GeometryEngine();
        for (int i = 0; i < imports.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var (file,relative) = imports[i];
            reporter.Report("geometry",i,imports.Count,relative);
            try
            {
                var asset = await engine.ImportAsync(file,ct).ConfigureAwait(false);
                var input = MeshInput.From(asset,relative);
                if (input.Blocked != null) throw new MediaException(input.Blocked);
                if (input.MissingTextures) throw new MediaException("mesh-texture");
                var job = MeshJob.New(input,recipe,priority);
                job.Validate();
                additions.Add(job);
            }
            catch (Exception ex) when (SafeFileSystem.Recoverable(ex) || ex is MediaException or TimeoutException)
            { errors.Add(new(file,MediaException.Reason(ex))); }
        }
        ct.ThrowIfCancellationRequested();
        if (additions.Count > 0) AddReady(additions);
        reporter.Report("geometry",imports.Count,imports.Count,force:true);
        return new MeshImport(additions.ToArray(),errors.ToArray(),skipped);
    },ct);

    void AddReady(List<MeshJob> jobs)
    {
        lock (gate)
        {
            if (running) throw new MediaException("in-use");
            using var lease = transaction.Lease();
            if (store.ModelsPending().Length + jobs.Count > 10000) throw new MediaException("mesh-limit");
            store.SaveModels(jobs);
        }
    }

    public Task<MeshJob> QueueModelAsync(MeshInspection source, MeshRecipe recipe, CancellationToken ct, int priority = 0)
        => Task.Run(() =>
        {
            var item = MeshInput.From(source.Asset);
            if (item.Blocked != null) throw new MediaException(item.Blocked);
            if (item.MissingTextures) throw new MediaException("mesh-texture");
            var job = MeshJob.New(item,recipe,priority);
            job.Validate();
            MeshExporter.RequireFiles(source.Asset,ct);
            ct.ThrowIfCancellationRequested();
            AddReady([job]);
            return job;
        },ct);

    public Task<MeshJob> RetryModelAsync(string id,CancellationToken ct) => Task.Run(async () =>
    {
        var original = store.Model(id) ?? throw new MediaException("expired");
        if (original.Status is not (MediaStatus.Cancelled or MediaStatus.Failed or MediaStatus.Interrupted)) throw new MediaException("expired");
        var asset = await new GeometryEngine().ImportAsync(original.Source.Path,ct).ConfigureAwait(false);
        var item = MeshInput.From(asset,original.Source.Relative);
        if (item.Blocked != null) throw new MediaException(item.Blocked);
        if (item.MissingTextures) throw new MediaException("mesh-texture");
        if (original.Options.Regions.Length > 0 && !original.Source.Files.SequenceEqual(item.Files))
            throw new MediaException("changed");
        var job = MeshJob.New(item,original.Options,original.Priority);
        ct.ThrowIfCancellationRequested();
        AddReady([job]);
        return job;
    },ct);

    public Task EditModelsAsync(string[] ids, MeshRecipe? recipe, int? priority, bool remove, CancellationToken ct)
        => Task.Run(() =>
        {
            if (recipe?.Regions.Length > 0 && ids.Length > 1) throw new MediaException("mesh-regions");
            var keys = ids.ToHashSet();
            lock (gate)
            {
                if (running) throw new MediaException("in-use");
                using var lease = transaction.Lease();
                var jobs = store.ModelsPending().Where(x=>keys.Contains(x.Id)).ToArray();
                if (jobs.Length != keys.Count) throw new MediaException("expired");
                ct.ThrowIfCancellationRequested();
                if (remove) foreach (var job in jobs) store.RemoveModel(job.Id);
                else store.SaveModels(jobs.Select(job=>job with { Options = recipe ?? job.Options,
                    Priority = priority ?? job.Priority, Updated = Units.Now }));
            }
        },ct);

    public Task<MeshPlan> PlanModelsAsync(string[] ids, string root, bool keepFolders, CancellationToken ct)
        => Task.Run(() =>
        {
            var parent = SafeFileSystem.Root(root);
            if (ProjectPaths.UnityRoot(parent) != null || ProjectPaths.Reserved(parent,store.Local.Home)) throw new MediaException("unsafe");
            var keys = ids.ToHashSet();
            var jobs = store.ModelsPending().Where(x=>keys.Contains(x.Id)).ToArray();
            if (jobs.Length != keys.Count || jobs.Length == 0) throw new MediaException("expired");
            HashSet<string> taken = new(RelativePath.Comparer);
            for (int i = 0; i < jobs.Length; i++)
            {
                ct.ThrowIfCancellationRequested();
                var source = jobs[i].Source;
                var subfolder = keepFolders ? RelativePath.Parent(source.Relative) : "";
                string stem = Path.GetFileNameWithoutExtension(source.Path).TrimStart('.');
                if (stem.Length > 160) stem = stem[..160];
                stem = (stem.Length == 0 ? "Model" : stem) + " - Atlas";
                string leaf = subfolder == "" ? stem : subfolder + "/" + stem;
                for (int n = 1; ; n++)
                {
                    if (n > 10000) throw new MediaException("occupied");
                    var path = SafeFileSystem.Child(parent, n == 1 ? leaf : leaf + " (" + n + ")");
                    if (ProjectPaths.Reserved(path,store.Local.Home) || ProjectPaths.UnityRoot(path) != null) throw new MediaException("unsafe");
                    if (Path.Exists(path) || Path.Exists(path + ".meta") || !taken.Add(path)) continue;
                    jobs[i] = jobs[i] with { Destination = path };
                    break;
                }
            }
            return new MeshPlan(parent,jobs);
        },ct);
}
