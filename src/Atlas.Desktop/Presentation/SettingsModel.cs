using Atlas.Engineering;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed partial class SettingsModel(ShellModel shell) : SectionModel(shell)
{
    public override Area Area => Area.Settings;
    public override object Inspector => this;
    [ObservableProperty] private int language;
    [ObservableProperty] private bool light;
    [ObservableProperty] private string git = "";
    [ObservableProperty] private string converter = "";
    [ObservableProperty] private string editors = "";
    [ObservableProperty] private string destination = "";
    [ObservableProperty] private decimal large;
    [ObservableProperty] private decimal limit;
    public string[] Languages { get; } = ["English", "Español"];

    [ObservableProperty] private decimal cacheSize;
    [ObservableProperty] private decimal cacheDays;
    [ObservableProperty] private decimal comparisonSize;
    [ObservableProperty] private decimal expireHours;
    AnalysisStorage? policy;
    public string AnalysisKeys=>L.T("Open a tool","Abrir herramienta");
    public string AnalysisTitle=>L.T("Analysis storage","Almacenamiento de análisis");
    public string CacheSizeLabel=>L.T("Cache per project and analysis (MiB)","Caché por proyecto y análisis (MiB)");
    public string CacheDaysLabel=>L.T("Cache lifetime (days)","Vigencia de la caché (días)");
    public string ComparisonSizeLabel=>L.T("Temporary media per comparison (MiB)","Archivos temporales por comparación (MiB)");
    public string ExpireHoursLabel=>L.T("Reclaim interrupted previews after (hours)","Limpiar vistas interrumpidas tras (horas)");
    public string StorageHelp=>L.T(
        "A zero limit disables reuse or temporary media extraction from Git and backups. Cache limits apply on the next completed analysis. Atlas closes preview copies on exit and checks for abandoned copies at the next extraction. Sessions and snapshots have separate limits.",
        "Un límite de cero desactiva la caché o la extracción temporal de medios desde Git y respaldos. Atlas ajusta la caché al completar el siguiente análisis. Las copias se eliminan al cerrar la vista y se revisan las interrumpidas durante la siguiente extracción. Las sesiones e instantáneas tienen límites propios.");

    public override async Task EnterAsync()
    {
        var p = Shell.Options;
        Language = p.Language == "es" ? 1 : 0;
        Light = p.Light;
        Converter = p.ConverterExecutable;
        Git = p.GitExecutable;
        Editors = p.EditorRoot;
        Destination = p.BackupRoot;
        Large = p.LargeFileMiB;
        Limit = p.GitLimitMiB;
        policy??=await Task.Run(Shell.Engineering.Store.LoadStorage);
        CacheSize=policy.CacheMiB;
        CacheDays=policy.CacheDays;
        ComparisonSize=policy.ComparisonMiB;
        ExpireHours=policy.AbandonedHours;
        await base.EnterAsync();
    }

    [RelayCommand] Task SaveAsync() => Safe(async () =>
    {
        if(policy==null)return;
        var next=new AnalysisStorage((int)CacheSize,(int)CacheDays,(int)ComparisonSize,(int)ExpireHours).Validated();
        if(next!=policy)
        {
            await Task.Run(()=>Shell.Engineering.Store.SaveStorage(next));
            policy=next;
        }
        Shell.SaveOptions(Shell.Options with
        {
            Language = Language == 1 ? "es" : "en", Light = Light, EditorRoot = Editors.Trim(), BackupRoot = Destination.Trim(),
            ConverterExecutable = Converter.Trim(), GitExecutable = Git.Trim(),
            LargeFileMiB = (int)Large, GitLimitMiB = (int)Limit
        });
        Shell.Notify(L.Saved);
        await EnterAsync();
    });
    [RelayCommand] Task BrowseGitAsync() => Safe(async () =>
        Git = await Ui.File(L.GitPath, ["git.exe"]) ?? Git);
    [RelayCommand] Task BrowseConverterAsync() => Safe(async () =>
        Converter = await Ui.File(L.Converter, ["ffmpeg.exe"]) ?? Converter);
    [RelayCommand] Task BrowseEditorsAsync() => Safe(async () =>
        Editors = await Ui.Folder(L.EditorRoot, Editors) ?? Editors);
    [RelayCommand] Task BrowseBackupsAsync() => Safe(async () =>
        Destination = await Ui.Folder(L.BackupRoot, Destination) ?? Destination);
    [RelayCommand] Task OpenDataAsync() => Safe(() =>
    {
        Shell.Native.ShowFolder(Shell.DataPath);
        return Task.CompletedTask;
    });
}
