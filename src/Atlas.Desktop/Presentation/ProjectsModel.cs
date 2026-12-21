using Atlas.Core;
using Atlas.Unity;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed record ProjectRow(Project Data, Words L)
{
    public string Name => Data.Name;
    public string Root => Data.Root;
    public string Badge => Data.Favorite ? "★" : "☆";
    public string Tags => Data.Tags;
    public bool HasTags => Tags.Length > 0;
    public string Size => L.SizeOf(Data);
    public string Modified => L.Date(Data.ModifiedUtc);
    public string LastOpen => L.Date(Data.LastOpenedUtc);
    public string Version => Data.Info.Version.Length > 0 ? Data.Info.Version : "—";
    public string Pipeline => L.PipelineName(Data.Info.Pipeline);
    public string VersionDetails => Version + "   ·   " + Pipeline;
    public string ArchiveText => Data.Archived ? L.Unarchive : L.Archive;
    public string FavoriteText => Data.Favorite ? L.RemoveFavorite : L.AddFavorite;
    public bool Available => !Data.Archived;
}

public sealed partial class ProjectsModel(ShellModel shell, ProjectProbe probe) : SectionModel(shell)
{
    public override Area Area => Area.Projects;
    public override object Inspector => this;
    [ObservableProperty] private string filter = "";
    [ObservableProperty] private int group;
    [ObservableProperty] private int sorting;
    [ObservableProperty] private IReadOnlyList<ProjectRow> rows = [];
    [ObservableProperty] private ProjectRow? selected;
    public string[] Groups => [L.All, L.Favorites, L.Archived];
    public string[] Sorts => [L.Recent, L.Name, L.Size, L.Modified, L.Version];
    public bool HasSelected => Selected != null;
    public bool Empty => Rows.Count == 0;
    public string Total => $"{Rows.Count:N0}";
    bool updating;
    partial void OnFilterChanged(string value) => Reload();
    partial void OnSortingChanged(int value) => Reload();
    partial void OnGroupChanged(int value) => Reload();
    partial void OnSelectedChanged(ProjectRow? value) => OnPropertyChanged(nameof(HasSelected));

    public override Task EnterAsync()
    {
        updating = true;
        try { Changed(); }
        finally { updating = false; }
        Reload(Active?.Id);
        return Task.CompletedTask;
    }

    void Reload(long? prefer = null)
    {
        if (updating || Group < 0 || Sorting < 0) return;
        long? id = prefer ?? Selected?.Data.Id ?? Active?.Id;
        Rows = Shell.Db.Projects(Filter, (ProjectOrder)Sorting, Group == 2, Group == 1)
            .Select(item => new ProjectRow(item, L)).ToList();
        Selected = Rows.FirstOrDefault(item => item.Data.Id == id) ?? Rows.FirstOrDefault();
        OnPropertyChanged(nameof(Empty));
        OnPropertyChanged(nameof(Total));
    }

    public override Task RefreshAsync() => Run(L.Refresh, async token =>
    {
        var catalog = Shell.Db.Projects(archived: Group == 2);
        int skipped = 0;
        var progress = Shell.Progress();
        await Task.Run(() =>
        {
            foreach (var item in catalog)
            {
                token.ThrowIfCancellationRequested();
                try { Shell.Manager.Register(item.Root); }
                catch (Exception ex) when (Infrastructure.SafeFileSystem.Recoverable(ex)) { skipped++; }
            }
        }, token);
        await Shell.SelectAsync(Active?.Id);
        if (skipped > 0) Shell.Notify($"{L.Unavailable}   {skipped}");
    });

    public Task ImportAsync() => Run(L.AddProject, async ct =>
    {
        var root = await Ui.Folder(L.AddProject);
        if (root == null) return;
        var result = await Task.Run(() => Shell.Manager.Register(root), ct);
        if (result.Archived)
        {
            if (!await Ui.Confirm(L.Unarchive, result.Root, L.Unarchive)) return;
            Shell.Db.Organize(result.Id, result.Favorite, result.Tags, false);
        }
        Group = 0;
        Filter = "";
        await Shell.SelectAsync(result.Id, Area.Overview);
    });

