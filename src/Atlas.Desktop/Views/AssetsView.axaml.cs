using Avalonia.Controls;
using Avalonia.Input;

namespace Atlas.Desktop.Views;

public sealed partial class AssetsView : UserControl
{
    public AssetsView() => InitializeComponent();

    void OpenFile(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (DataContext is AssetsModel page) _ = page.OpenExternalAsync();
    }
    void FileKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { OpenFile(sender, e); e.Handled = true; }
        else if (e.Key == Key.Space && DataContext is AssetsModel page && page.Playable)
        { page.PlayCommand.Execute(null); e.Handled = true; }
    }
    void FolderKey(object? sender, KeyEventArgs e)
    {
        if (DataContext is not AssetsModel page || page.SelectedFolder is not { } row) return;
        if (e.Key == Key.Enter || (e.Key == Key.Right && !row.Expanded) || (e.Key == Key.Left && row.Expanded))
        { _ = page.ToggleFolderAsync(row); e.Handled = true; }
    }
}
