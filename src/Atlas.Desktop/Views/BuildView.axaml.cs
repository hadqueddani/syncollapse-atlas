using Avalonia.Controls;
using Avalonia.Input;

namespace Atlas.Desktop.Views;

public sealed partial class BuildView : UserControl
{
    public BuildView()
    {
        InitializeComponent();
        // Keep a usable virtualized table below the treemap on small/high-DPI screens.
        SizeChanged+=(_,change)=>DistributionCharts.Height=Math.Clamp(change.NewSize.Height-489,108,204);
    }

    void TileSize(object? sender,SizeChangedEventArgs e)
    {
        if(sender is not Grid g || g.Children.Count<2 || g.Children[1] is not StackPanel label)return;
        label.IsVisible=e.NewSize.Width>=80 && e.NewSize.Height>=33;
        label.MaxWidth=Math.Max(0,e.NewSize.Width-16);
        label.Children[1].IsVisible=e.NewSize.Width>=94 && e.NewSize.Height>=54;
    }
}
