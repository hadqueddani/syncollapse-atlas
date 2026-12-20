using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed partial class OverviewModel(ShellModel shell) : SectionModel(shell)
{
    public override Area Area => Area.Overview;
    public IReadOnlyList<ProjectRow> Recent => Shell.Catalog.Where(p => p.LastOpenedUtc > 0).Take(8).Select(p => new ProjectRow(p, L)).ToList();
    public bool HasRecent => Shell.Catalog.Any(p => p.LastOpenedUtc > 0);
    [RelayCommand] Task SelectAsync(ProjectRow row) => Safe(() => Shell.SelectAsync(row.Data.Id));
}
