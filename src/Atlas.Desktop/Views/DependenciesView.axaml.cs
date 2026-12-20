using Avalonia.Controls;
using Avalonia.Input;

namespace Atlas.Desktop.Views;

public sealed partial class DependenciesView : UserControl
{
    public DependenciesView() => InitializeComponent();

    void SearchEnter(object? sender, KeyEventArgs e)
    {
        if (e.Key==Key.Enter && DataContext is DependenciesModel page) { _ = page.PickAsync(); e.Handled=true; }
    }
}
