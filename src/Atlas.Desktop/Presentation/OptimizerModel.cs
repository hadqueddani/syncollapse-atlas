using Atlas.Core;
using Atlas.Infrastructure;
using Atlas.Optimizer;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed partial class OptimizerModel : SectionModel,IDisposable,Controls.IMediaDisplay
{
    bool Controls.IMediaDisplay.Alpha=>Selected?.Source.Info.Alpha==true;
    readonly MediaWorkspace work;
    readonly List<MediaRow> session=[];
    readonly List<MediaRow> history=[];
    readonly Dictionary<string,MediaJob> dirty=[];
    readonly SemaphoreSlim saving=new(1);
    const int PageSize=250;
    int offset;
    bool hasNext,loaded,historyLoaded,bulk,shutDown;
    Area tab=Area.Optimizer;
    string query="";
    string? tool;
    CancellationTokenSource? searching,persist;
    Task? discovery;
    MediaRow? selected;
    RecipeItem? profile;
    public OptimizerModel(ShellModel shell,MediaWorkspace workspace):base(shell)
    {
        work=workspace;
        Limits=new MediaSettings(FileLimitMiB:(int)Shell.Options.LargeFileMiB).Validated();
        Editor=new(this,Atlas.Optimizer.Presets.BuiltIn[0].Options);
    }

    public override Area Area=>tab;
    public override object Inspector=>this;
    public bool Home=>tab==Area.Optimizer;
    public bool Profiles=>tab==Area.Presets;
    public bool History=>tab==Area.History;
    public bool Listing=>!Home&&!Profiles;
    public bool Working=>Listing&&!History;
    public bool FilesPage=>Listing&&!Comparing;
    public bool ShowTotals=>Home || Listing;
    public bool HasRows=>Rows.Count>0;
    public bool Empty=>!HasRows;
    public bool EmptyQueue=>session.Count==0;
    public bool HasPending=>session.Any(r=>r.Pending);
    public bool HasMore=>hasNext;
    public bool HasPrevious=>offset>0;
    public bool Issues=>ProblemCount>0;
    public bool HasSelection=>Selected!=null && Listing;
    public bool IsAvailable=>Selected!=null && Selected.Job.Verified;
    public bool CanRecover=>Selected?.Job.Backup!=null;
    public bool CanRetry=>HasSelection && !Selected!.Pending && !Selected.InProgress;
    public bool CanEdit=>Profiles || HasSelection && Selected!.Pending;
    public bool ShowEdit=>CanEdit && !Comparing;
    public bool ShowFile=>HasSelection && !Comparing;
    public bool CanStart=>Working && VisiblePending>0;
    public bool CanRemove=>Working && HasSelection && Selected!.Pending;
    public bool HasFinished=>Working && session.Any(r=>!r.Pending && !r.InProgress);
    public bool ShowEngine=>Home || Listing && !HasSelection;
    public bool ProfileOnly=>!Profiles;
    public bool RemovablePreset=>Profiles && Profile is { BuiltIn:false };
    public bool HasEngine=>Engine.Tools!=null;
    public bool EngineNotice=>Engine.Issue!=null;
    public int ProblemCount {get;private set;}
    public List<string> Problems {get;private set;}=[];
    public string IssuesLabel=>L.MediaErrors+" · "+ProblemCount;
    public string Title=>Shell.Current?.Title??"AssetOptimizer";
    public string EmptyTitle=>History?L.MediaNoHistory:!EmptyQueue?L.NoMatch:L.MediaQueueEmpty;
    public Capabilities Engine {get;private set;}=Capabilities.Native();
    public MediaSettings Limits {get;private set;}
    public MediaStats Totals {get;private set;}=new(0,0,0,0);
    public IReadOnlyList<MediaRow> Rows {get;private set;}=[];
    public IReadOnlyList<MediaRow> Recent {get;private set;}=[];
    public IReadOnlyList<MediaSummary> Summary {get;private set;}=[];
    public IReadOnlyList<RecipeItem> Library {get;private set;}=[];
    public IReadOnlyList<RecipeItem> LibraryRows {get;private set;}=[];
    public IReadOnlyList<RecipeItem> ForType {get;private set;}=[];
    public RecipeEditor Editor {get;private set;}
    public string[] Extensions {get;private set;}=[];
    public string[] Filters=>[L.T("All files","Todos"),L.MediaPending,L.MediaFailed,L.MediaCompleted,
        L.T("Duplicates","Duplicados"),L.T("Recommendations","Recomendaciones"),L.MediaMarked];
    public string[] Orders=>[L.T("Priority","Prioridad"),L.Name,L.Size,L.MediaFormat];
    public int Marked {get;private set;}
    public int VisiblePending {get;private set;}
    public string Tally {get;private set;}="";
    public string Range=>Rows.Count==0?"—":$"{offset+1:N0}–{offset+Rows.Count:N0}";
    public bool HasChecked=>Marked>0;
    public bool AllChecked=>HasRows && Marked==Rows.Count;
    public string MarkLabel=>AllChecked?L.MediaDeselect:L.MediaSelect;
    public string StartLabel=>L.MediaStart+"  ·  "+VisiblePending.ToString("N0");
    public string EngineName=>Engine.Version+"  ·  "+(Engine.Tools==null?L.MediaNative:Engine.Tools.Bundled?L.MediaBundled:L.MediaCustomTool);
    public string VideoEncoders=>string.Join("  ·  ",Formats.VideoCodecs.Where(c=>Engine.Cpu(c)!=null));
    public string Hardware=>Engine.ActiveHardware.Length==0?L.MediaUnavailable:string.Join("  ·  ",Engine.ActiveHardware);
    public string AvailableText=>string.Join("\n",Enum.GetValues<Family>().Select(f=>
        string.Join("  ·  ",Engine.Available(f).Select(x=>x.ToUpperInvariant()))).Where(s=>s.Length>0));
    public string EngineIssue=>L.MediaError(Engine.Issue);
    public string TotalDifference=>DeltaText(Totals.Difference);
    public string TotalInput=>Units.Size(Totals.Before);
    public string TotalOutput=>Units.Size(Totals.After);
    public string TotalLabel=>$"{Totals.Completed:N0} {L.MediaCompleted.ToLowerInvariant()}  ·  {TotalDifference} {L.MediaChange.ToLowerInvariant()}";
    (int Pending,long Bytes,int Review) models;
    public string PendingLabel=>L.MediaPending+"  "+(session.Count(r=>r.Pending)+models.Pending).ToString("N0");
    public bool ModelLink=>History || tab==Area.Queue;
    public string ModelSection=>History?L.MRecent:L.MQueued+"  "+models.Pending.ToString("N0");
    [RelayCommand] public Task ModelJobsAsync()=>Safe(()=>
    {
        Shell.Models.RequestTab(History?2:models.Pending>0 || !Home?1:0);
        return Shell.NavigateAsync(Area.Models);
    });
    public static string DeltaText(long amount)=>(amount<0?"−":"")+Units.Size(Math.Abs(amount));
    public MediaRow? Selected
    {
        get=>selected;
        set
        {
            if(bulk || value==selected)return;
            if(value==null && Rows.Count>0 && selected!=null && Rows.Contains(selected))return;
            selected=value;
            SelectEditor();
        }
    }
    public int ExtensionIndex
    {
        get=>Math.Max(0,Array.IndexOf(Extensions,Extension));
        set {if(value>=0 && value<Extensions.Length && !bulk)Extension=Extensions[value];}
    }
    public int ProfileIndex
    {
        get=>profile==null?-1:Array.IndexOf(ForType.ToArray(),profile);
        set {if(value>=0 && value<ForType.Count && Listing)Profile=ForType[value];}
    }
    public RecipeItem? Profile
    {
        get=>profile;
        set
        {
            if(value==null || value==profile || bulk || Shell.Busy)return;
            if(!Profiles && value.Preset.Options.Family!=Selected?.Source.Info.Family)return;
            profile=value;
            Editor=new(this,value.Preset.Options);
            if(!Profiles)Edit(Editor.Value,value.Name);
            NotifyEditor();
        }
    }
    void SelectEditor()
    {
        if(Selected!=null && Listing)
        {
            var job=Selected.Job;
            ForType=Library.Where(x=>x.Preset.Options.Family==job.Source.Info.Family).ToArray();
            profile=ForType.FirstOrDefault(x=>x.Preset.Name==job.Preset && x.Preset.Options==job.Options);
            Editor=new(this,job.Options);
        }
        else if(Profiles)
        {
            profile=LibraryRows.FirstOrDefault(x=>x.Name==profile?.Name)??LibraryRows.FirstOrDefault();
            if(profile!=null)Editor=new(this,profile.Preset.Options);
        }
        NotifyEditor();
        LoadPreview();
    }
    void NotifyEditor()
    {
        foreach(string name in new[]{nameof(Selected),nameof(Editor),nameof(ForType),nameof(Profile),nameof(ProfileIndex),nameof(ExtensionIndex),nameof(CanEdit),
            nameof(HasSelection),nameof(CanRetry),nameof(CanRemove),nameof(CanRecover),nameof(IsAvailable),nameof(ShowFile),
            nameof(ShowEngine),nameof(ShowEdit),nameof(RemovablePreset),nameof(Details),nameof(Recommendation),
            nameof(Warnings),nameof(CanPlayback),nameof(HasTimeline),nameof(IsSound),nameof(CanStopFile),
            nameof(HasWarnings),nameof(HasRecommendation),nameof(CanSplit),nameof(CompareLabel),nameof(ShowParameters),nameof(RecordedRecipe),nameof(WarningLabel),nameof(OutputDetails),nameof(QualityText),nameof(PriorityLabel),nameof(RecipeText),nameof(RecoveryPath)})
            OnPropertyChanged(name);
    }

    [ObservableProperty] private int filter;
    [ObservableProperty] private int order;
    [ObservableProperty] private string? extension;
    [ObservableProperty] private decimal minimum;
    partial void OnFilterChanged(int value){if(value>=0 && !bulk)FilterRows();}
    partial void OnOrderChanged(int value){if(value>=0 && !bulk)FilterRows();}
    partial void OnExtensionChanged(string? value){if(value!=null && !bulk)FilterRows();}
    partial void OnMinimumChanged(decimal value){if(!bulk)FilterRows();}
    public void Find(string text,bool now=false)
    {
        query=text.Trim();
        searching?.Cancel();searching?.Dispose();searching=null;
        if(now){FilterRows();return;}
        searching=new();
        _=Later(searching.Token);
        async Task Later(CancellationToken token)
        {
            try
            {
                await Task.Delay(180,token);
                if(!token.IsCancellationRequested && !shutDown)FilterRows();
            }
            catch(OperationCanceledException){ }
        }
    }
    public void Switch(Area area)
    {
        CloseComparison();
        if(tab==area)return;
        tab=area;
        bulk=true;
        Filter=0;Order=0;Minimum=0;Extension=L.MediaAll;
        bulk=false;
        if(History){offset=0;historyLoaded=false;}
        if(Home || Profiles)selected=null;
    }

    Family? Kind=>tab switch {Area.Images=>Family.Image,Area.Video=>Family.Video,Area.Audio=>Family.Audio,_=>null};
    public void FilterRows(bool resetExtensions=false)
    {
        if(bulk || shutDown)return;
        bulk=true;
        try
        {
            var records=History?history:session;
            if(resetExtensions || Extensions.Length==0)
            {
                Extensions=[L.MediaAll,..records.Where(r=>Kind==null || r.Source.Info.Family==Kind)
                    .Select(r=>r.Source.Info.Format.ToUpperInvariant()).Distinct().Order()];
                if(!Extensions.Contains(Extension))Extension=Extensions[0];
            }
            if(Profiles)
            {
                LibraryRows=Library.Where(p=>p.Name.Contains(query,StringComparison.OrdinalIgnoreCase) ||
                    p.Details.Contains(query,StringComparison.OrdinalIgnoreCase)).ToArray();
            }
            var items=records.Where(r=>(Kind==null || Kind==r.Source.Info.Family)
                && (Extension==null || Extension==L.MediaAll || Extension.Equals(r.Source.Info.Format,StringComparison.OrdinalIgnoreCase))
                && r.Source.Size>=Minimum*Units.MiB
                && (query.Length==0 || r.Path.Contains(query,StringComparison.OrdinalIgnoreCase) ||
                    r.Job.Preset.Contains(query,StringComparison.OrdinalIgnoreCase)) && (Filter switch
                    {
                        1=>r.Pending,2=>r.Failed,3=>r.Job.Verified,4=>r.Copies>1,
                        5=>MediaCatalog.Recommend(r.Source,Limits,r.Copies).Any(),6=>r.Marked,_=>true
                    }));
            var sorted=Order switch
            {
                1=>items.OrderBy(r=>r.Name,StringComparer.CurrentCultureIgnoreCase),
                2=>items.OrderByDescending(r=>r.Source.Size),
                3=>items.OrderBy(r=>r.Source.Info.Format),
                _=>History?items:items.OrderByDescending(r=>r.Job.Priority)
            };
            Rows=Listing?sorted.ToArray():[];
            if(selected==null || !Rows.Contains(selected))selected=Rows.FirstOrDefault();
            CountSelection();
            if(resetExtensions || Home)
                Summary=Enum.GetValues<Family>().Select(f=>
                {
                    var subset=session.Where(r=>r.Source.Info.Family==f && r.Pending).ToList();
                    return new MediaSummary(f==Family.Image?L.MediaImages:f==Family.Video?L.MediaVideo:"Audio",
                        f==Family.Image?"Texture":f.ToString(),subset.Count,subset.Sum(r=>r.Source.Size),
                        subset.Count(r=>MediaCatalog.Recommend(r.Source,Limits,r.Copies).Any()),
                        f==Family.Image?Area.Images:f==Family.Video?Area.Video:Area.Audio);
                }).Append(new MediaSummary(L.ModelsTitle,"Models",models.Pending,models.Bytes,models.Review,Area.Models)).ToArray();
            Changed();
        }
        finally {bulk=false;}
        SelectEditor();
    }
    void CountSelection()
    {
        Marked=Rows.Count(r=>r.Marked);
        VisiblePending=Rows.Count(r=>r.Pending && (!HasChecked||r.Marked));
        Tally=L.FileQuantity(Rows.Count)+"  ·  "+Units.Size(Rows.Sum(x=>x.Source.Size))+
            (Marked>0?$"  ·  {L.MediaMarked} {Marked}":"");
    }
    public void CheckChanged()
    {
        if(bulk)return;
        if(Filter==6){ FilterRows();return; }
        CountSelection();
        foreach(var key in new[]{nameof(Marked),nameof(HasChecked),nameof(VisiblePending),nameof(CanStart),
            nameof(AllChecked),nameof(MarkLabel),nameof(StartLabel),nameof(Tally)})OnPropertyChanged(key);
    }
    [RelayCommand] void MarkAll()
    {
        bool value=!AllChecked;
        bulk=true;
        foreach(var row in Rows)row.Marked=value;
        bulk=false;
        CheckChanged();
    }
    [RelayCommand] void ResetFilters()
    {
        bulk=true;
        Filter=0; Order=0; Minimum=0; Extension=L.MediaAll;
        Shell.SearchText=query="";
        bulk=false;
        FilterRows(true);
    }
    void Recount()
    {
        var duplicates=MediaCatalog.Duplicates(session.Select(r=>r.Source));
        foreach(var row in session)row.Copies=duplicates.GetValueOrDefault(row.Source.Sha256,1);
    }
    public bool HasJournalNotice=>work.Store.PreservedAt!=null || work.Store.InvalidRecords;
    public string JournalNotice=>work.Store.PreservedAt!=null ?
        L.T("The optimizer journal was damaged. Atlas started a new one. The original files are in ",
            "El registro del optimizador estaba dañado. Atlas inició uno nuevo y conservó los archivos en ")+work.Store.PreservedAt :
        work.Store.InvalidRecords?L.T("Some invalid optimizer records were skipped. Inspect local data before retrying.",
            "Algunos registros no eran válidos y se omitieron. Revisa los datos locales antes de reintentar."):"";
    public async Task RestartAsync()
    {
        Limits=await Task.Run(()=>work.Store.Settings((int)Shell.Options.LargeFileMiB));
        int count=await Task.Run(()=>work.Transaction.RecoverAsync(CancellationToken.None));
        if(HasJournalNotice)Shell.Notify(JournalNotice,true);
        else if(count>0)Shell.Notify(L.T("Interrupted conversions need review in AssetOptimizer history.",
            "Revisa las conversiones interrumpidas en el historial de AssetOptimizer."),true);
    }
    async Task DiscoverAsync(CancellationToken ct)
    {
        string configured=Shell.Options.ConverterExecutable;
        if(tool==configured && Engine.Tools!=null)return;
        if(discovery!=null){await discovery;return;}
        try
        {
            discovery=Probe();
            await discovery;
        }
        finally{discovery=null;}
        async Task Probe()
        {
            try
            {
                Engine=await Task.Run(()=>work.Discovery.SelectAsync(configured,ct),ct);
                if(Engine.Tools==null)Engine=Capabilities.Native("engine");
                tool=configured;
            }
            catch(Exception ex) when(ex is not OperationCanceledException)
            {
                Engine=Capabilities.Native(MediaException.Reason(ex));
            }
        }
    }
    async Task LoadLibraryAsync()
    {
        var profiles=await Task.Run(work.Store.Custom);
        Library=[..Atlas.Optimizer.Presets.BuiltIn.Select(p=>new RecipeItem(p,true)),
            ..profiles.Select(p=>new RecipeItem(p,false))];
        LibraryRows=Library;
    }
    async Task StatisticsAsync()
    {
        var items=await Task.Run(()=> (work.Store.Statistics(),work.Store.History(6)));
        Totals=items.Item1;
        Recent=items.Item2.Select(j=>new MediaRow(this,j)).ToArray();
        foreach(var key in new[]{nameof(Recent),nameof(Totals),nameof(TotalLabel),nameof(TotalDifference),
            nameof(TotalInput),nameof(TotalOutput),nameof(PendingLabel)})OnPropertyChanged(key);
    }
    async Task HistoryAsync()
    {
        var result=await Task.Run(()=>work.Store.History(PageSize+1,offset));
        hasNext=result.Count>PageSize;
        history.Clear();
        history.AddRange(result.Take(PageSize).Select(j=>new MediaRow(this,j)));
        var duplicates=MediaCatalog.Duplicates(history.Select(r=>r.Source));
        foreach(var row in history)row.Copies=duplicates.GetValueOrDefault(row.Source.Sha256,1);
        historyLoaded=true;
    }
    [RelayCommand] Task PreviousAsync()=>Safe(async()=>{offset=Math.Max(0,offset-PageSize);await HistoryAsync();FilterRows(true);});
    [RelayCommand] Task NextAsync()=>Safe(async()=>{if(hasNext){offset+=PageSize;await HistoryAsync();FilterRows(true);}});
    internal async Task AutomationResultsAsync(CancellationToken ct)
    {
        if(!loaded || shutDown)return;
        var pending=await Task.Run(work.Store.Pending,ct);
        var known=session.Select(j=>j.Job.Id).ToHashSet();
        session.AddRange(pending.Where(j=>known.Add(j.Id)).Select(j=>new MediaRow(this,j)));
        Recount();
        historyLoaded=false;
        await StatisticsAsync();
        if(History && Shell.Page==this)await HistoryAsync();
        if(Shell.Page==this)FilterRows(true);
    }

    async Task LoadAsync(CancellationToken ct)
    {
        if(!loaded)
        {
            var pending=await Task.Run(work.Store.Pending,ct);
            await LoadLibraryAsync();
            await StatisticsAsync();
            session.AddRange(pending.Select(j=>new MediaRow(this,j)));
            Recount();
            loaded=true;
        }
        if(History && !historyLoaded)await HistoryAsync();
        await DiscoverAsync(ct);
        FilterRows(true);
    }
    public override async Task EnterAsync()
    {
        if(Home || ModelLink)models=await Task.Run(work.Store.ModelTotals);
        if(!Shell.Busy && (!loaded || tool!=Shell.Options.ConverterExecutable))
            await Run(L.MediaCheck,LoadAsync);
        else if(loaded)
        {
            if(History && !historyLoaded)await HistoryAsync();
            FilterRows(true);
        }
        else Changed();
    }
    public override Task RefreshAsync()=>Run(L.MediaCheck,async ct=>
    {
        tool=null;
        historyLoaded=false;
        await LoadAsync(ct);
    });
    [RelayCommand] Task CheckEngineAsync()=>RefreshAsync();
    [RelayCommand] Task GoAsync(Area area)=>area==Area.Models?ModelJobsAsync():Safe(()=>Shell.NavigateAsync(area));
    [RelayCommand] Task RecentAsync(MediaRow? row)=>Safe(async()=>
    {
        if(row==null)return;
        await Shell.NavigateAsync(Area.History);
        Selected=Rows.FirstOrDefault(r=>r.Job.Id==row.Job.Id);
    });
    public override void Leave()
    {
        CloseComparison();
        StopPreview();
        searching?.Cancel();
    }
    public void Dispose()
    {
        shutDown=true;
        searching?.Cancel();searching?.Dispose();searching=null;
        persist?.Cancel();persist?.Dispose();
        StopPreview();
        if(dirty.Count>0)work.Store.SaveJobs(dirty.Values);
        if(persist!=null)work.Store.Save(Limits);
    }
}
