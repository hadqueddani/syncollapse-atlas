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

    public override Task EnterAsync()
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
        return base.EnterAsync();
    }

    [RelayCommand] Task SaveAsync() => Safe(() =>
    {
        Shell.SaveOptions(Shell.Options with
        {
            Language = Language == 1 ? "es" : "en", Light = Light, EditorRoot = Editors.Trim(), BackupRoot = Destination.Trim(),
            ConverterExecutable = Converter.Trim(), GitExecutable = Git.Trim(),
            LargeFileMiB = (int)Large, GitLimitMiB = (int)Limit
        });
        Shell.Notify(L.Saved);
        return EnterAsync();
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
