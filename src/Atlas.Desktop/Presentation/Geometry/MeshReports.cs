using Atlas.Engineering;
using Atlas.Core;
using Atlas.Optimizer;
using Atlas.Optimizer.Geometry;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed partial class ModelsModel
{
    [RelayCommand] public Task ReportAsync()
    {
        var source = Scene ? Source : null;
        var result = Scene ? Result : null;
        MeshJob[] jobs = Scene ? [] : Targets(true).Select(x=>x.Job).ToArray();
        if (source == null && jobs.Length == 0) return Task.CompletedTask;
        return SaveGeometryAsync(Shell,options=>EngineeringBook.Geometry(jobs,source,result,options));
    }

    internal static Task SaveGeometryAsync(ShellModel Shell,Func<ReportOptions,EngineeringBook> build) =>
        Shell.RunAsync(Shell.L.MediaReport,async ct=>
    {
        var L=Shell.L;
        var Ui=Shell.Ui;
        EngineeringFormat[] modes = [EngineeringFormat.Html, EngineeringFormat.Csv, EngineeringFormat.Json];
        string masked=L.T("Mask paths and names","Ocultar rutas y nombres");
        string full=L.T("Include identifying fields","Incluir identificadores");
        var names=modes.Select(m=>m.ToString().ToUpperInvariant()+"   ·   "+masked)
            .Concat(modes.Select(m=>m.ToString().ToUpperInvariant()+"   ·   "+full)).ToArray();
        if(await Ui.Choose(L.MediaReport,names) is not int selection)return;
        if(selection>=3 && !await Ui.Confirm(L.MediaReport,L.T("This report contains file and part names, identifiers and paths. Review before sharing.",
            "El informe contendrá nombres de archivos y piezas, identificadores y rutas. Revísalo antes de compartirlo."),L.Continue))return;
        if(await Ui.Folder(L.MediaReport) is not { } folder)return;
        var options=new ReportOptions(L.Spanish,selection<3);
        var file=await Shell.Engineering.Reports.WriteAsync(folder,modes[selection%3],()=>build(options),ct,Shell.Progress());
        Shell.Notify(L.T("Report saved","Informe guardado")+"   ·   "+file,true);
    });
}
