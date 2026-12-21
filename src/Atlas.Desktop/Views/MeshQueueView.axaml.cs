using Avalonia.Controls;

namespace Atlas.Desktop.Views;

public sealed partial class MeshQueueView : UserControl
{
    public MeshQueueView()=>InitializeComponent();
    void OnOpen(object? sender,Avalonia.Input.TappedEventArgs args)
    {
        if (DataContext is ModelsModel { Shell.Busy:false } vm) _ = vm.InspectJobAsync();
    }
    void OnKeys(object? sender,Avalonia.Input.KeyEventArgs args)
    {
        if (DataContext is not ModelsModel { Shell.Busy:false } vm) return;
        if (args.Key == Avalonia.Input.Key.Enter) _ = vm.InspectJobAsync();
        else if (args.Key == Avalonia.Input.Key.Space && vm.Selected?.CanCheck == true) vm.Selected.Marked = !vm.Selected.Marked;
        else if (args.Key == Avalonia.Input.Key.A && args.KeyModifiers == Avalonia.Input.KeyModifiers.Control) vm.MarkAll();
        else return;
        args.Handled = true;
    }
}
