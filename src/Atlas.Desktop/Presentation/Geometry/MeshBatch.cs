using Atlas.Core;
using Atlas.Optimizer;
using Atlas.Optimizer.Geometry;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed partial class ModelsModel
{
    public string[] Problems { get; private set; } = [];
    public bool HasProblems => Problems.Length != 0;
    public string ErrorsLabel => $"{L.MediaErrors}  ·  {Problems.Length:N0}";
    [ObservableProperty,NotifyPropertyChangedFor(nameof(CanStart),nameof(Status))] bool processing;
    [ObservableProperty,NotifyPropertyChangedFor(nameof(PauseLabel))] bool paused;
    [ObservableProperty,NotifyPropertyChangedFor(nameof(Status))] string batchStatus = "";
    string? currentJob;
    public string PauseLabel => Paused ? L.MediaResume : L.MediaPause;

    [RelayCommand] public Task ShowProblemsAsync() => Safe(async () =>
    {
        if (HasProblems) await Ui.Choose(L.MediaErrors,Problems);
    });

    public Task AddAsync(string[] paths) => Run(L.MToQueue,async ct=>
    {
        if (Editor.Value.Regions.Length > 0 && !await Ui.Confirm(L.MToQueue,L.T(
            "This batch will use the current settings without the open model’s protection masks.",
            "Este lote usará los ajustes actuales sin las protecciones del modelo abierto."),L.Continue)) return;
        var result = await work.Queue.AddModelsAsync(paths,Editor.Value with { Regions = [] },ct,Shell.Progress());
        Problems = result.Problems.Select(x=>L.MediaError(x.Code)+"    ·    "+x.Path).ToArray();
        Shell.SearchText = "";
        Tab = 1;
        await ReloadAsync(result.Added.FirstOrDefault()?.Id);
        Changed();
        Shell.Notify($"{L.MQueued}   +{result.Added.Length:N0}    ·    {L.MediaErrors}   {Problems.Length:N0}"+
            (result.Skipped>0 ? "    ·    "+L.T("Skipped","Omitidos")+"  "+result.Skipped.ToString("N0") : ""),HasProblems);
    });
    [RelayCommand] public Task EnqueueAsync() => Run(L.MToQueue,async ct=>
    {
        if (!CanPublish || Source == null) return;
        var job = await work.Queue.QueueModelAsync(Source,Editor.Value,ct);
        Shell.SearchText = "";
        Tab = 1;
        await ReloadAsync(job.Id);
    });
    [RelayCommand] public Task RetryAsync() => Run(L.MediaRetry,async ct=>
    {
        if (!Retryable || Selected == null) return;
        var next = await work.Queue.RetryModelAsync(Selected.Job.Id,ct);
        Shell.SearchText = "";
        Tab = 1;
        await ReloadAsync(next.Id);
    });

    MeshRow[] Targets(bool run = false) => Marked > 0 ? Rows.Where(x=>x.Marked).ToArray() :
        run ? Rows : Selected != null ? [Selected] : [];

    [RelayCommand] public Task EditAsync(string command) => Run(L.MQueued,async ct=>
    {
        var targets = Targets();
        if (!Pending || targets.Length == 0 || Processing) return;
        bool remove = command == "remove";
        MeshRecipe? recipe = command == "apply" ? Editor.Value with { Regions = [] } : null;
        int? priority = command == "first" ? 1 : command == "normal" ? 0 : null;
        if (remove || recipe != null)
        {
            string title = remove ? L.MediaRemove : L.MUse;
            var message = remove ? L.T("Only the queue entries will be removed. The original files will stay on disk.",
                "Solo se quitarán las tareas de la cola. Los archivos originales se conservarán.") :
                L.T("Replace settings on these jobs, including any local protection masks, with the current profile without masks.",
                    "Reemplaza los ajustes y las protecciones de estas tareas por el perfil actual sin máscaras.");
            if (!await Ui.Confirm(title,message,title,targets.Select(r=>r.PathLabel).ToArray())) return;
        }
        await work.Queue.EditModelsAsync(targets.Select(x=>x.Job.Id).ToArray(),recipe,priority,remove,ct);
        await ReloadAsync();
    });
    [RelayCommand] public Task ExportAsync() => Run(L.MExport,async ct=>
    {
        if (!CanPublish || Source == null) return;
        if (await Ui.Folder(L.MediaExternal,Destination) is not { } root) return;
        Destination = root;
        var job = await work.Queue.QueueModelAsync(Source,Editor.Value,ct);
        try
        {
            await ReloadAsync();
            await ProcessAsync([job.Id],root,ct);
        }
        finally
        {
            // A declined single export should not silently add work to the pending batch.
            if (!Processing && Scene)
            {
                await work.Queue.EditModelsAsync([job.Id],null,null,true,CancellationToken.None);
                await ReloadAsync();
            }
        }
    });

    [RelayCommand] public Task RunBatchAsync() => Run(L.MediaRun,async ct=>
    {
        if (!CanStart) return;
        var targets = Targets(true);
        if (await Ui.Folder(L.MediaExternal,Destination) is not { } root) return;
        Destination = root;
        await ProcessAsync(targets.Select(r=>r.Job.Id).ToArray(),root,ct);
    });

    async Task ProcessAsync(string[] ids,string root,CancellationToken ct)
    {
        var plan = await work.Queue.PlanModelsAsync(ids,root,KeepFolders,ct);
        var explanation = L.MGuide+" "+L.MOutNote+" "+L.T(
            "Node transforms are baked. Materials, shading and polygon reduction may differ. Check every level in the target reader.",
            "Las transformaciones se aplican. Materiales, sombreado y reducción pueden variar. Revisa cada nivel en el lector de destino.");
        if (plan.Jobs.Any(x=>x.Options.GenerateLods && x.Options.UnityGroup)) explanation+=" "+L.MUnityHelp;
        if (plan.Jobs.Any(x=>x.Options.Compress || x.Options.Quantize)) explanation+=" "+L.MCompNote;
        var entries = plan.Jobs.Select(j => $"{j.Source.Path}    →    {j.Destination}    [{j.Options.Format.ToString().ToUpperInvariant()}"+
            (j.Options.GenerateLods ? $" × {j.Options.Levels.Length}" : "")+ (j.Options.GenerateLods && j.Options.UnityGroup ? " + .atlaslod" : "") +$"  ·  {L.MeshName(j.Options.Preset)}]").ToArray();
        if (!await Ui.Confirm(L.MediaReview,explanation,L.MediaRun,entries)) return;
        ct.ThrowIfCancellationRequested();
        Shell.SearchText = "";
        Tab = 1;
        Processing = true; Paused = false;
        BatchStatus = L.MediaProcessing;
        var lookup = pending.ToDictionary(x=>x.Job.Id);
        int count = 0;
        var tick = new Progress<MeshEvent>(e=>
        {
            if (!Processing || !lookup.TryGetValue(e.Id,out var row)) return;
            currentJob = e.Id;
            row.Update(e);
            if (e.Job != null) { Selected = row; JobInfo(); }
            BatchStatus = $"{Math.Min(count+1,ids.Length):N0} / {ids.Length:N0}   ·   {row.Name}   ·   {row.State}";
            Shell.OperationItem = BatchStatus;
            Shell.UnknownProgress = false;
            Shell.Percent = Math.Min(100,(100.0*count+e.Percent)/ids.Length);
            if (e.Stage == "done") count++;
        });
        try
        {
            var result = await work.Queue.RunModelsAsync(plan,tick,ct);
            Shell.Notify($"{L.MediaVerified}   {result.Processed:N0}   ·   {L.MediaState(MediaStatus.Failed)}   {result.Failed:N0}"+
                $"   ·   {L.MediaState(MediaStatus.Cancelled)}   {result.Cancelled:N0}    ·    {Units.Size(result.OutputBytes)}",result.Failed>0);
        }
        finally
        {
            Processing = false;
            currentJob = null;
            Paused = false;
            offset = 0;
            Tab = 2;
            await ReloadAsync(ids[0]);
        }
    }
    [RelayCommand] public void Pause()
    {
        if (!Processing) return;
        work.Queue.Pause(!Paused);
        Paused = work.Queue.Paused;
    }
    [RelayCommand] public void StopFile()
    {
        if (Processing && currentJob is { } id) work.Queue.Cancel(id);
    }
}
