using Atlas.Engineering;
using Atlas.Infrastructure;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed partial class ModelsModel
{
    [RelayCommand] public Task CompareFileAsync()=>Run(L.MCompareFile,async ct=>
    {
        if(Source is not {} source || !Scene || await Ui.File(L.MCompareFile,Filters) is not {} path)return;
        var second=await engine.InspectAsync(path,ct);
        if(ct.IsCancellationRequested || Shell.Page!=this || Source!=source)return;
        await ShowComparisonAsync(new(source,second));
    });

    [RelayCommand] public Task CompareOutputAsync()=>Run(L.MDiff,async ct=>
    {
        if(Selected is not { Verified:true } job || OutputLevel==null)return;
        var pair=await new GeometryChanges(engine).CompareExportAsync(job.Job,OutputLevel.Value,ct);
        if(ct.IsCancellationRequested || Shell.Page!=this)return;
        await ShowComparisonAsync(pair);
    });

    async Task ShowComparisonAsync(GeometryPair pair)
    {
        Shell.Section<DiffModel>().Accept(pair,Tab);
        await Shell.NavigateAsync(Area.Diff);
    }
}
