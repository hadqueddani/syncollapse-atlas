using Avalonia.Controls;
using Avalonia.Input;

namespace Atlas.Desktop.Views;

public sealed partial class ProjectsView : UserControl
{
    public ProjectsView() => InitializeComponent();

    void Activate(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (DataContext is ProjectsModel page) _ = page.ActivateAsync();
    }
    void ProjectKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { Activate(sender, e); e.Handled = true; }
    }
}
