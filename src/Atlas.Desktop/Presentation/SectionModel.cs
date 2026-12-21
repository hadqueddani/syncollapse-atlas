using Atlas.Core;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Atlas.Desktop;

public enum Area { Overview, Projects, Assets, Storage, Dependencies, VersionControl, Backups, Diagnostics, Settings, Optimizer, Images, Audio, Video, Queue, History, Presets, Builds, Memory, Smart, Performance, Intelligence, Diff, Automation, Models }
public sealed record Navigation(Area Area, string Title, string Icon, string Hint, bool SectionStart=false);
public sealed record ActionItem(string Title, Func<Task> Execute);

public abstract class SectionModel(ShellModel shell) : ObservableObject
{
    public ShellModel Shell { get; } = shell;
    public Words L => Shell.L;
    public Project? Active => Shell.Active;
    public IInteraction Ui => Shell.Ui;
    public abstract Area Area { get; }
    public virtual object Inspector => Shell;
    public virtual void Leave() { }
    public virtual Task EnterAsync() { Changed(); return Task.CompletedTask; }
    public virtual Task RefreshAsync() => EnterAsync();
    public virtual IEnumerable<ActionItem> Actions() => [];
    public void Changed() => OnPropertyChanged(string.Empty);
    protected Task Run(string task, Func<CancellationToken, Task> operation) => Shell.RunAsync(task, operation);
    protected Task Safe(Func<Task> operation) => Shell.TryAsync(operation);
}
