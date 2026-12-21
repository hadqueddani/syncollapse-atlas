using Atlas.Core;
using Atlas.Unity;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed record ConnectionRow(Link Edge, bool Incoming, Words L)
{
    public string? Key => Incoming ? Edge.Path : Edge.Target;
    public bool CanFollow => Key != null;
    public string Name => Key != null ? RelativePath.Name(Key) : Edge.Guid?[..8] + "…";
    public string Icon => Key == null ? "Warning" : AssetRules.Classify(Key).ToString();
    public string Description => Edge.Source switch
    {
        "ambiguous" => L.Ambiguous, "unresolved" => L.Unresolved, "stale" => L.Stale, _ => Edge.Source
    };
    public string Evidence => L.Certainty(Edge.Confidence);
    public string Detail => (Key ?? Edge.Guid) + "\n" + Evidence + "   ·   " + Description;
}

public sealed partial class DependenciesModel(ShellModel shell, CompanionReader companion) : SectionModel(shell), IDisposable
{
    const int Limit = 6;
    int inOffset, outOffset;
    long project;
    bool suspended;
    string? requested;
    readonly Stack<string> trail = [];
    CancellationTokenSource? operation;
    public override Area Area => Area.Dependencies;
    public override object Inspector => this;
    [ObservableProperty] private string key = "";
    [ObservableProperty] private string query = "";
    [ObservableProperty] private bool loading;
    [ObservableProperty] private int filter;
    [ObservableProperty] private bool useEditor = true;
    [ObservableProperty] private EditorAsset? editorInfo;
    [ObservableProperty] private ExportSummary? export;
    [ObservableProperty] private string? guid;
    [ObservableProperty] private bool available;
    [ObservableProperty] private bool indexedFile;
    [ObservableProperty] private IReadOnlyList<ConnectionRow> incoming = [];
    [ObservableProperty] private IReadOnlyList<ConnectionRow> outgoing = [];
    int totalIn,totalOut;
    public bool HasAsset => Key.Length > 0;
    public bool HasGuid => !string.IsNullOrEmpty(Guid);
    public string Name => RelativePath.Name(Key);
    public string Icon => AssetRules.Classify(Key).ToString();
    public string Category => L.CategoryName(AssetRules.Classify(Key));
    public string[] Filters { get; private set; } = [];
    public bool CanGoBack => trail.Count > 0;
    public int InCount => Incoming.Count;
    public int OutCount => Outgoing.Count;
    public bool HasIn => InCount > 0;
    public bool HasOut => OutCount > 0;
    public bool NextIn => inOffset + InCount < totalIn;
    public bool NextOut => outOffset + OutCount < totalOut;
    public bool PrevIn => inOffset > 0;
    public bool PrevOut => outOffset > 0;
    public bool PagingIn => totalIn > Limit;
    public bool PagingOut => totalOut > Limit;
    public string IncomingLabel => $"{L.Referencers}   {totalIn:N0}";
    public string OutgoingLabel => $"{L.Dependencies}   {totalOut:N0}";
    public string PageIn => $"{inOffset+1}–{inOffset+InCount}";
    public string PageOut => $"{outOffset+1}–{outOffset+OutCount}";
    public bool Imported => Export != null;
    public bool HasEditorInfo => EditorInfo != null;
    public bool HasDiagnostics => Export?.Diagnostics.Length > 0;
    public string PackageList => Export == null ? "" : string.Join('\n',Export.Packages);
    public string DiagnosticList => Export == null ? "" : string.Join('\n',Export.Diagnostics);
    public string SnapshotDate => L.Date(Export?.Utc ?? 0);
    public string ImportStatus => Export?.Importing == true ? L.Importing : L.AtRest;
    public string PackageCount => $"{L.Packages}   {Export?.Packages.Length ?? 0:N0}";
    public string SnapshotSummary => Export == null ? L.NoSnapshot : $"{Export.Assets:N0} {L.Assets}   ·   {Export.Edges:N0} {L.Dependencies}";
    public string CompanionFolder => System.IO.Path.Combine(AppContext.BaseDirectory,"Extras","com.syncollapse.atlas");

    public void Request(string path) => requested = path.EndsWith(".meta",StringComparison.OrdinalIgnoreCase) ? path[..^5] : path;

    public override async Task EnterAsync()
    {
        suspended = true;
        try
        {
            if (Filters.Length == 0 || Filters[0] != L.AllKinds) Filters = [L.AllKinds, .. Enum.GetValues<AssetKind>().Select(L.CategoryName)];
            if (Active == null || project != Active.Id)
            {
                trail.Clear();
                Key = "";
                Query = "";
                Export = null;
                EditorInfo = null;
                Available = false;
                Filter = 0;
                UseEditor = true;
                project = Active?.Id ?? 0;
            }
            if (requested != null)
            {
                Key = requested;
                requested = null;
                trail.Clear();
                Filter = 0;
            }
            inOffset = outOffset = 0;
            Changed();
        }
        finally { suspended = false; }
        await LoadAsync();
    }

    public override Task RefreshAsync() => EnterAsync();

    partial void OnFilterChanged(int value)
    {
        if (suspended || value < 0 || Shell.Page != this) return;
        inOffset = outOffset = 0;
        _ = Safe(LoadAsync);
    }
    partial void OnUseEditorChanged(bool value)
    {
        if (suspended || Shell.Page != this) return;
        inOffset = outOffset = 0;
        _ = Safe(LoadAsync);
    }

