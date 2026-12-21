using Atlas.Core;
using Atlas.Infrastructure;
using Atlas.Optimizer;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed partial class OptimizerModel
{
    public string[] Modes=>[L.MediaExternal,L.MediaSibling,L.MediaReplace];
    public int Mode
    {
        get=>(int)Limits.Mode;
        set
        {
            if(value is <0 or >2 || value==Mode || Shell.Busy)return;
            SetLimits(Limits with {Mode=(OutputMode)value});
            OnPropertyChanged(nameof(Mode));
            OnPropertyChanged(nameof(IsExternal));
            OnPropertyChanged(nameof(IsReplace));
            OnPropertyChanged(nameof(Warnings));
            OnPropertyChanged(nameof(HasWarnings));
        }
    }
    public bool IsExternal=>Limits.Mode==OutputMode.External;
    public bool IsReplace=>Limits.Mode==OutputMode.Replace;
    public string Destination=>string.IsNullOrEmpty(Limits.Destination)?L.MediaBrowse:Limits.Destination;
    public decimal Workers {get=>Limits.Workers;set=>SetLimits(Limits with {Workers=(int)value});}
    public decimal Threads {get=>Limits.Threads;set=>SetLimits(Limits with {Threads=(int)value});}
    public decimal FileLimit {get=>Limits.FileLimitMiB;set=>SetLimits(Limits with {FileLimitMiB=(int)value});}
    public decimal TextureLimit {get=>Limits.TextureLimit;set=>SetLimits(Limits with {TextureLimit=(int)value});}
    public decimal VideoLimit {get=>Limits.VideoLimitKbps;set=>SetLimits(Limits with {VideoLimitKbps=(int)value});}
    public decimal PixelLimit {get=>Limits.MaxPixelsMi;set=>SetLimits(Limits with {MaxPixelsMi=(int)value});}
    public decimal Reserve {get=>Limits.ReserveMiB;set=>SetLimits(Limits with {ReserveMiB=(int)value});}
    void SetLimits(MediaSettings settings)
    {
        if(settings==Limits)return;
        Limits=settings.Validated() with {Mode=settings.Mode};
        ScheduleSave();
        OnPropertyChanged(nameof(Destination));
        OnPropertyChanged(nameof(Recommendation));
    }
    [RelayCommand] Task BrowseAsync()=>Safe(async()=>
    {
        if(await Ui.Folder(L.MediaExternal,Limits.Destination) is { } path)
            SetLimits(Limits with {Destination=path});
    });
    public string Details=>Selected is not { } row?"":string.Join("\n",new[]{
        row.Source.Info.Description,row.Source.Info.ColorSpace,row.Source.Info.ChannelLayout,
        row.Source.Info.Family==Family.Image?row.Source.Texture.ToString():null,
        row.Source.Unity.Location.ToString(),row.Source.Unity.Guid,"SHA-256  "+row.Source.Sha256,
        row.Source.Unity.Importer,L.Date(row.Source.Modified)
    }.Where(s=>!string.IsNullOrWhiteSpace(s)));
    public string OutputDetails=>Selected?.Job is not {Verified:true,Result:{ } result}?"":string.Join("\n",new[]{
        result.Info.Description,result.Encoder+"  ·  "+result.Engine+(result.Fallback?"  ·  CPU fallback":""),
        $"{result.ElapsedMs:N0} ms  ·  {DeltaText(Selected.Job.Delta!.Value)}",result.Path,"SHA-256  "+result.Sha256});
    public string QualityText=>Selected?.Job.Result is not { } result?"":string.Join("\n",new[]{
        result.Metric,
        result.PcmSha256!=null?L.T("Every decoded sample matches","Todas las muestras decodificadas coinciden"):null,
        result.IdenticalPixels?L.T("Compared pixels match","Píxeles comparados idénticos"):
            result.Psnr.HasValue?$"PSNR  {result.Psnr:N2} dB":null,
        result.Audio!=null?SoundText(result.Audio):null
    }.Where(s=>s!=null));
    public string RecipeText=>RecipeEditor.Describe(Editor.Value);
    public bool ShowParameters=>HasSelection && Selected is {Pending:false,InProgress:false};
    public string WarningLabel=>CanEdit?L.MediaWarnings:L.T("Conversion notes","Notas de conversión");
    public string RecordedRecipe=>!ShowParameters?"":DetailsFor(Selected!.Job);
    string DetailsFor(MediaJob job)
    {
        var r=job.Options;
        var lines=new List<string>{L.Date(job.Updated)+"  ·  "+Modes[(int)job.Mode],job.Preset,RecipeEditor.Describe(r)};
        if(r.Family==Family.Video)
        {
            string speed=r.Speed switch { Speed.Fast=>L.T("Fast","Rápida"), Speed.Slow=>L.T("Slow","Lenta"),
                _=>L.T("Balanced","Equilibrada") };
            lines.Add((r.Device switch { DeviceChoice.Hardware=>"GPU",DeviceChoice.Cpu=>"CPU",_=>"Auto" })+"  ·  "+speed);
            if(job.Source.Info.AudioTracks>0)
            {
                string f=MediaRules.AudioFormat(r);
                lines.Add(f switch
                {
                    "remove"=>L.T("No audio","Sin audio"),"copy"=>L.T("Copied audio track","Pista de audio copiada"),
                    _=>$"{f.ToUpperInvariant()}  ·  {r.AudioKbps} kb/s  ·  {MediaRules.Rate(job.Source.Info,r)} Hz  ·  "+
                        (r.Channels==ChannelMode.Original?L.MediaDefault:r.Channels.ToString())
                });
            }
        }
        if(r.Family==Family.Image && job.Source.Info.Profile)
            lines.Add(r.KeepProfile?L.MediaColor:L.T("Profile retention off","Conservación de perfil desactivada"));
        if(r.Family!=Family.Audio && job.Source.Info.Alpha)
            lines.Add(r.FlattenAlpha?L.MediaAlpha:L.T("Preserve alpha","Conservar alfa"));
        if(r.Normalize)lines.Add(L.MediaNormalize);
        if(r.DropExtras)lines.Add(L.MediaDropExtras);
        lines.Add(r.Strip?L.MediaStrip:L.T("Keep supported tags","Conservar etiquetas compatibles"));
        return string.Join("\n",lines);
    }
    public string RecoveryPath=>Selected?.Job.Backup??"";
    public bool HasRecommendation=>Recommendation.Length>0;
    public bool HasWarnings=>Warnings.Length>0;
    public string Recommendation=>Selected is { } r?string.Join("\n",MediaCatalog.Recommend(r.Source,Limits,r.Copies)
        .Select(a=>"• "+L.MediaWarning(a)+(a==Alert.Duplicate?$" × {r.Copies}":""))):"";
    public string Warnings
    {
        get
        {
            if(Selected is not { } row)return "";
            var j=row.Job;
            var notes=new List<string>();
            if(j.Error!=null)notes.Add(L.MediaError(j.Error)+(string.IsNullOrWhiteSpace(j.Detail)?"":"  ·  "+j.Detail));
            if(row.Pending)
            {
                try{MediaRules.Validate(j.Source,j.Options,Limits.Mode,Engine,Limits);}
                catch(MediaException ex){notes.Add(L.MediaError(ex.Code));}
            }
            notes.AddRange((row.Pending?MediaRules.Warnings(j.Source,j.Options,Limits.Mode):j.Warnings??[])
                .Distinct().Select(L.MediaWarning));
            return string.Join("\n",notes.Select(x=>"• "+x));
        }
    }
    public string PriorityLabel=>Selected?.High==true?L.MediaNormal:L.MediaPriority;

    void ScheduleSave()
    {
        persist?.Cancel();
        persist?.Dispose();
        persist=new();
        _=Debounce(persist.Token);
        async Task Debounce(CancellationToken ct)
        {
            try
            {
                await Task.Delay(300,ct);
                if(!ct.IsCancellationRequested && !shutDown)await Safe(FlushAsync);
            }
            catch(OperationCanceledException){ }
        }
    }
    async Task FlushAsync()
    {
        await saving.WaitAsync();
        try
        {
            var snapshot=dirty.Values.ToArray();
            var options=Limits;
            await Task.Run(()=>
            {
                if(snapshot.Length>0)work.Store.SaveJobs(snapshot);
                work.Store.Save(options);
            });
            foreach(var job in snapshot)if(dirty.GetValueOrDefault(job.Id)==job)dirty.Remove(job.Id);
        }
        finally {saving.Release();}
    }
    public void Edit(Recipe next,string name="Custom")
    {
        if(Shell.Busy)return;
        if(!Profiles && Selected is { Pending:true } row)
        {
            var value=row.Job with {Options=next,Preset=name,Updated=Units.Now};
            dirty[value.Id]=value;
            row.Update(value);
            if(profile?.Preset.Options!=next){profile=null;OnPropertyChanged(nameof(Profile));OnPropertyChanged(nameof(ProfileIndex));}
            ScheduleSave();
        }
        OnPropertyChanged(nameof(RecipeText));
        OnPropertyChanged(nameof(Warnings));
        OnPropertyChanged(nameof(HasWarnings));
    }
    IEnumerable<MediaRow> CheckedOrCurrent()=>HasChecked?Rows.Where(x=>x.Marked):Selected==null?[]:[Selected];
    [RelayCommand] Task ApplyAsync()=>ApplyOptions(false);
    [RelayCommand] Task ApplyAllAsync()=>ApplyOptions(true);
    Task ApplyOptions(bool all)=>Run(L.MediaParameters,async ct=>
    {
        var recipe=Editor.Value.Validate();
        var affected=Rows.Where(r=>r.Pending && (all||r.Marked) && r.Source.Info.Family==recipe.Family).ToList();
        if(affected.Count==0){Shell.Notify(L.MediaError("empty-queue"));return;}
        await FlushAsync();
        string name=Profile?.Name??"Custom";
        var batch=affected.Select(r=>r.Job with {Options=recipe,Preset=name,Updated=Units.Now}).ToArray();
        await Task.Run(()=>work.Store.SaveJobs(batch),ct);
        for(int i=0;i<batch.Length;i++)affected[i].Update(batch[i]);
        Shell.Notify(name+"  ·  "+L.FileQuantity(batch.Length));
        FilterRows();
    });

    [RelayCommand] public Task ImportFilesAsync()=>Safe(async()=>
    {
        if(Shell.Busy)return;
        var paths=await Ui.Files(L.MediaImport,Formats.Extensions.Select(e=>"*."+e).Concat(ModelsModel.Filters).ToArray());
        if(paths.Length>0)await ImportAsync(paths);
    });
    [RelayCommand] public Task ImportFolderAsync()=>Safe(async()=>
    {
        if(!Shell.Busy && await Ui.Folder(L.MediaFolder) is string path)await ImportAsync([path]);
    });
    [RelayCommand] public Task AnalyzeProjectAsync()=>Active!=null?ImportAsync([Active.Root],true):Shell.ShowProjectsAsync();
    public async Task ImportAsync(string[] paths,bool assetsOnly=false)
    {
        if(Shell.Busy)return;
        var geometry=paths.Where(p=>Atlas.Optimizer.Geometry.GeometryEngine.CanRead(p) && !Directory.Exists(p)).ToArray();
        if(geometry.Length==0){await AddMediaAsync(paths,assetsOnly);return;}
        if(geometry.Length!=paths.Length)
        {
            await AddMediaAsync(paths.Except(geometry).ToArray(),assetsOnly);
            if(Shell.HasNotice && Shell.Notice==L.Cancelled)return;
        }
        Shell.Models.RequestTab(geometry.Length==1 && geometry.Length==paths.Length?0:1);
        await Shell.NavigateAsync(Area.Models);
        await Shell.Models.ImportAsync(geometry);
    }
    Task AddMediaAsync(string[] paths,bool assetsOnly)=>Run(L.MediaAnalysis,async ct=>
    {
        await LoadAsync(ct);
        await FlushAsync();
        using var monitor=Measure();
        var result=await work.Catalog.AnalyzeAsync(paths,Engine,Limits,ct,Shell.Progress(),assetsOnly:assetsOnly);
        var existing=session.Where(x=>x.Pending).DistinctBy(r=>r.Path,RelativePath.Comparer)
            .ToDictionary(r=>r.Path,RelativePath.Comparer);
        var added=new List<MediaRow>();
        var modified=new List<(MediaRow Row,MediaJob Job)>();
        foreach(var input in result.Files)
        {
            if(!existing.TryGetValue(input.Path,out var row))
                added.Add(new(this,MediaJob.New(input,Atlas.Optimizer.Presets.Default(input))));
            else if(row.Source!=input)
                modified.Add((row,row.Job with {Source=input,Updated=Units.Now}));
        }
        var jobs=added.Select(r=>r.Job).Concat(modified.Select(p=>p.Job)).ToArray();
        await Task.Run(()=>work.Store.SaveJobs(jobs),ct);
        bulk=true;
        foreach(var row in session)row.Marked=false;
        bulk=false;
        session.AddRange(added);
        foreach(var pair in modified)pair.Row.Update(pair.Job);
        ProblemCount=result.ProblemCount;
        Problems=result.Problems.Select(p=>p.Path+"   ·   "+L.MediaError(p.Code)).ToList();
        Recount();
        await Shell.NavigateAsync(Area.Queue);
        ResetFilters();
        Selected=added.FirstOrDefault()??modified.FirstOrDefault().Row??Rows.FirstOrDefault();
        Shell.Notify($"{L.FileQuantity(result.Files.Count)}   ·   {L.T("cached","en caché")} {result.Reused:N0}   ·   {IssuesLabel}",Issues);
    });
    [RelayCommand] Task ShowIssuesAsync()=>Safe(()=>Ui.Choose(IssuesLabel,Problems));

    [RelayCommand] Task RemoveAsync()=>Run(L.MediaRemove,async ct=>
    {
        var rows=CheckedOrCurrent().Where(r=>r.Pending).ToArray();
        if(rows.Length==0)return;
        if(rows.Length>1 && !await Ui.Confirm(L.MediaRemove,L.T("Remove these jobs? Files on disk stay untouched.",
            "¿Quitar estos trabajos? Se conservan todos los archivos del disco."),L.MediaRemove,rows.Select(r=>r.Path).ToList()))return;
        await FlushAsync();
        var ids=rows.Select(r=>r.Job.Id).ToHashSet();
        await Task.Run(()=>work.Store.RemovePending(ids),ct);
        session.RemoveAll(r=>ids.Contains(r.Job.Id));
        Recount();FilterRows(true);
    });
    [RelayCommand] void ClearFinished()
    {
        if(Shell.Busy)return;
        session.RemoveAll(r=>!r.Pending);
        Recount();FilterRows(true);
    }
    [RelayCommand] void Prioritize()
    {
        if(Shell.Busy)return;
        int value=Selected?.High==true?0:1;
        foreach(var row in CheckedOrCurrent().Where(r=>r.Pending))
        {
            var job=row.Job with {Priority=value,Updated=Units.Now};
            row.Update(job);
            dirty[job.Id]=job;
        }
        ScheduleSave();Order=0;FilterRows();
    }
    [RelayCommand] Task RetryAsync()=>Run(L.MediaRetry,async ct=>
    {
        if(Selected is not { } row)return;
        var original=row.Job;
        var scan=await work.Catalog.AnalyzeAsync([original.Source.Path],Engine,Limits,ct,refresh:true);
        var refreshed=scan.Files.FirstOrDefault()??throw new MediaException(scan.Problems.FirstOrDefault()?.Code??"missing");
        var copy=MediaJob.New(refreshed,new(original.Preset,original.Options));
        await Task.Run(()=>work.Store.Save(copy),ct);
        var item=new MediaRow(this,copy);
        session.Add(item);
        Recount();
        await Shell.NavigateAsync(Area.Queue);
        ResetFilters();Selected=item;
    });
    [RelayCommand] Task RecoverAsync()=>Run(L.MediaRestore,async ct=>
    {
        if(Selected is not { } row || await Ui.Folder(L.MediaExternal) is not { } path)return;
        var saved=await Task.Run(()=>work.Transaction.RecoverCopyAsync(row.Job.Id,path,ct),ct);
        Shell.Notify(saved,true);
    });
    [RelayCommand] Task RevealAsync()=>Safe(()=>
    {
        if(Selected?.Job.Result is { } result)Shell.Native.Reveal(Path.GetDirectoryName(result.Path)!,Path.GetFileName(result.Path));
        return Task.CompletedTask;
    });
    [RelayCommand] Task ReportAsync(string? format)=>Run(L.MediaReport,async ct=>
    {
        var jobs=Rows.Where(r=>!HasChecked || r.Marked).Select(r=>r.Job).ToArray();
        if(jobs.Length==0 || await Ui.Folder(L.MediaReport) is not { } folder)return;
        var path=await Task.Run(()=>work.Exchange.ReportAsync(jobs,folder,format=="csv",ct),ct);
        Shell.Notify(path,true);
    });
    [RelayCommand] Task SaveProfileAsync()=>Run(L.MediaSaveProfile,async ct=>
    {
        var next=Editor.Value.Validate();
        var name=await Ui.Prompt(L.MediaSaveProfile,RecipeEditor.Describe(next),
            Profile is {BuiltIn:false}?Profile.Name:L.T("My preset","Mi perfil"),L.Save);
        if(name!=null)await SaveProfile(new(name.Trim(),next),ct);
    });
    async Task SaveProfile(Preset value,CancellationToken ct)
    {
        var found=Library.FirstOrDefault(x=>x.Name.Equals(value.Name,StringComparison.OrdinalIgnoreCase));
        if(found?.BuiltIn==true)throw new MediaException("reserved");
        if(found!=null && !await Ui.Confirm(L.MediaSaveProfile,
            L.T("Update this saved preset?","¿Actualizar este perfil guardado?")+"\n"+found.Name,L.Save))return;
        await Task.Run(()=>work.Store.Save(value),ct);
        await LoadLibraryAsync();
        if(Profiles)profile=Library.Single(p=>p.Name==value.Name);
        FilterRows();
        Shell.Notify(value.Name);
    }
    [RelayCommand] Task ImportProfileAsync()=>Run(L.MediaLoadProfile,async ct=>
    {
        if(await Ui.File(L.MediaLoadProfile,["*.json"]) is not { } path)return;
        var imported=await Task.Run(()=>work.Exchange.ImportPreset(path),ct);
        if(Library.Any(p=>p.Name.Equals(imported.Name,StringComparison.OrdinalIgnoreCase)))
        {
            var name=await Ui.Prompt(L.MediaLoadProfile,RecipeEditor.Describe(imported.Options),imported.Name+" 2",L.Save);
            if(name==null)return;
            imported=imported with {Name=name.Trim()};
        }
        await SaveProfile(imported,ct);
    });
    [RelayCommand] Task DeleteProfileAsync()=>Run(L.MediaDeleteProfile,async ct=>
    {
        if(Profile is not {BuiltIn:false} item || !await Ui.Confirm(L.MediaDeleteProfile,item.Name,L.MediaDeleteProfile))return;
        await Task.Run(()=>work.Store.RemovePreset(item.Name),ct);
        await LoadLibraryAsync();FilterRows();
    });
    [RelayCommand] Task ExportProfileAsync()=>Run(L.MediaExportProfile,async ct=>
    {
        if(await Ui.Folder(L.MediaExportProfile) is not { } destination)return;
        var preset=new Preset(Profile?.Name??"Custom",Editor.Value);
        Shell.Notify(await Task.Run(()=>work.Exchange.ExportPresetAsync(preset,destination,ct),ct),true);
    });
    public override IEnumerable<ActionItem> Actions()
    {
        yield return new(L.MediaFolder,ImportFolderAsync);
        if(Active!=null)yield return new(L.MediaAnalyze,AnalyzeProjectAsync);
        if(CanStart)yield return new(L.MediaStart,StartAsync);
        if(HasSelection)yield return new(IsAvailable?L.MediaCompare:L.MediaPreview,CompareAsync);
    }
}
