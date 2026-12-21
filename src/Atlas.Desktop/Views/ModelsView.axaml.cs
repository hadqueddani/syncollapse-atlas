using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
namespace Atlas.Desktop.Views;

public sealed partial class ModelsView:UserControl
{
    public ModelsView()
    {
        InitializeComponent();
        DragDrop.SetAllowDrop(this,true);
        AddHandler(DragDrop.DragOverEvent,DragOver);
        AddHandler(DragDrop.DropEvent,Drop);
    }
    void DragOver(object? sender,DragEventArgs e)
    {
        e.DragEffects=DataContext is ModelsModel {Shell.Busy:false} && e.DataTransfer.Contains(DataFormat.File)?
            DragDropEffects.Copy:DragDropEffects.None;
        e.Handled=true;
    }
    void Drop(object? sender,DragEventArgs e)
    {
        if(DataContext is not ModelsModel {Shell.Busy:false} vm)return;
        var paths=e.DataTransfer.TryGetFiles()?.Select(f=>f.TryGetLocalPath()).OfType<string>().ToArray();
        if(paths is {Length:>0})_=vm.ImportAsync(paths);
        e.Handled=true;
    }
}
