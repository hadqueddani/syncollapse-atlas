using Atlas.Core;
using Atlas.Engineering;
using Atlas.Infrastructure;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed partial class SmartModel
{
    [RelayCommand] public Task ExecutePlanAsync()=>Run(L.SmartApply,async ct=>
    {
        if(!Here || Active is not {} p || plan is not {Ready:true} current || !Preview || stepRows.Length!=current.Steps.Length)return;
        if(context!=Context() || current.Project!=p.Id || p.ScannedUtc!=current.Scanned)throw new EngineeringException("stale");
        var items=stepRows.Select(row=>row.Index+".  "+row.Step.Path+"    ·    "+E.Name(row.Step.Risk)+"    ·    "+row.Proposal+
            (row.Step.Execution==Execution.EditorReview?"    ·    "+row.Step.Path+".meta":"")).ToArray();
        string details=p.Name+"   ·   "+GitLabel(current.Git)+"   ·   "+BenefitText(current.AuthorizedScope);
        string action=current.Editor?L.SmartUpload:L.SmartLocal;
        string caution=current.Editor?
            T("Atlas will back up the source files and their .meta files. Applying the request in Unity can change quality, global settings and import time. Check dependent scenes and timing.",
              "Atlas respaldará los originales y sus .meta. La ejecución en Unity puede afectar la calidad, los ajustes globales y el tiempo de importación. Revisa escenas y sincronización."):
            L.ReviewWarning;
        if(!await Ui.Confirm(L.SmartReview,details+"\n"+caution,L.SmartApply,items))return;
        var output=current.Editor?await OutputFolder(p):null;
        if(current.Editor && output==null)return;
        bool started=false;
        try
        {
            var trusted=await Trust(p,ct);
            started=true;
            var record=await Hub.Executor.PrepareAsync(p,current,trusted,ct,Shell.Progress());
            ct.ThrowIfCancellationRequested();
            string target=current.Editor?T("Write the request outside this project? Unity will require a second approval.",
                "¿Crear la solicitud fuera del proyecto? Unity exigirá una aprobación adicional."):
                T("Move exactly these generated files to recovery now? Unity may regenerate them. Logs may disappear from the project.",
                "¿Mover estos archivos generados a recuperación? Unity puede regenerarlos. Los registros pueden desaparecer del proyecto.");
            string summary=L.SmartBackup+"   ·   "+E.Size(record.BackedUp)+"   ·   SHA-256\n"+details+"\n"+target;
            if(!await Ui.Confirm(action,summary,action,items))
            {
                await Task.Run(()=>Hub.Executor.Cancel(p,current.Id));
                Shell.Notify(L.ReviewCancelled);return;
            }
            ct.ThrowIfCancellationRequested();
            if(!Here || current!=plan || context!=Context())throw new EngineeringException("stale");
            if(!ReferenceEquals(trusted,await Trust(p,ct)))throw new EngineeringException("gitReview");
            await Shell.BeforeChangesAsync(p,current.Steps.Select(x=>x.Path),ct);
            var saved=current.Editor?
                await Hub.Executor.RequestEditorAsync(p,current.Id,current.Id,trusted,output!,ct):
                await Hub.Executor.ApplyLocalAsync(p,current.Id,current.Id,trusted,ct,Shell.Progress());
            ResultMessage(saved);
        }
        finally
        {
            if(started)
            {
                // A declined review or a failed packet write must never leave a reusable authorization.
                await Task.Run(()=>
                {
                    if(Hub.Store.HistoryOfActions(p.Id,2000).Any(x=>x.Id==current.Id && x.State==ActionState.Prepared))
                        Hub.Executor.Cancel(p,current.Id);
                });
                await ReloadAction(p,current.Id);
            }
        }
    });
    async Task<string?> OutputFolder(Project project)
    {
        var folder=await Ui.Folder(T("Separate folder for the Unity request","Carpeta separada para la solicitud de Unity"));
        if(folder==null)return null;
        await Task.Run(()=>SafeFileSystem.Separate(project.Root,SafeFileSystem.Root(folder)));
        return folder;
    }
    void ResultMessage(ActionRecord action)
    {
        if(action.Issue!="")Shell.Notify(E.Message(action.Issue),true);
        else Shell.Notify(E.Name(action.State)+"   ·   "+action.Plan.Id[..8]);
    }
    async Task ReloadAction(Project p,string id)
    {
        if(Active?.Id!=p.Id)return;
        ClearBatch();ClearJournal();ClearFiltersCore();
        actionId=id;
        tab=3;
        Hub.Estimates=null;
        await Shell.SelectAsync(p.Id);
    }
    [RelayCommand] public Task ReconcileAsync()=>Run(L.SmartReceipt,async ct=>
    {
        if(!Here || Active is not {} p || job is not {} action || !Awaiting)return;
        var saved=await Hub.Executor.ReconcileEditorAsync(p,action.Plan.Id,ct,Shell.Progress());
        await ReloadAction(p,action.Plan.Id);
        ResultMessage(saved);
    });
    [RelayCommand] public Task RestoreAllAsync()=>RestoreAsync(null);
    public Task RestoreAsync(string? path)=>Run(L.SmartRestore,async ct=>
    {
        if(!Here || Active is not {} p || job is not {} action || !Restorable)return;
        var plan=action.Plan;
        var done=action.Results.Where(x=>x.Reverted).Select(x=>x.Path).ToHashSet();
        var paths=plan.Steps.Where(x=>!done.Contains(x.Path) && (plan.AssetReview?.Includes(x.Path,path)??(path==null || path==x.Path)))
            .Select(x=>x.Path+(plan.Editor?".meta":"")).ToArray();
        if(paths.Length==0)return;
        var caution=plan.Editor?
            T("Request a return to the verified importer metadata. Changed files block the request. Approve it separately in Unity.",
              "Solicita recuperar los metadatos verificados. Los archivos cambiados bloquean la solicitud. Confírmala también en Unity."):
            T("Restore these files from the verified copies. Any conflicting file will block restoration.",
              "Restaura estos archivos desde sus copias verificadas. Un archivo en conflicto bloqueará la restauración.");
        if(!await Ui.Confirm(L.SmartRestore,caution,plan.Editor?L.SmartUpload:L.Restore,paths))return;
        var directory=plan.Editor?await OutputFolder(p):null;
        if(plan.Editor && directory==null)return;
        try
        {
            var result=plan.Editor?
                await Hub.Executor.RequestEditorAsync(p,plan.Id,plan.Id,await Trust(p,ct),directory!,ct,true,path):
                await Hub.Executor.RestoreAsync(p,plan.Id,true,ct,path,Shell.Progress());
            ResultMessage(result);
        }
        finally{await ReloadAction(p,plan.Id);}
    });

    [RelayCommand] Task OpenRecoveryAsync()=>Safe(async()=>
    {
        if(job==null)return;
        var path=await Task.Run(()=>SafeFileSystem.Root(Hub.Executor.RecoveryFolder(job.Plan.Id)));
        Shell.Native.ShowFolder(path);
    });
    [RelayCommand] Task RequestFileAsync()=>Safe(async()=>
    {
        if(job is not {Request.Length:>0} record)return;
        string path=await Task.Run(()=>SafeFileSystem.ExistingFile(record.Request));
        await Ui.Copy(path);
        Shell.Native.ShowFolder(Path.GetDirectoryName(path)!);
        Shell.Notify(L.Copied);
    });

    [RelayCommand] public Task CompareBuildsAsync()=>Run(L.SmartCompare,async ct=>
    {
        if(job is not {} record || !EditorResult)return;
        var candidates=Hub.BuildHistory.Where(EngineeringWorkspace.IsPlayer).ToArray();
        if(candidates.Length<2){Shell.Notify(L.EngNoBaseline,true);return;}
        var choices=Choices(candidates.OrderByDescending(c=>c.Id==record.Plan.BuildId));
        if(await Ui.Choose(L.MemBefore,choices.Select(c=>c.Label).ToArray()) is not int left)return;
        var earlier=choices[left].Value!;
        var next=choices.Where(c=>c.Id!=earlier.Id).ToArray();
        if(await Ui.Choose(L.MemAfter,next.Select(c=>c.Label).ToArray()) is not int right)return;
        var newer=next[right].Value!;
        await LinkBuilds(record,earlier,newer,ct);
    });

    async Task<BuildDelta> ComparePair(Capture earlier,Capture newer,CancellationToken ct)
    {
        var a=await Hub.BuildViews.LoadAsync(earlier,ct);
        var b=await Hub.BuildViews.LoadAsync(newer,ct);
        var metric=a.Packed.Length>0 && b.Packed.Length>0?BuildMetric.Packed:BuildMetric.Output;
        return await Task.Run(()=>BuildComparison.Compare(a,b,metric,ct),ct);
    }

    async Task LinkBuilds(ActionRecord record,Capture earlier,Capture newer,CancellationToken ct)
    {
        if(earlier.Project!=record.Plan.Project || newer.Project!=earlier.Project || earlier.Id==newer.Id)
            throw new EngineeringException("projectMismatch");
        var delta=await ComparePair(earlier,newer,ct);
        ct.ThrowIfCancellationRequested();
        if(!Here || job!=record || ProjectId!=record.Plan.Project)return;
        var choice=new BuildPair(record.Utc,record.Events?.Length??0,earlier.Id,newer.Id,earlier.Digest,newer.Digest);
        await Task.Run(()=>Hub.Store.SavePreference(record.Plan.Project,ComparisonKey(record),choice),ct);
        if(!Here || job!=record || ProjectId!=record.Plan.Project)return;
        verifiedBuild=delta;
        await HistoryRows(ct);
        InspectAction();
        Changed();
    }
    [RelayCommand] public Task RebuildAsync()=>Safe(async()=>
    {
        if(!EditorResult || Active is not {} project || job is not {} record)return;
        if(OperatingSystem.IsWindows())
        {
            string open=T("Open Unity and use the project’s build process","Abrir Unity y usar el proceso de compilación del proyecto");
            if(await Ui.Choose(L.SmartRebuild,[WindowsBuildTitle,open]) is not int choice)return;
            if(choice==0)
            {
                await Run(WindowsBuildTitle,async ct=>
                {
                    var before=Hub.BuildHistory.FirstOrDefault(c=>c.Id==record.Plan.BuildId && EngineeringWorkspace.IsPlayer(c));
                    if(await RequestBuild(project,ct) is not {} created)return;
                    if(before!=null)await LinkBuilds(record,before,created,ct);
                    else {await HistoryRows(ct);InspectAction();Changed();}
                });
                return;
            }
        }
        string path="Tools → SYNCOLLAPSE Atlas → Build → Build Windows x64 with details…";
        if(!await Ui.Confirm(L.SmartRebuild,T("In the matching Unity Editor use ","En la versión correspondiente del editor usa ")+path+
            "\n\n"+T("Use the same scenes, settings and target. Import the new JSON in Build Analyzer, then compare outputs here.",
            "Conserva escenas, ajustes y plataforma. Importa el nuevo JSON en Compilaciones y compara aquí el resultado."),L.OpenProject))return;
        await Shell.OpenAsync();
    });

    [RelayCommand] Task OpenComparisonAsync()=>Safe(async()=>
    {
        if(verifiedBuild is not {} delta)return;
        await Hub.SaveAsync(Prefs with {BuildId=delta.To.Id,Baseline=delta.From.Id});
        await Shell.NavigateAsync(Area.Builds);
        await Shell.Section<BuildModel>().ShowComparisonAsync(delta.From.Id,delta.Metric);
    });
}