    async Task LoadAsync()
    {
        operation?.Cancel(); operation?.Dispose(); operation = new();
        var ct = operation.Token;
        if (!Shell.Indexed || Active is not { } active) return;
        string key = Key;
        int current = Filter, left = inOffset, right = outOffset;
        bool editor = UseEditor;
        Loading = true;
        try
        {
            var data = await Task.Run(() =>
            {
                if (key == "")
                {
                    var scenes = Shell.Db.Files(active.Id,new(Kind:AssetKind.Scene,Scope:Scope.Assets, Limit:1),ct);
                    key = scenes.Items.FirstOrDefault()?.Path ?? Shell.Db.Files(active.Id,
                        new(Scope:Scope.Assets, HideMetadata:true, Limit:1),ct).Items.FirstOrDefault()?.Path ?? "";
                }
                var available = companion.Available(active);
                var export = Shell.Db.Export(active.Id);
                var info = key != "" && editor ? Shell.Db.EditorInfo(active.Id,key) : null;
                var file = key != "" ? Shell.Db.FileAt(active.Id,key) : null;
                var guid = key != "" ? Shell.Db.FileAt(active.Id,key+".meta")?.Guid ?? info?.Guid : null;
                var graph = key == "" ? new Neighborhood("",[],[],0,0) :
                    Shell.Db.Graph(active.Id,key,ct,current <= 0 ? null : (AssetKind)(current-1),Limit,right,left,editor);
                return (available,export,info,guid,graph,file);
            },ct);
            if (ct.IsCancellationRequested || active.Id != Active?.Id) return;
            Key = key;
            Available = data.available;
            Export = data.export;
            EditorInfo = data.info;
            Guid = data.guid;
            IndexedFile = data.file != null;
            Incoming = data.graph.Referencers.Select(e => new ConnectionRow(e,true,L)).ToList();
            Outgoing = data.graph.Dependencies.Select(e => new ConnectionRow(e,false,L)).ToList();
            totalIn = data.graph.TotalIn;
            totalOut = data.graph.TotalOut;
            suspended = true;
            try { Changed(); }
            finally { suspended = false; }
        }
        catch (OperationCanceledException) when(ct.IsCancellationRequested) { }
        finally { if (!ct.IsCancellationRequested) Loading = false; }
    }

    [RelayCommand] public Task PickAsync() => Safe(async () =>
    {
        if (Active == null) return;
        var id = Active.Id;
        var text = Query;
        var matches = await Task.Run(() => Shell.Db.Files(id,new(Search:text,Scope:Scope.Assets,HideMetadata:true,
            Limit:1000),CancellationToken.None));
        if (matches.Items.Count == 0) { Shell.Notify(L.NoMatch); return; }
        int? i = matches.Items.Count == 1 ? 0 :
            await Ui.Choose($"{L.SelectAsset}   {matches.Items.Count:N0} / {matches.Total:N0}",matches.Items.Select(r => r.Path).ToList());
        if (i is int index && Active?.Id == id)
        {
            Query = "";
            await NavigateAsync(matches.Items[index].Path);
        }
    });

    Task NavigateAsync(string path)
    {
        if (Key != "" && path != Key) trail.Push(Key);
        Key = path;
        inOffset = outOffset = 0;
        return LoadAsync();
    }

    [RelayCommand] public Task FollowAsync(ConnectionRow edge) => Safe(async () =>
    {
        if (edge.Key != null) await NavigateAsync(edge.Key);
        else if (edge.Edge.Guid is string guid) { await Ui.Copy(guid); Shell.Notify(L.Unresolved + "   ·   " + L.Copied); }
    });
    [RelayCommand] Task BackAsync() => Safe(async () =>
    {
        if (trail.TryPop(out var item)) { Key=item; inOffset=outOffset=0; await LoadAsync(); }
    });
    [RelayCommand] Task PageAsync(string direction) => Safe(() =>
    {
        switch (direction)
        {
            case "in+" when NextIn: inOffset += Limit; break;
            case "in-" when PrevIn: inOffset -= Limit; break;
            case "out+" when NextOut: outOffset += Limit; break;
            case "out-" when PrevOut: outOffset -= Limit; break;
        }
        return LoadAsync();
    });
    [RelayCommand] Task UsageAsync()=>IndexedFile?Shell.GoUsageAsync(Key):Task.CompletedTask;
    [RelayCommand] Task InAssetsAsync() => Safe(() => Shell.GoFileAsync(Key));
    [RelayCommand] Task OpenPackageAsync() => Safe(() =>
    {
        Shell.Native.ShowFolder(CompanionFolder);
        return Task.CompletedTask;
    });

    [RelayCommand] public Task ImportAsync() => Run(L.ImportSnapshot, async ct =>
    {
        if (Active is not { } p) return;
        if (!companion.Available(p)) { Shell.Notify(L.SnapshotGuide, true); return; }
        var progress = Shell.Progress();
        await Task.Run(() => Shell.Db.ImportSnapshot(p.Id,companion.Read(p,ct),ct,progress),ct);
        suspended = true;
        UseEditor = true;
        suspended = false;
        await LoadAsync();
        Shell.Notify(L.SnapshotReady);
    });
    public override void Leave() => operation?.Cancel();
    public void Dispose() { Leave(); operation?.Dispose(); }
}
