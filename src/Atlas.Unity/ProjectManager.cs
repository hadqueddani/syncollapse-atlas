using System.Diagnostics;
using Atlas.Core;
using Atlas.Infrastructure;

namespace Atlas.Unity;

public sealed class ProjectManager(IProjectCatalog catalog, ProjectProbe probe, EditorLocator locator, LocalState state)
{
    public Project Register(string root)
    {
        var info = probe.Inspect(root);
        SafeFileSystem.Separate(state.Home, info.Root);
        // The installed sample and package are inputs for copying, never editable projects.
        SafeFileSystem.Separate(AppContext.BaseDirectory, info.Root);
        return catalog.Register(info);
    }

    public void Launch(Project project, string customEditorRoot)
    {
        var info = probe.Inspect(project.Root);
        if (info.Version != project.Info.Version) throw new InvalidOperationException("Project version changed. Refresh the catalog.");
        if (SafeFileSystem.EditorActive(info.Root)) throw new IOException("Project appears to be open.");
        using var process = Process.Start(locator.Prepare(info, customEditorRoot))
            ?? throw new IOException("Unity did not start.");
        catalog.RecordOpen(project.Id, Units.Now);
    }

    public Project Rename(Project project, string name)
    {
        var root = RequireClosed(project);
        var parent = Path.GetDirectoryName(root) ?? throw new InvalidDataException("A volume cannot be renamed.");
        var target = SafeFileSystem.NewDirectory(parent, name);
        foreach (var other in catalog.Projects().Concat(catalog.Projects(archived:true)))
        {
            if (other.Id == project.Id) continue;
            SafeFileSystem.Separate(other.Root,root);
            SafeFileSystem.Separate(other.Root,target);
        }
        var journal = SafeFileSystem.Child(state.Home, $"rename-{project.Id}.json");
        SafeFileSystem.RequireVacant(journal);
        Streams.AtomicJson(journal, new RenameRecord(project.Id, root, target));
        try
        {
            Directory.Move(root, target);
            try { catalog.Relocate(project.Id, probe.Inspect(target)); }
            catch { Directory.Move(target, root); throw; }
        }
        finally
        {
            if (Directory.Exists(root) || catalog.Get(project.Id)?.Root == target) File.Delete(journal);
        }
        return catalog.Get(project.Id)!;
    }

    // Only repair Atlas's catalog pointer. Do not move project data on startup.
    public int RecoverRenames()
    {
        int pending = 0;
        foreach (var path in Directory.EnumerateFiles(state.Home, "rename-*.json"))
        {
            try
            {
                var log = Streams.ReadJson<RenameRecord>(SafeFileSystem.ExistingFile(path));
                var current = catalog.Get(log.Id);
                if (current == null || Path.GetDirectoryName(log.From) != Path.GetDirectoryName(log.To)) { pending++; continue; }
                if (current.Root == log.From && !Directory.Exists(log.From) && Directory.Exists(log.To))
                    catalog.Relocate(log.Id, probe.Inspect(log.To));
                else if (current.Root != log.To && !(current.Root == log.From && Directory.Exists(log.From))) { pending++; continue; }
                File.Delete(path);
            }
            catch (Exception ex) when (SafeFileSystem.Recoverable(ex) || ex is System.Text.Json.JsonException)
            { state.Log("renameRecovery", ex); pending++; }
        }
        return pending;
    }

    public Task<Project> DuplicateAsync(Project source, string parent, string name, CancellationToken ct,
        IProgress<WorkProgress>? progress = null)
    {
        ct.ThrowIfCancellationRequested();
        return CopyProjectAsync(RequireClosed(source),parent,name,ct,progress);
    }

    public Task<Project> CopySampleAsync(string parent,string name,CancellationToken ct,IProgress<WorkProgress>? progress=null)
    {
        ct.ThrowIfCancellationRequested();
        var installation=SafeFileSystem.Root(AppContext.BaseDirectory);
        var root=SafeFileSystem.Root(SafeFileSystem.Child(installation,"Extras/Signal Harbor"));
        if (!probe.Inspect(root).Complete) throw new InvalidDataException("The installed sample is incomplete.");
        if (SafeFileSystem.EditorActive(root)) throw new IOException("Close the sample project first.");
        SafeFileSystem.Separate(installation,SafeFileSystem.NewDirectory(parent,name));
        return CopyProjectAsync(root,parent,name,ct,progress);
    }

    async Task<Project> CopyProjectAsync(string root,string parent,string name,CancellationToken ct,IProgress<WorkProgress>? progress)
    {
        var target = SafeFileSystem.NewDirectory(parent, name);
        SafeFileSystem.Separate(root, target);
        SafeFileSystem.Separate(state.Home, target);
        SafeFileSystem.Separate(AppContext.BaseDirectory, target);
        foreach (var item in catalog.Projects().Concat(catalog.Projects(archived:true)))
            SafeFileSystem.Separate(item.Root,target);
        var staging = SafeFileSystem.NewDirectory(parent, $".atlas-copy-{Guid.NewGuid():N}.partial");
        Directory.CreateDirectory(staging);
        long bytes = 0, files = 0;
        var gate = new ProgressGate(progress);
        var original = new List<Entry>();
        bool Skip(string key) => SkipDuplicate(root, key);
        try
        {
            foreach (var item in SafeFileSystem.Walk(root, ct, skip: Skip, includeDirectories: true))
            {
                original.Add(item);
                var output = SafeFileSystem.Child(staging, item.Relative);
                if (item.Directory) { Directory.CreateDirectory(output); continue; }
                string input = SafeFileSystem.Child(root, item.Relative);
                var copied = await Streams.CopyNewAsync(input, output, ct,
                    n => gate.Report("duplicate", files, null, item.Relative, bytes + n)).ConfigureAwait(false);
                SafeFileSystem.RequireUnchanged(root, item);
                if (copied.Size != item.Bytes || await Streams.HashAsync(output, ct).ConfigureAwait(false) != copied.Hash)
                    throw new IOException("Copy verification failed.");
                File.SetLastWriteTimeUtc(output, new DateTime(item.Utc, DateTimeKind.Utc));
                files++;
                bytes += copied.Size;
                gate.Report("duplicate", files, null, item.Relative, bytes);
            }
            SafeFileSystem.RequireSameSource(root, original, Skip, ct, gate);
            if (SafeFileSystem.EditorActive(root)) throw new IOException("Close Unity first.");
            _ = probe.Inspect(staging);
            ct.ThrowIfCancellationRequested();
            Directory.Move(staging, target);
            return Register(target);
        }
        catch (Exception ex) { state.Log("duplicate", ex); throw; }
    }

    static bool SkipDuplicate(string root, string path)
    {
        if (path.Contains('/')) return false;
        if (path.Equals(".git",StringComparison.OrdinalIgnoreCase)) return true;
        return (path.ToLowerInvariant() is "temp" or "library" or "logs" or "obj" or ".vs" or "usersettings")
            && Directory.Exists(SafeFileSystem.Child(root,path));
    }

    string RequireClosed(Project project)
    {
        var root = SafeFileSystem.Root(project.Root);
        SafeFileSystem.Separate(root, state.Home);
        SafeFileSystem.Separate(root, AppContext.BaseDirectory);
        if (catalog.Get(project.Id)?.Root != root) throw new InvalidOperationException("Refresh the catalog.");
        if (SafeFileSystem.EditorActive(root)) throw new IOException("Close Unity first.");
        _ = probe.Inspect(root);
        return root;
    }

    sealed record RenameRecord(long Id, string From, string To);
}
