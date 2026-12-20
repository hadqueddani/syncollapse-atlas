using Avalonia.Controls;
using Avalonia.Input;

namespace Atlas.Desktop.Views;

public sealed partial class DiagnosticsView : UserControl
{
    public DiagnosticsView() => InitializeComponent();

    void ShowFile(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (DataContext is DiagnosticsModel page) _ = page.ShowAsync();
    }
    void FindingKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { ShowFile(sender,e); e.Handled = true; }
    }
}
