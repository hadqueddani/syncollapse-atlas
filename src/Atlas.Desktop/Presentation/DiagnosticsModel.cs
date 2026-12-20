using Atlas.Analytics;
using Atlas.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed record FindingRow(Finding Data, Words L)
{
    public Guidance Guide { get; } = L.Explain(Data.Code);
    public string Level => L.Level(Data.Severity);
    public string Icon => Data.Severity.ToString();
    public string Certainty => L.Certainty(Data.Confidence);
    public string Size => Data.Bytes > 0 ? Units.Size(Data.Bytes) : "—";
    public string Potential => Data.Recoverable > 0 ? Units.Size(Data.Recoverable) : L.UnknownSaving;
    public bool HasDetail => Data.Detail != "";
    public string Detail => Data.Code == "duplicate" ? "SHA-256\n" + Data.Detail : Data.Detail;
    public bool CanShow => Data.Path.Length > 0 && Data.Path != ".";
    public string ShowLabel => Data.Code == "duplicate" ? L.ShowCopies : L.OpenInAssets;
}

public sealed record JournalRow(OperationRecord Data, Words L)
{
    public string When => L.Date(Data.Utc);
    public string Size => Units.Size(Data.Bytes);
    public string Count => Data.Count.ToString("N0");
    public string Summary => $"{Data.Detail}    ·    {L.FileQuantity(Data.Count)}";
    public string State => Data.Status switch
    {
        "quarantined" => L.T("In recovery","En recuperación"),
        "restored" => L.T("Restored","Restaurado"),
        "purged" => L.T("Purged","Eliminado"),
        "verified" => L.T("Verified","Verificado"),
        "interrupted" => L.T("Interrupted","Interrumpido"),
        "failed" => L.T("Failed","Fallido"),
        "damaged" => L.T("Damaged","Dañado"),
        "cancelled" => L.Cancelled,
        _ => Data.Status
    };
    public bool Recoverable => Data.Status != "purged";
}

