using Atlas.Core;
using Atlas.Optimizer;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed partial class OptimizerModel
{
    [ObservableProperty] private string usage="";
    [ObservableProperty] private string batchInfo="";
    [ObservableProperty] private bool processing;
    [ObservableProperty] private bool paused;
    [ObservableProperty] private bool measuring;
    partial void OnPausedChanged(bool value)=>OnPropertyChanged(nameof(PauseLabel));
    public string PauseLabel=>Paused?L.MediaResume:L.MediaPause;
    public bool CanStopFile=>Processing && Selected?.InProgress==true;

    private sealed class Lifetime(Action dispose):IDisposable { public void Dispose()=>dispose(); }
    IDisposable Measure()
    {
        var source=new CancellationTokenSource();
        Measuring=true;
        Usage="";
        _=ReadMeterAsync(source.Token);
        return new Lifetime(()=>{source.Cancel();source.Dispose();Measuring=false;Usage="";});
    }
    async Task ReadMeterAsync(CancellationToken ct)
    {
        try
        {
            using var meter=await Task.Run(()=>new ResourceMeter(work.Tools),ct);
            while(!ct.IsCancellationRequested)
            {
                await Task.Delay(550,ct);
                var sample=await Task.Run(meter.Sample,ct);
                if(ct.IsCancellationRequested || shutDown)return;
                string gpu=sample.Gpu.HasValue?$"{sample.Gpu:N0}%":"—";
                Usage=$"CPU {sample.Cpu:N0}%   ·   GPU {gpu}   ·   RAM {Units.Size(sample.Memory)}";
            }
        }
        catch(OperationCanceledException){ }
        catch(Exception ex) when(ex is not OutOfMemoryException){if(!ct.IsCancellationRequested)Usage=L.MediaUnavailable;}
    }

    [RelayCommand] void Pause()
    {
        work.Queue.Pause(!work.Queue.Paused);
        Paused=work.Queue.Paused;
    }
    [RelayCommand] void StopFile()
    {
        if(Selected!=null)work.Queue.Cancel(Selected.Job.Id);
    }
    string ReviewLine(MediaJob j)
    {
        var options=j.Options;
        string recipe=RecipeEditor.Describe(options);
        if(options.Family==Family.Video)recipe+="  ·  "+options.Device+"  ·  "+options.Speed+"  ·  "+options.Sound;
        if(options.Normalize)recipe+="  ·  −16 LUFS";
        if(options.Strip)recipe+="  ·  "+L.MediaStrip;
        string warnings=string.Join("\n",j.Warnings?.Select(a=>"   "+L.MediaWarning(a))??[]);
        return $"{j.Source.Path}   ·   {Units.Size(j.Source.Size)}\n"+
            (j.Error==null?$"→  {j.Output}   ·   {recipe}":"×  "+L.MediaError(j.Error))+
            (warnings.Length==0?"":"\n"+warnings);
    }
    [RelayCommand] public Task StartAsync()=>Run(L.MediaReview,async ct=>
    {
        var chosen=Rows.Where(r=>r.Pending && (!HasChecked || r.Marked)).ToArray();
        if(chosen.Length==0)return;
        StopPreview();
        if(IsExternal && !Directory.Exists(Limits.Destination))
        {
            var folder=await Ui.Folder(L.MediaExternal,Limits.Destination);
            if(folder==null){LoadPreview();return;}
            SetLimits(Limits with {Destination=folder});
        }
        await FlushAsync();
        if(tool!=Shell.Options.ConverterExecutable)await DiscoverAsync(ct);
        var limits=Limits;
        var items=chosen.Select(r=>r.Job).ToArray();
        var plan=await Task.Run(()=>work.Planner.Prepare(items,limits.Mode,limits,Engine,ct),ct);
        var lines=await Task.Run(()=>plan.Jobs.Select(ReviewLine).ToArray(),ct);
        var text=Modes[(int)plan.Mode]+"    ·    "+L.FileQuantity(plan.Jobs.Count-plan.Blocked)+"    ·    "+
            L.T("Estimated disk budget","Espacio estimado")+"  "+Units.Size(plan.EstimatedBytes)+"\n"+
            (plan.Blocked>0?$"{plan.Blocked} "+L.T("blocked jobs will be logged as failed. ","archivos bloqueados se registrarán como fallidos. "):"")+
            (IsReplace?L.MediaReplaceHelp:L.T("New files only. No existing files will be overwritten.",
                "Solo se crearán archivos nuevos. Los existentes se conservan."));
        if(!await Ui.Confirm(L.MediaReview,text,L.MediaRun,lines)){LoadPreview();return;}
        string? confirmation=null;
        if(plan.Mode==OutputMode.Replace && plan.Blocked<plan.Jobs.Count)
        {
            if(!await Ui.Confirm(L.MediaReplace,L.T(
                "This changes the listed originals in place. Each replacement requires a verified recovery copy in local Atlas data. Unity may reimport the assets. Keep the Editor closed.",
                "Cambiarán los originales de la lista. Cada reemplazo exige un respaldo verificado en los datos locales de Atlas. Unity puede reimportar los recursos. Mantén cerrado el Editor."),
                L.MediaReplace,plan.Jobs.Where(j=>j.Error==null).Select(j=>j.Source.Path).ToArray()))
            {LoadPreview();return;}
            confirmation=plan.Batch;
            await Shell.BeforeConversionAsync(plan,ct);
        }
        ct.ThrowIfCancellationRequested();
        Shell.OperationText=L.MediaProcessing;
        Shell.UnknownProgress=false;
        Processing=true;
        Paused=false;
        var map=chosen.ToDictionary(r=>r.Job.Id);
        int finished=0,sum=0;
        long delta=0;
        bool accept=true;
        var progress=new Progress<MediaEvent>(evt=>
        {
            if(!accept||shutDown || !map.TryGetValue(evt.Id,out var row))return;
            sum+=evt.Percent-row.Percent;
            row.Report(evt);
            if(evt.Stage=="done")
            {
                finished++;
                delta+=evt.Job?.Delta??0;
            }
            if(evt.Job!=null && row==Selected)NotifyEditor();
            Shell.Percent=(double)sum/chosen.Length;
            Shell.OperationItem=$"{finished:N0} / {chosen.Length:N0}    ·    {row.Name}";
            BatchInfo=$"{L.MediaActive} {work.Queue.Active}    ·    {finished:N0}/{chosen.Length:N0}    ·    {L.MediaChange} {DeltaText(delta)}";
        });
        using var monitor=Measure();
        try
        {
            var result=await work.Queue.RunAsync(plan,progress,ct,confirmation);
            var note=$"{result.Processed} {L.MediaCompleted.ToLowerInvariant()}    ·    {result.Failed} {L.MediaFailed.ToLowerInvariant()}"+
                $"    ·    {L.MediaChange} {DeltaText(result.Saved)}";
            if(result.Pending+result.Cancelled>0)note+="    ·    "+L.Cancelled;
            Shell.Notify(note,result.Failed>0);
        }
        finally
        {
            accept=false;
            Processing=Paused=false;
            historyLoaded=false;
            BatchInfo="";
            // Reconcile from the committed journal even if dispatcher progress was coalesced at shutdown.
            var current=await Task.Run(()=>work.Store.GetBatch(plan.Batch));
            Shell.Conversions(current);
            bulk=true;
            try
            {
                foreach(var job in current)
                {
                    if(!map.TryGetValue(job.Id,out var row))continue;
                    row.Update(job);
                    row.Marked=false;
                }
            }
            finally {bulk=false;}
            if(limits.Mode==OutputMode.Replace)ModeAfterReplace();
            await StatisticsAsync();
            if(History)await HistoryAsync();
            Recount();
            FilterRows(true);
        }
    });

    void ModeAfterReplace()
    {
        Limits=Limits with {Mode=OutputMode.External};
        OnPropertyChanged(nameof(Mode));
        OnPropertyChanged(nameof(IsReplace));
        OnPropertyChanged(nameof(IsExternal));
    }
}
