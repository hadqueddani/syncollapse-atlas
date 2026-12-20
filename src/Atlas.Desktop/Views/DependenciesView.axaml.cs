using Avalonia.Controls;
using Avalonia.Input;

namespace Atlas.Desktop.Views;

public sealed partial class DependenciesView : UserControl
{
    public DependenciesView()
    {
        InitializeComponent();
        Viewport.SizeChanged += (_, e) =>
        {
            var dense = e.NewSize.Height < 405;
            Network.Classes.Set("dense",dense);
            Connectors.Pitch = dense ? 47 : 67;
        };
    }

    void SearchEnter(object? sender, KeyEventArgs e)
    {
        if (e.Key==Key.Enter && DataContext is DependenciesModel page) { _ = page.PickAsync(); e.Handled=true; }
    }
}