public sealed partial class DiagnosticsModel(ShellModel shell, DiagnosticService checks, RecoveryService recovery)
    : SectionModel(shell), IDisposable
{
    public override Area Area => Area.Diagnostics;
    public override object Inspector => this;
    const int Limit = 200;
    CancellationTokenSource? refresh;
    bool suspended;
    [ObservableProperty] private int tab;
    [ObservableProperty] private int level;
    [ObservableProperty] private string search = "";
    [ObservableProperty] private bool loading;
    [ObservableProperty] private IReadOnlyList<FindingRow> results = [];
    [ObservableProperty] private FindingRow? selected;
    [ObservableProperty] private string folder = "Temp";
    [ObservableProperty] private IReadOnlyList<JournalRow> batches = [];
    [ObservableProperty] private JournalRow? batch;
    int skip;
    long total, stamp;
    public IReadOnlyList<string> Folders => RecoveryService.Allowed;
    public string[] Levels { get; private set; } = [];
    public bool Problems => Tab == 0;
    public bool Optimize => Tab == 1;
    public bool Duplicates => Tab == 2;
    public bool Recovery => Tab == 3;
    public bool HasBatch => Batch is { Recoverable:true };
    public bool NoBatches => Batches.Count == 0;
    public bool HasSelection => Selected != null;
    public bool HasPrevious => skip > 0;
    public bool HasNext => skip + Results.Count < total;
    public bool HasCheck => stamp > 0;
    public bool NoData => stamp > 0 && total == 0;
    public string Checked => L.Date(stamp);
    public string Pager => $"{(total == 0 ? 0 : skip + 1):N0}–{skip + Results.Count:N0}  /  {total:N0}";
    public string RunLabel => Tab switch { 1 => L.Analyze, 2 => L.FindDuplicates, _ => L.RunChecks };
    public string Hint => Tab switch { 1 => L.OptimizeHint, 2 => L.DuplicatesHint, _ => L.ChecksHint };
    string Topic => Tab switch { 1 => DiagnosticService.Opportunities, 2 => DiagnosticService.Duplicates, _ => DiagnosticService.Problems };
    partial void OnSelectedChanged(FindingRow? value) => OnPropertyChanged(nameof(HasSelection));
    partial void OnBatchChanged(JournalRow? value) => OnPropertyChanged(nameof(HasBatch));
    partial void OnLevelChanged(int value) { if (value >= 0) Filter(); }
    partial void OnSearchChanged(string value) => Filter(true);
    void Filter(bool delay = false)
    {
        if (suspended || Shell.Page != this || Recovery) return;
        skip = 0;
        _ = Safe(() => LoadAsync(delay));
    }

    [RelayCommand] public Task ChangeTabAsync(string index) => Safe(async () =>
    {
        Tab = int.Parse(index);
        skip = 0;
        suspended = true;
        Level = 0;
        Search = "";
        suspended = false;
        await EnterAsync();
    });

    public override async Task EnterAsync()
    {
        suspended = true;
        try
        {
            if (Levels.Length == 0 || Levels[0] != L.All) Levels = [L.All, .. Enum.GetValues<Severity>().Select(L.Level)];
            Changed();
        }
        finally { suspended = false; }
        await LoadAsync(false);
    }

    async Task LoadAsync(bool delay)
    {
        refresh?.Cancel();
        refresh?.Dispose();
        refresh = new();
        var ct = refresh.Token;
        if (Active == null || !Shell.Indexed)
        {
            Selected = null;
            Batch = null;
            Results = [];
            Batches = [];
            stamp = total = 0;
            return;
        }
        long id = Active.Id;
        string topic = Topic, term = Search;
        int offset = skip, severity = Level;
        Loading = true;
        try
        {
            if (delay) await Task.Delay(180,ct);
            if (Recovery)
            {
                var items = await Task.Run(() => Shell.Db.HistoryOf(id,["cleanup"], limit:5000), ct);
                if (ct.IsCancellationRequested) return;
                Batches = items.Select(x => new JournalRow(x,L)).ToList();
                Batch = Batches.FirstOrDefault();
                OnPropertyChanged(nameof(NoBatches));
                return;
            }
            var data = await Task.Run(() =>
                (Shell.Db.LastCheck(id, topic), Shell.Db.Findings(id, topic, severity <= 0 ? null : (Severity)(severity - 1), term, offset, Limit)),ct);
            if (ct.IsCancellationRequested) return;
            stamp = data.Item1;
            total = data.Item2.Total;
            if (skip > 0 && skip >= total) { skip = 0; await LoadAsync(false); return; }
            Results = data.Item2.Items.Select(item => new FindingRow(item,L)).ToList();
            Selected = Results.FirstOrDefault();
            foreach (var field in new[] { nameof(HasPrevious), nameof(HasNext), nameof(HasCheck), nameof(NoData), nameof(Checked), nameof(Pager) })
                OnPropertyChanged(field);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        finally { if (!ct.IsCancellationRequested) Loading = false; }
    }

    [RelayCommand] Task PreviousAsync() => Safe(() => { skip = Math.Max(0,skip-Limit); return LoadAsync(false); });
    [RelayCommand] Task NextAsync() => Safe(() => { if (HasNext) skip += Limit; return LoadAsync(false); });
    [RelayCommand] public Task CheckAsync() => Run(RunLabel, async ct =>
    {
        if (!Shell.Indexed || Active == null || Recovery) return;
        await checks.CheckAsync(Active, Shell.Options, Topic, ct, Shell.Progress());
        skip = 0;
        await LoadAsync(false);
    });

    public override Task RefreshAsync() => Recovery ? EnterAsync() : CheckAsync();

    [RelayCommand] public Task ShowAsync() => Safe(async () =>
    {
        if (Selected?.Data is not { } f || Active == null || !Selected.CanShow) return;
        if (f.Code == "duplicate") await Shell.GoFilesAsync(new(Hash:f.Detail));
        else if (Shell.Db.FileAt(Active.Id,f.Path) != null) await Shell.GoFileAsync(f.Path);
        else if (f.Code is "cache" or "missingMeta" or "longPath")
            await Shell.GoFilesAsync(new(Folder:f.Path, Sort:FileOrder.Size, Descending:true));
        else Shell.Notify(L.NotDetected + "   ·   " + f.Path);
    });

    [RelayCommand] public Task ReviewAsync() => Run(L.Review, async ct =>
    {
        if (Active is not { } project) return;
        var plan = await recovery.PrepareAsync(project, Folder, ct, Shell.Progress());
        if (plan.Files.Length == 0) { Shell.Notify(L.NoEligible); return; }
        string message = $"{project.Name}   ·   {L.FileQuantity(plan.Files.Length)}   ·   {Units.Size(plan.Bytes)}\n\n{L.ReviewWarning}";
        if (!await Ui.Confirm(L.Review,message,L.Move,plan.Files.Select(f => f.Display).ToList()))
        { Shell.Notify(L.ReviewCancelled); return; }
        try
        {
            await recovery.QuarantineAsync(project,plan,true,ct,Shell.Progress());
            await Shell.RefreshAfterWriteAsync(project,ct);
            Shell.Notify(L.Moved);
        }
        finally { if (Shell.Page == this) await LoadAsync(false); }
    });

    [RelayCommand] Task RestoreAsync() => RecoverAsync(false);
    [RelayCommand] Task PurgeAsync() => RecoverAsync(true);
    Task RecoverAsync(bool purge) => Run(purge ? L.Purge : L.Restore, async ct =>
    {
        if (Active is not { } project || Batch?.Data is not { } batch) return;
        var review = await Task.Run(() => recovery.Review(project.Id, batch.Key),ct);
        if (review.Payloads.Length == 0) { Shell.Notify(L.NoEligible); return; }
        var rows = review.Payloads.Select(i => review.Plan.Files[i].Display).ToList();
        var explanation = $"{project.Root}\n{L.FileQuantity(rows.Count)}   ·   {Units.Size(review.Bytes)}\n\n" +
            (purge ? L.PurgeWarning : L.NoOverwrite);
        if (!await Ui.Confirm(purge ? L.Purge : L.Restore, explanation, purge ? L.PurgeConfirm : L.Restore, rows)) return;
        try
        {
            await recovery.ApplyAsync(project,review,purge,true,ct,Shell.Progress());
            if (!purge) await Shell.RefreshAfterWriteAsync(project,ct);
            Shell.Notify(purge ? L.Purged : L.Recovered);
        }
        finally { if (Shell.Page == this) await LoadAsync(false); }
    });

    public override void Leave() => refresh?.Cancel();
    public void Dispose() { Leave(); refresh?.Dispose(); }
}