    public Task DiscoverAsync() => Run(L.Discover, async ct =>
    {
        var root = await Ui.Folder(L.Discover);
        if (root == null) return;
        var progress = Shell.Progress();
        int skipped = 0;
        var found = await Task.Run(() => probe.Discover(root, ct, progress, _ => skipped++), ct);
        var message = $"{found.Count:N0} {L.Projects}" + (skipped == 0 ? "" : $"   ·   {L.Unavailable} {skipped}");
        if (found.Count == 0) { Shell.Notify(message); return; }
        if (!await Ui.Confirm(L.Discover, message, L.AddAll, found.Select(p => $"{p.Version}    {p.Root}").ToList())) return;
        long? first = null;
        await Task.Run(() =>
        {
            foreach (var info in found)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var project = Shell.Manager.Register(info.Root);
                    if (!project.Archived) first ??= project.Id;
                }
                catch (Exception ex) when (Infrastructure.SafeFileSystem.Recoverable(ex)) { skipped++; }
            }
        }, ct);
        Filter = "";
        Group = 0;
        await Shell.SelectAsync(first, Area.Projects);
        if (skipped > 0) Shell.Notify($"{L.Unavailable}   {skipped}");
    });

    [RelayCommand] public Task ActivateAsync() => Safe(async () =>
    {
        if (!Shell.Busy && Selected is { Data.Archived: false } row) await Shell.SelectAsync(row.Data.Id, Area.Overview);
    });

    public Task LaunchAsync(Project? project) => Run(L.OpenProject, async ct =>
    {
        if (project == null || !await Ui.Confirm(L.OpenProject,
            $"{project.Root}\nUnity {project.Info.Version}\n\n{L.LaunchHint}", L.OpenProject)) return;
        await Task.Run(() => Shell.Manager.Launch(project, Shell.Options.EditorRoot), ct);
        await Shell.SelectAsync(project.Id);
        Shell.Signal(project.Id,Atlas.Engineering.AutomationEvent.Opened);
    });

    [RelayCommand] Task LaunchSelectedAsync() => LaunchAsync(Selected?.Data);
    [RelayCommand] Task RevealSelectedAsync() => Safe(() =>
    {
        if (Selected != null) Shell.Native.ShowFolder(Selected.Data.Root);
        return Task.CompletedTask;
    });
    [RelayCommand] Task CopySelectedAsync() => Safe(async () =>
    {
        if (Selected == null) return;
        await Ui.Copy(Selected.Root);
        Shell.Notify(L.Copied);
    });
    [RelayCommand] Task FavoriteAsync() => OrganizeAsync("favorite");
    [RelayCommand] Task TagsAsync() => OrganizeAsync("tags");
    [RelayCommand] Task ArchiveAsync() => OrganizeAsync("archive");
    Task OrganizeAsync(string action) => Run(L.Projects, async _ =>
    {
        if (Selected?.Data is not { } p) return;
        var tags = p.Tags;
        if (action == "tags")
        {
            tags = await Ui.Prompt(L.EditTags, L.TagsHelp, p.Tags, L.Save, true);
            if (tags == null) return;
        }
        if (action == "archive" && !p.Archived && !await Ui.Confirm(L.Archive, p.Root + "\n\n" + L.ArchiveHint, L.Archive)) return;
        Shell.Db.Organize(p.Id, action == "favorite" ? !p.Favorite : p.Favorite,
            tags, action == "archive" ? !p.Archived : p.Archived);
        await Shell.SelectAsync(Active?.Id);
        Reload(p.Id);
    });

    [RelayCommand] Task RenameAsync() => Run(L.Rename, async ct =>
    {
        if (Selected?.Data is not { } p) return;
        var name = await Ui.Prompt(L.Rename, p.Root + "\n\n" + L.RenameHint, p.Name, L.Rename);
        if (name == null || name == p.Name) return;
        var result = await Task.Run(() => Shell.Manager.Rename(p, name), ct);
        await Shell.SelectAsync(Active?.Id);
        Reload(result.Id);
    });

    [RelayCommand] Task DuplicateAsync() => Run(L.Duplicate, async ct =>
    {
        if (Selected?.Data is not { } p) return;
        var parent = await Ui.Folder(L.Duplicate);
        if (parent == null) return;
        string? name = await Ui.Prompt(L.Duplicate, parent + "\n\n" + L.DuplicateHint,
            p.Name + L.T(" Copy", " Copia"), L.Duplicate);
        if (name == null) return;
        var progress = Shell.Progress();
        var copy = await Task.Run(() => Shell.Manager.DuplicateAsync(p, parent, name, ct, progress), ct);
        Filter = "";
        Group = 0;
        await Shell.SelectAsync(copy.Id);
    });
}
