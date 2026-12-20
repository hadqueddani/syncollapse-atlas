using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
namespace Atlas.Desktop.Views;

public sealed partial class OptimizerView:UserControl
{
    public OptimizerView()
    {
        InitializeComponent();
        DragDrop.SetAllowDrop(this,true);
        AddHandler(DragDrop.DragOverEvent,DragOver);
        AddHandler(DragDrop.DropEvent,Drop);
    }
    void DragOver(object? sender,DragEventArgs e)
    {
        e.DragEffects=DataContext is OptimizerModel {Shell.Busy:false} && e.DataTransfer.Contains(DataFormat.File)?
            DragDropEffects.Copy:DragDropEffects.None;
        e.Handled=true;
    }
    void Drop(object? sender,DragEventArgs e)
    {
        if(DataContext is not OptimizerModel {Shell.Busy:false} vm)return;
        var paths=e.DataTransfer.TryGetFiles()?.Select(f=>f.TryGetLocalPath()).OfType<string>().ToArray();
        if(paths is {Length:>0})_=vm.ImportAsync(paths);
        e.Handled=true;
    }
    void OnKey(object? sender,KeyEventArgs e)
    {
        if(DataContext is not OptimizerModel vm)return;
        if(e.Key==Key.Enter)_=vm.CompareAsync();
        else if(e.Key==Key.Space && vm.Selected!=null)vm.Selected.Marked=!vm.Selected.Marked;
        else if(e.Key==Key.A && e.KeyModifiers==KeyModifiers.Control)vm.MarkAllCommand.Execute(null);
        else return;
        e.Handled=true;
    }
    void Inspect(object? sender,Avalonia.Interactivity.RoutedEventArgs e)
    {
        if(DataContext is OptimizerModel vm)_=vm.CompareAsync();
    }
}
