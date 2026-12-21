using System.Collections.ObjectModel;
using Atlas.Core;
using Atlas.Infrastructure;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed partial class AssetsModel(ShellModel shell, PreviewService preview, AudioPreview audio, MediaExporter exporter)
    : SectionModel(shell), ISearchProvider, IDisposable
{
    const int DirectoryPage = 180;
    readonly DispatcherTimer audioTimer = new() { Interval = TimeSpan.FromMilliseconds(280) };
    CancellationTokenSource? querySource, previewSource, folderSource;
    FileQuery? pending;
    string? pendingKey;
    long projectId, scanned;
    bool suspended;
    int offset;
    string[] kinds = [], sorts = [], scopes = [];
    string? duplicateHash;
    long minimum;
    public override Area Area => Area.Assets;
    public override object Inspector => this;
    public ObservableCollection<FolderRow> Folders { get; } = [];
    public string[] Kinds => kinds;
    public string[] Sorts => sorts;
    public string[] Scopes => scopes;
    [ObservableProperty] private string folder = "Assets";
    [ObservableProperty] private string filter = "";
    [ObservableProperty] private int kind;
    [ObservableProperty] private int sort;
    [ObservableProperty] private int scope;
    [ObservableProperty] private bool descending;
    [ObservableProperty] private bool recurse = true;
    [ObservableProperty] private bool hideMeta = true;
    [ObservableProperty] private bool grid;
    [ObservableProperty] private bool showTree = true;
    [ObservableProperty] private bool loading;
    [ObservableProperty] private IReadOnlyList<FileRow> rows = [];
    [ObservableProperty] private FileRow? selected;
    [ObservableProperty] private FolderRow? selectedFolder;
    [ObservableProperty] private long total;
    [ObservableProperty] private Bitmap? image;
    [ObservableProperty] private string? text;
    [ObservableProperty] private string? meta;
    [ObservableProperty] private string? guid;
    [ObservableProperty] private string? format;
    [ObservableProperty] private bool playable;
    [ObservableProperty] private bool playing;
    [ObservableProperty] private bool truncated;
    [ObservableProperty] private bool previewLoading;
    [ObservableProperty] private bool viewMeta;
    [ObservableProperty] private string? previewIssue;
    public bool CanTrace=>Selected is {} row && (AssetRules.IsAsset(row.Path) || row.Path.StartsWith("Packages/",StringComparison.Ordinal));
    [RelayCommand] Task UsageAsync()=>CanTrace?Shell.GoUsageAsync(Selected!.Path):Task.CompletedTask;
    public bool CanOptimize => Selected!=null && (Atlas.Optimizer.Formats.Category(Atlas.Optimizer.Formats.Suffix(Selected.Path))!=null ||
        Atlas.Optimizer.Geometry.GeometryEngine.CanRead(Selected.Path));
    [RelayCommand] Task OptimizeAsync()=>Safe(()=>Selected==null || Active==null?Task.CompletedTask:
        Shell.Media.ImportAsync([RelativePath.Resolve(Active.Root,Selected.Path)]));
    public bool CanExport => Selected != null && MediaExporter.Target(Selected.Entry) != null;
    public bool HasSelection => Selected != null;
    public bool HasImage => Image != null;
    public bool HasGuid => !string.IsNullOrEmpty(Guid);
    public bool HasText => !string.IsNullOrEmpty(Text);
    public bool HasMeta => !string.IsNullOrEmpty(Meta);
    public bool HasPreviewIssue => !string.IsNullOrEmpty(PreviewIssue);
    public bool HasFormat => !string.IsNullOrEmpty(Format);
    public bool EmptyPreview => !PreviewLoading && !HasText && !HasImage && !Playable;
    public bool HasPrevious => offset > 0;
    public bool HasNext => offset + Rows.Count < Total;
    public bool NoResults => !Loading && Rows.Count == 0;
    public string PageLabel => $"{(Total > 0 ? offset + 1 : 0):N0}–{offset + Rows.Count:N0}  /  {Total:N0}";
    public string FolderLabel => Folder.Length > 0 ? Folder : L.Everything;
    public string Arrow => Descending ? "Down" : "Up";
    public string LayoutAction => Grid ? L.ListView : L.GridView;
    public string LayoutIcon => Grid ? "List" : "Grid";
    public string MetaToggle => HideMeta ? L.ShowMeta : L.HideMeta;
    public string PlayLabel => Playing ? L.Stop : L.Play;
    public string ExtraFilter => duplicateHash != null ? "SHA-256   " + duplicateHash[..Math.Min(12,duplicateHash.Length)] :
        minimum > 0 ? "≥ " + Units.Size(minimum) : "";
    public bool HasExtraFilter => ExtraFilter.Length != 0;

    public void SetQuery(FileQuery query, string? select) { pending = query; pendingKey = select; }

    public override async Task EnterAsync()
    {
        suspended = true;
        try
        {
            if (!Shell.Indexed || Active == null) { ClearRows(); Changed(); return; }
            var project = Active;
            var incoming = pending;
            pending = null;
            if (project.Id != projectId || incoming != null)
            {
                var q = incoming ?? new FileQuery("Assets", HideMetadata: Shell.Options.HideMetadata);
                offset = q.Offset;
                Folder = q.Folder;
                Filter = q.Search;
                Scope = (int)q.Scope;
                Kind = q.Kind == null ? 0 : (int)q.Kind + 1;
                Recurse = q.Recurse;
                Sort = (int)q.Sort;
                Descending = q.Descending;
                HideMeta = q.HideMetadata;
                minimum = q.MinBytes;
                duplicateHash = q.Hash;
                Grid = Shell.Options.Grid;
            }
            if (kinds.Length == 0 || kinds[0] != L.AllKinds)
            {
                kinds = [L.AllKinds, .. Enum.GetValues<AssetKind>().Select(L.CategoryName)];
                sorts = [L.Name, L.Size, L.Extension, L.Modified];
                scopes = [L.T("All origins", "Cualquier origen"), "Assets", L.T("Generated", "Generados"), L.Source, "Git", L.Temporary];
            }
            Changed();
            if (project.Id != projectId || project.ScannedUtc != scanned || Folders.Count == 0)
            {
                projectId = project.Id;
                scanned = project.ScannedUtc;
                Folders.Clear();
                var root = new FolderRow("", L.Everything, 0, project.FileCount);
                Folders.Add(root);
                await ExpandAsync(root);
            }
            // Reveal the branch on a deep link without expanding a project's entire directory tree.
            if (incoming != null && Folder.Length > 0)
            {
                string branch = "";
                foreach (var segment in Folder.Split('/').Take(24))
                {
                    if (Active?.Id != project.Id || Shell.Page != this) return;
                    var node = Folders.FirstOrDefault(x => x.Key == branch && x.IsFolder);
                    if (node == null) break;
                    if (!node.Expanded) await ExpandAsync(node);
                    branch = branch.Length == 0 ? segment : branch + "/" + segment;
                }
            }
            SelectedFolder = Folders.FirstOrDefault(x => x.Key == Folder && x.IsFolder);
        }
        finally { suspended = false; }
        await QueryAsync(false);
    }

    public override Task RefreshAsync() => Shell.ScanAsync();

    partial void OnSelectedFolderChanged(FolderRow? value)
    {
        if (suspended || value == null) return;
        if (!value.IsFolder) { _ = Safe(() => ExpandAsync(value)); return; }
        if (Folder != value.Key || Scope != 0)
        {
            suspended = true;
            Folder = value.Key;
            Scope = 0;
            suspended = false;
            ChangeQuery();
        }
    }

    [RelayCommand] public Task ToggleFolderAsync(FolderRow row) => Safe(() => ExpandAsync(row));

    async Task ExpandAsync(FolderRow row)
    {
        if (Active == null || !Folders.Contains(row)) return;
        folderSource?.Cancel();
        folderSource?.Dispose();
        folderSource = new();
        var ct = folderSource.Token;
        int index = Folders.IndexOf(row);
        if (row.Expanded)
        {
            if (SelectedFolder != null && SelectedFolder != row && (row.Key == "" || SelectedFolder.Key.StartsWith(row.Key + "/", StringComparison.Ordinal)))
                SelectedFolder = row;
            while (index + 1 < Folders.Count && Folders[index + 1].Depth > row.Depth) Folders.RemoveAt(index + 1);
            row.Expanded = false;
            return;
        }
        long owner = Active.Id;
        var items = await Task.Run(() => Shell.Db.Folders(owner, row.Key, DirectoryPage + 1, row.More), ct);
        if (ct.IsCancellationRequested || owner != Active?.Id || !Folders.Contains(row)) return;
        int next = Folders.IndexOf(row);
        if (row.More > 0) Folders.RemoveAt(next);
        else { row.Expanded = true; next++; }
        int depth = row.More > 0 ? row.Depth : row.Depth + 1;
        foreach (var f in items.Take(DirectoryPage))
            Folders.Insert(next++, new(f.Key, RelativePath.Name(f.Key), depth, f.Count));
        if (items.Count > DirectoryPage) Folders.Insert(next, new(row.Key, L.More, depth, 0, row.More + DirectoryPage));
    }

    partial void OnFilterChanged(string value) => ChangeQuery(true);
    partial void OnKindChanged(int value) { if (value >= 0) ChangeQuery(); }
    partial void OnScopeChanged(int value)
    {
        if (value < 0 || suspended) return;
        Folder = "";
        SelectedFolder = null;
        ChangeQuery();
    }
    partial void OnSortChanged(int value) { if (value >= 0) ChangeQuery(); }
    partial void OnRecurseChanged(bool value) => ChangeQuery();
    partial void OnDescendingChanged(bool value) => ChangeQuery();
    partial void OnGridChanged(bool value)
    {
        if (suspended) return;
        _ = Safe(() => { Shell.SaveOptions(Shell.Options with { Grid = value }); return Task.CompletedTask; });
        ChangeQuery();
    }
    partial void OnHideMetaChanged(bool value)
    {
        if (suspended) return;
        _ = Safe(() => { Shell.SaveOptions(Shell.Options with { HideMetadata = value }); return Task.CompletedTask; });
        ChangeQuery();
    }
    void ChangeQuery(bool delay = false)
    {
        if (suspended || Shell.Page != this) return;
        offset = 0;
        _ = Safe(() => QueryAsync(delay));
    }

    async Task QueryAsync(bool delay)
    {
        querySource?.Cancel();
        querySource?.Dispose();
        if (Active == null || !Shell.Indexed || Shell.Page != this) return;
        querySource = new();
        var ct = querySource.Token;
        var project = Active;
        int count = Grid ? 60 : 250;
        var query = new FileQuery(Folder, Recurse, Filter, Kind <= 0 ? null : (AssetKind)(Kind - 1),
            (Core.Scope)Math.Max(Scope, 0), (FileOrder)Math.Max(Sort, 0), Descending, HideMeta, offset, count, minimum, duplicateHash);
        Loading = true;
        NotifyPage();
        try
        {
            if (delay) await Task.Delay(200, ct);
            var page = await Task.Run(() => Shell.Db.Files(project.Id, query, ct), ct);
            if (ct.IsCancellationRequested || Active?.Id != project.Id) return;
            if (page.Total > 0 && page.Items.Count == 0 && offset > 0)
            {
                offset = 0;
                await QueryAsync(false);
                return;
            }
            var preferred = pendingKey ?? Selected?.Path;
            pendingKey = null;
            ClearRows();
            Rows = page.Items.Select(x => new FileRow(x, L)).ToList();
            Total = page.Total;
            Selected = Rows.FirstOrDefault(r => r.Path == preferred) ?? Rows.FirstOrDefault();
            if (Grid) _ = LoadImagesAsync(Rows, project.Root, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        finally { if (!ct.IsCancellationRequested) { Loading = false; NotifyPage(); } }
    }

    async Task LoadImagesAsync(IReadOnlyList<FileRow> rows, string root, CancellationToken ct)
    {
        try { await Task.WhenAll(rows.Select(r => r.LoadAsync(preview, root, ct))); }
        catch (Exception ex) when (!ct.IsCancellationRequested) { Shell.Notify(L.Error(ex)); }
        catch (Exception) when (ct.IsCancellationRequested) { }
    }

    void NotifyPage()
    {
        foreach (string key in new[] { nameof(FolderLabel), nameof(PageLabel), nameof(HasPrevious), nameof(HasNext), nameof(NoResults),
            nameof(Arrow), nameof(LayoutAction), nameof(LayoutIcon), nameof(MetaToggle), nameof(ExtraFilter), nameof(HasExtraFilter) })
            OnPropertyChanged(key);
    }

    void ClearRows()
    {
        Selected = null;
        foreach (var row in Rows) row.Dispose();
        Rows = [];
        Total = 0;
    }

    partial void OnSelectedChanged(FileRow? value)
    {
        previewSource?.Cancel();
        previewSource?.Dispose();
        previewSource = new();
        Stop();
        Image?.Dispose();
        Image = null;
        Text = Meta = Guid = Format = PreviewIssue = null;
        Playable = Truncated = ViewMeta = false;
        PreviewLoading = value != null;
        NotifyPreview();
        if (value != null && Active != null) _ = PreviewAsync(value, Active, previewSource.Token);
    }

    async Task PreviewAsync(FileRow row, Project project, CancellationToken ct)
    {
        try
        {
            var guid = row.Entry.IsMetadata ? row.Entry.Guid :
                await Task.Run(() => Shell.Db.FileAt(project.Id, row.Path + ".meta")?.Guid, ct);
            if (ct.IsCancellationRequested) return;
            Guid = guid;
            var result = await preview.ReadAsync(project.Root, row.Entry, ct);
            if (ct.IsCancellationRequested) return;
            if (result.Png != null) Image = new Bitmap(new MemoryStream(result.Png));
            Format = result.Format;
            Meta = result.Meta;
            Text = result.Text;
            Playable = result.Playable;
            Truncated = result.Truncated;
        }
        catch (Exception ex) { if (!ct.IsCancellationRequested) PreviewIssue = L.Error(ex); }
        finally { if (!ct.IsCancellationRequested) { PreviewLoading = false; NotifyPreview(); } }
    }

    void NotifyPreview()
    {
        foreach (string key in new[] { nameof(HasSelection), nameof(CanTrace), nameof(CanOptimize), nameof(CanExport), nameof(HasImage), nameof(HasGuid), nameof(HasText), nameof(HasMeta),
            nameof(HasFormat), nameof(HasPreviewIssue), nameof(EmptyPreview), nameof(PlayLabel) }) OnPropertyChanged(key);
    }

    [RelayCommand] Task PreviousAsync() => Safe(() => { offset = Math.Max(0, offset - (Grid ? 60 : 250)); return QueryAsync(false); });
    [RelayCommand] Task NextAsync() => Safe(() => { if (HasNext) offset += Rows.Count; return QueryAsync(false); });
    [RelayCommand] void ToggleTree() => ShowTree = !ShowTree;
    [RelayCommand] void ToggleLayout() => Grid = !Grid;
    [RelayCommand] void ToggleMeta() => HideMeta = !HideMeta;
    [RelayCommand] void Direction() => Descending = !Descending;
    [RelayCommand] void ClearExtra() { minimum = 0; duplicateHash = null; ChangeQuery(); }
    [RelayCommand] Task CopyRelativeAsync() => CopyAsync(Selected?.Path);
    [RelayCommand] Task CopyGuidAsync() => CopyAsync(Guid);
    [RelayCommand] Task CopyAbsoluteAsync() => Safe(() => Selected == null || Active == null ? Task.CompletedTask :
        CopyAsync(RelativePath.Resolve(Active.Root, Selected.Path)));
    Task CopyAsync(string? value) => Safe(async () => { if (value != null) { await Ui.Copy(value); Shell.Notify(L.Copied); } });
    [RelayCommand] Task RevealAsync() => Safe(() =>
    {
        if (Selected != null && Active != null) Shell.Native.Reveal(Active.Root, Selected.Path);
        return Task.CompletedTask;
    });
    [RelayCommand] public Task OpenExternalAsync() => Safe(async () =>
    {
        if (Selected is not { } selected || Active is not { } active) return;
        if (await Ui.Confirm(L.OpenExternal, selected.Path + "\n\n" + L.ExternalHint, L.OpenExternal))
            Shell.Native.OpenDocument(active.Root, selected.Path);
    });
    [RelayCommand] Task GraphAsync() => Safe(async () =>
    {
        if (Selected == null) return;
        Shell.Section<DependenciesModel>().Request(Selected.Path);
        await Shell.NavigateAsync(Area.Dependencies);
    });
    [RelayCommand] Task RelatedAsync() => Safe(async () =>
    {
        if (Selected is not { } row || Active == null) return;
        var path = row.Entry.IsMetadata ? row.Path[..^5] : row.Path;
        var root = Path.GetFileNameWithoutExtension(path);
        var query = new FileQuery(row.Folder, false, root, Limit: 250);
        await Shell.GoFilesAsync(query, path);
    });
    [RelayCommand] Task ExportAsync() => Run(L.ExportCopy, async ct =>
    {
        if (Active is not { } project || Selected is not { } selected) return;
        var format = MediaExporter.Target(selected.Entry);
        if (format == null) return;
        string tool = Shell.Options.ConverterExecutable;
        if(format!="png")tool=Atlas.Optimizer.ToolPair.Preferred(tool)?.FFmpeg??"";
        if (format != "png" && string.IsNullOrWhiteSpace(tool))
        {
            Shell.Notify(L.ConverterHint, true);
            await Shell.NavigateAsync(Area.Settings);
            return;
        }
        var parent = await Ui.Folder(L.ExportCopy);
        if (parent == null) return;
        var detail = format switch { "png" => "PNG · 1024 px max", "ogg" => "Ogg Vorbis · Q5", _ => "WebM · VP9 / Opus · 720p max" };
        if (!await Ui.Confirm(L.ExportCopy, $"{selected.Path}\n{parent}\n{detail}\n\n{L.NoOverwrite}" +
                (format == "png" ? "" : "\n\n" + tool), L.ExportCopy)) return;
        var path = await exporter.ExportAsync(project,selected.Entry,parent,tool,ct);
        Shell.Notify(path);
    });
    [RelayCommand] Task PlayAsync() => Safe(async () =>
    {
        if (Playing) { Stop(); return; }
        if (Selected == null || Active == null || !Playable || previewSource == null) return;
        var token = previewSource.Token;
        await audio.PlayAsync(Active.Root, Selected.Entry, token);
        if (token.IsCancellationRequested) return;
        Playing = true;
        OnPropertyChanged(nameof(PlayLabel));
        audioTimer.Tick -= CheckPlayback;
        audioTimer.Tick += CheckPlayback;
        audioTimer.Start();
    });
    void CheckPlayback(object? sender, EventArgs args) { if (!audio.Playing) Stop(); }
    void Stop()
    {
        audioTimer.Stop();
        audio.Stop();
        Playing = false;
        OnPropertyChanged(nameof(PlayLabel));
    }

    public async Task SearchAsync(List<ActionItem> actions, string text, CancellationToken ct)
    {
        if (!Shell.Indexed || Active == null) return;
        var query = new FileQuery(Search:text, HideMetadata:false, Limit:100);
        long id = Active.Id;
        var matches = await Task.Run(() => Shell.Db.Files(id, query, ct), ct);
        if (matches.Total > 0)
        {
            actions.Add(new(L.Assets + $"    {matches.Total:N0}    ·    " + text, () => Shell.GoFilesAsync(query)));
            actions.AddRange(matches.Items.Select(r => new ActionItem(r.Path, () => Shell.GoFileAsync(r.Path))));
        }
    }

    public override void Leave()
    {
        querySource?.Cancel();
        folderSource?.Cancel();
        ClearRows();
        Stop();
    }
    public void Dispose()
    {
        Leave();
        previewSource?.Cancel();
        previewSource?.Dispose();
        querySource?.Dispose();
        folderSource?.Dispose();
        audioTimer.Tick -= CheckPlayback;
    }
}
