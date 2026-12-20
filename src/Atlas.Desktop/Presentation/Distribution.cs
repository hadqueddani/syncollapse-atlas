using Atlas.Core;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed partial class ShellModel
{
    [RelayCommand] public Task OpenDemoAsync()=>RunAsync(L.UseDemo,async ct=>
    {
        string? parent=await Ui.Folder(L.UseDemo);
        if (parent==null) return;
        string? name=await Ui.Prompt(L.UseDemo,L.DemoName+"\n"+parent,"Signal Harbor",L.CopyAndScan);
        if (name==null) return;
        var progress=Progress();
        var project=await Task.Run(()=>Manager.CopySampleAsync(parent,name,ct,progress),ct);
        try
        {
            await scanner.ScanAsync(project,ct,progress);
            Notify(L.ScanDone+"   ·   "+project.Name);
        }
        finally { await SelectAsync(project.Id,Area.Overview); }
    });

    [RelayCommand] public Task DocumentationAsync()=>TryAsync(()=>
    {
        Native.OpenDocument(AppContext.BaseDirectory,Guide);
        return Task.CompletedTask;
    });

    public string Guide => L.Spanish ? "Documentation/es.html" : "Documentation/index.html";

    [RelayCommand] public Task DocumentationFolderAsync()=>TryAsync(()=>
    {
        Native.ShowFolder(Path.Combine(AppContext.BaseDirectory,"Documentation"));
        return Task.CompletedTask;
    });
}
