using Atlas.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed record ChartRow(string Title, long Bytes, long Count, long Total, FileQuery Query, int Rank = 0, string? Select = null)
{
    public string Size => Units.Size(Bytes);
    public double Percent => Total == 0 ? 0 : Bytes * 100d / Total;
    public string Share => Percent is > 0 and < 0.1 ? "<0.1%" : $"{Percent:0.#}%";
    public string Detail => $"{Title}   ·   {Size}   ·   {Share}   ·   {Count:N0}";
    public double Tone => Math.Max(.13, .47 - Rank * .055);
}

public sealed record HistoryPoint(ScanSummary Scan, Words L)
{
    public string Title => $"#{Scan.Id}   {L.Date(Scan.Utc)}";
    public string Size => Units.Size(Scan.Bytes);
    public string Detail => Title + "  ·  " + Size;
}

public sealed partial class StorageModel(ShellModel shell) : SectionModel(shell), IDisposable
{
    public override Area Area => Area.Storage;
    public override object Inspector => this;
    CancellationTokenSource? loading;
    [ObservableProperty] private bool loadingData;
    [ObservableProperty] private ScanSummary? latest;
    [ObservableProperty] private IReadOnlyList<HistoryPoint> points = [];
    [ObservableProperty] private IReadOnlyList<HistoryPoint> previous = [];
    [ObservableProperty] private HistoryPoint? compare;
    [ObservableProperty] private IReadOnlyList<ChartRow> directories = [];
    [ObservableProperty] private IReadOnlyList<ChartRow> categories = [];
    [ObservableProperty] private IReadOnlyList<ChartRow> largest = [];
    [ObservableProperty] private IReadOnlyList<ChartRow> heavy = [];
    [ObservableProperty] private int mapType;
    public IReadOnlyList<ChartRow> Map => MapType == 1 ? Categories : Directories;
    public bool HasMap => Map.Count > 0;
    public string MapHeading => MapType != 1 && Latest != null && Directories.Sum(d=>d.Bytes) < Latest.Bytes
        ? L.T("Treemap · 24 largest roots", "Mapa de bloques · 24 mayores") : L.Treemap;
    public bool HasHistory => Points.Count > 1;
    public string[] MapTypes { get; private set; } = [];
    public string TotalSize => Units.Size(Latest?.Bytes ?? 0);
    public string CacheSize => Units.Size(Latest?.Generated ?? 0);
    public string CacheShare => Latest?.Bytes > 0 ? $"{100.0 * Latest.Generated / Latest.Bytes:0.#}%" : "—";
    public string FileCount => Latest?.Count.ToString("N0") ?? "—";
    public string ScanTime => L.Date(Latest?.Utc ?? 0);
    public string Reuse => Latest?.Reused.ToString("N0") ?? "—";
    public string Issues => Latest?.Issues.ToString("N0") ?? "—";
    public string Delta => Latest == null || Compare == null ? "—" : Diff(Latest.Bytes - Compare.Scan.Bytes);
    public string GeneratedDelta => Latest == null || Compare == null ? "—" : Diff(Latest.Generated - Compare.Scan.Generated);
    public string CountDelta => Latest == null || Compare == null ? "—" : (Latest.Count - Compare.Scan.Count).ToString("+#,0;-#,0;0");
    static string Diff(long n) => (n > 0 ? "+" : "") + Units.Size(n);

    partial void OnMapTypeChanged(int value)
    {
        OnPropertyChanged(nameof(Map));
        OnPropertyChanged(nameof(HasMap));
        OnPropertyChanged(nameof(MapHeading));
    }
    partial void OnCompareChanged(HistoryPoint? value)
    {
        OnPropertyChanged(nameof(Delta)); OnPropertyChanged(nameof(CountDelta)); OnPropertyChanged(nameof(GeneratedDelta));
    }

    public override async Task EnterAsync()
    {
        loading?.Cancel();
        loading?.Dispose();
        loading = new();
        var ct = loading.Token;
        if (!Shell.Indexed || Active == null)
        {
            Latest = null;
            Points = Previous = [];
            Categories = Directories = Heavy = Largest = [];
            Changed();
            return;
        }
        var id = Active.Id;
        LoadingData = true;
        try
        {
            var data = await Task.Run(() =>
            {
                var history = Shell.Db.History(id, 180);
                var heavy = Shell.Db.Folders(id, null, 12, sizeOrder:true);
                var largest = Shell.Db.Files(id, new(Sort: FileOrder.Size, Descending: true, Limit: 12), ct);
                return (history, heavy, largest);
            }, ct);
            if (ct.IsCancellationRequested || Active?.Id != id) return;
            Latest = data.history.FirstOrDefault();
            if (Latest == null) return;
            Points = data.history.Reverse().Select(s => new HistoryPoint(s, L)).ToList();
            Previous = Points.Reverse().Skip(1).ToList();
            Compare = Previous.FirstOrDefault();
            long all = Latest.Bytes;
            Directories = Latest.Folders.Where(f => f.Bytes > 0).Take(24).Select((f,i) =>
                new ChartRow(f.Key == "" ? L.RootFiles : f.Key, f.Bytes, f.Count, all,
                    new(Folder:f.Key, Recurse:f.Key != "", Sort:FileOrder.Size, Descending:true), i)).ToList();
            Categories = Latest.Categories.Select((f,i) =>
            {
                var kind = Enum.Parse<AssetKind>(f.Key);
                return new ChartRow(L.CategoryName(kind), f.Bytes, f.Count, all, new(Kind:kind,Sort:FileOrder.Size,Descending:true), i);
            }).ToList();
            Heavy = data.heavy.Where(f => f.Bytes > 0).Select((f,i) =>
                new ChartRow(f.Key, f.Bytes, f.Count, all, new(Folder:f.Key,Sort:FileOrder.Size,Descending:true), i)).ToList();
            Largest = data.largest.Items.Select((f,i) => new ChartRow(f.Path, f.Bytes, 1, all,
                new(Folder:f.Folder, Search:f.Path, Sort:FileOrder.Size, Descending:true), i, f.Path)).ToList();
            MapTypes = [L.Folders, L.Categories];
            int mode = Math.Max(MapType,0);
            Changed();
            MapType = mode;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        finally { if (!ct.IsCancellationRequested) LoadingData = false; }
    }

    public override Task RefreshAsync() => Shell.ScanAsync();
    [RelayCommand] public Task DrillAsync(ChartRow row) => Safe(() => Shell.GoFilesAsync(row.Query, row.Select));
    [RelayCommand] public Task GeneratedAsync() => Safe(() => Shell.GoFilesAsync(new(Scope: Scope.Generated, Sort: FileOrder.Size, Descending:true)));
    [RelayCommand] Task AllFilesAsync() => Safe(() => Shell.GoFilesAsync(new(Sort:FileOrder.Size, Descending:true)));
    [RelayCommand] void ComparePoint(HistoryPoint point)
    {
        if (point.Scan.Id != Latest?.Id) Compare = point;
        else Compare = Previous.FirstOrDefault();
    }
    public override void Leave() => loading?.Cancel();
    public void Dispose() { Leave(); loading?.Dispose(); }
}
