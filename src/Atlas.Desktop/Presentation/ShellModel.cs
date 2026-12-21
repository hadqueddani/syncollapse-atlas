using Atlas.Core;
using Atlas.Infrastructure;
using Atlas.Storage;
using Atlas.Unity;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed partial class ShellModel : ObservableObject, IDisposable
{
    readonly Dictionary<Area, SectionModel> sections = [];
    readonly LocalState state;
    public IInteraction Ui { get; }
    public AtlasDatabase Db { get; }
    public ProjectManager Manager { get; }
    public NativeShell Native { get; }
    public string DataPath => state.Home;
    public string Version => "1.3.0 Preview 1";
    public OptimizerModel Media { get; private set; } = null!;
    public bool OptimizerMode { get; private set; }
    public string SwitchLabel => OptimizerMode ? L.T("Atlas workspace","Espacio Atlas") : "AssetOptimizer";
    public string SwitchIcon => OptimizerMode ? "Assets" : "Optimizer";
    public string SearchHint => Page==Models ? L.MFind : Page==Media ? L.MediaSearch : L.Search;
    public bool AtlasStatus => !OptimizerMode;
    public Preferences Options { get; private set; }
    public Words L { get; private set; }
    // The nine numbered shortcuts are stable in both workspaces. Engineering uses Ctrl+Shift+1..8.
    public IReadOnlyList<Navigation> Navigation { get; private set; } = [];
    public IReadOnlyList<Navigation> RailNavigation { get; private set; } = [];
    public EngineeringWorkspace Engineering {get;private set;}=null!;
    public IReadOnlyList<Project> Catalog { get; private set; } = [];
    public bool HasProject => Active != null;
    public bool NoProject => Active == null;
    public string VersionLabel => Active?.Info.Version is { Length: > 0 } value ? value : "—";
    public string Pipeline => Active == null ? "—" : L.PipelineName(Active.Info.Pipeline);
    public string GitLabel => Active?.Info.HasGit == true ? L.Detected : L.NotDetected;
    public string ScanDate => L.Date(Active?.ScannedUtc ?? 0);
    public string Modified => L.Date(Active?.ModifiedUtc ?? 0);
    public string ProjectBytes => L.SizeOf(Active);
    public string FileCount => Active?.ScannedUtc > 0 ? Active.FileCount.ToString("N0") : "—";
    public string DisplayName => Active?.Name ?? L.NoProject;
    public string Banner => Busy ? Operation : L.Ready;
    public bool CanWork => !Busy && HasProject;
    public bool Idle => !Busy;
    public bool Expanded => !Compact;
    public bool HasNotice => !string.IsNullOrWhiteSpace(Notice);
    public object Inspector => Page.Inspector;
    public SectionModel Page { get; private set; } = null!;
    CancellationTokenSource? operation;
    CancellationTokenSource? notification;
    bool synchronizing, disposed, deferredPreferences;
    long generation;
    [ObservableProperty] private string operationText = "";
    [ObservableProperty] private string operationItem = "";
    [ObservableProperty] private double percent;
    [ObservableProperty] private bool unknownProgress = true;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasNotice))] private string notice = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Idle)), NotifyPropertyChangedFor(nameof(CanWork)), NotifyPropertyChangedFor(nameof(Banner))]
    private bool busy;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Expanded),nameof(MediaCaption))] private bool compact;
    [ObservableProperty] private bool showInspector = true;
    [ObservableProperty] private string searchText = "";
    partial void OnSearchTextChanged(string value)
    {
        if(value.TrimStart().StartsWith('>'))return;
        if(Page==Media && Media!=null)Media.Find(value);
        if(Page==Models && Models!=null)Models.FilterRows();
    }
    public string Operation => OperationText;
    partial void OnOperationTextChanged(string value)
    {
        OnPropertyChanged(nameof(Operation));
        OnPropertyChanged(nameof(Banner));
    }

    Project? active;
    public Project? Active
    {
        get => active;
        set
        {
            if (synchronizing || value == null || value.Id == active?.Id || Busy) return;
            _ = TryAsync(() => SelectAsync(value.Id));
        }
    }
    Navigation? current;
    public Navigation? Current
    {
        get => current;
        set
        {
            if (synchronizing || value == null || current?.Area == value.Area) return;
            _ = TryAsync(() => NavigateAsync(value.Area));
        }
    }

    public ShellModel(AtlasDatabase db, LocalState state, IInteraction ui, ProjectManager manager,
        ProjectProbe probe, NativeShell native, IServiceProvider services)
    {
        this.state = state;
        Db = db;
        Ui = ui;
        Manager = manager;
        Native = native;
        Options = Db.Load();
        L = new(Options.Language == "es");
        Compact = Options.CompactSidebar;
        Ui.ApplyTheme(Options.Light);
        Add(new OverviewModel(this));
        Add(new ProjectsModel(this, probe));
        Add(new SettingsModel(this));
        RegisterSections(services);
        RebuildNavigation();
        current = RailNavigation[0];
        Page = sections[current.Area];
        LoadCatalog(Options.ActiveProject);
    }

    partial void RegisterSections(IServiceProvider services);
    void Add(SectionModel page) => sections.Add(page.Area, page);
    public T Section<T>() where T : SectionModel => sections.Values.OfType<T>().Single();

    void RebuildNavigation()
    {
        Area[] areas=OptimizerMode ?
            [Area.Optimizer,Area.Projects,Area.Images,Area.Audio,Area.Video,Area.Queue,Area.History,Area.Presets,Area.Settings] :
            [Area.Overview,Area.Projects,Area.Assets,Area.Storage,Area.Dependencies,Area.VersionControl,Area.Backups,Area.Diagnostics,Area.Settings];
        string[] titles=OptimizerMode ?
            [L.Overview,L.Projects,L.MediaImages,"Audio",L.MediaVideo,L.MediaQueue,L.MediaHistory,L.MediaPresets,L.Settings] :
            [L.Overview,L.Projects,L.Assets,L.Storage,L.Dependencies,L.VersionControl,L.Backups,L.Diagnostics,L.Settings];
        Navigation=areas.Select((area,i)=>new Navigation(area,titles[i],area switch
            {Area.Optimizer=>"Overview",Area.Images=>"Texture",_=>area.ToString()},titles[i]+"    Ctrl+"+(i+1))).ToList();
        Navigation Tool(Area area,string title,int n)=>new(area,title,area.ToString(),title+"    Ctrl+Shift+"+n);
        if(OptimizerMode)
        {
            var media=Navigation.ToList();
            if(sections.ContainsKey(Area.Models))media.Insert(5,Tool(Area.Models,L.ModelsTitle,8));
            RailNavigation=media;
            return;
        }
        if(ToolsMode){RailNavigation=ToolList();return;}
        RailNavigation=
        [
            Navigation[0],Navigation[1],Navigation[2],
            Navigation[3] with {SectionStart=true},Tool(Area.Builds,L.BuildTool,1),Tool(Area.Memory,L.MemoryTool,2),
            Navigation[4],Navigation[7],Tool(Area.Smart,L.SmartTool,3),
            Navigation[5] with {SectionStart=true},Navigation[6],Navigation[8]
        ];
    }

    Task? initialization;
    public Task InitializeAsync() => initialization ??= InitializeOnceAsync();

    async Task InitializeOnceAsync()
    {
        await TryAsync(async () =>
        {
            await TryAsync(Media.RestartAsync);
            int pending = await Task.Run(Manager.RecoverRenames);
            int interrupted = await Task.Run(Db.RecoverInterrupted);
            int plans=await Task.Run(Engineering.Store.MarkInterrupted);
            if(plans>0)Notify(L.E.Message("editorInterrupted"),true);
            if (interrupted > 0) Notify(L.T("An interrupted operation was recorded. Check Backups and Recovery.", "Se registró una operación interrumpida. Revisa Respaldos y Recuperación."), true);
            if (pending > 0) Notify(L.T("A folder rename needs review in local data.", "Hay un cambio de nombre pendiente en los datos locales."));
            LoadCatalog(active?.Id);
            await TryAsync(()=>ConfigureRulesAsync(startup:true));
            if(Active!=null)Signal(Active.Id,Atlas.Engineering.AutomationEvent.Opened);
            await Page.EnterAsync();
        });
    }

    void LoadCatalog(long? selected)
    {
        synchronizing = true;
        try
        {
            Catalog = Db.Projects();
            active = Catalog.FirstOrDefault(x => x.Id == selected) ?? Catalog.FirstOrDefault();
            Options = Options with { ActiveProject = active?.Id ?? 0 };
            OnPropertyChanged(nameof(Catalog));
            OnPropertyChanged(nameof(Active));
            OnPropertyChanged(string.Empty);
        }
        finally { synchronizing = false; }
    }

    public async Task SelectAsync(long? id, Area? area = null)
    {
        var prior=Catalog;
        var previous=Active;
        LoadCatalog(id);
        await SelectionEvents(previous,prior);
        if (area != null && Page.Area != area) await NavigateAsync(area.Value);
        else await Page.EnterAsync();
    }

    public async Task NavigateAsync(Area area)
    {
        bool mediaArea=area>=Area.Optimizer && area<=Area.Presets;
        bool mode=mediaArea || area==Area.Models || OptimizerMode && area is Area.Projects or Area.Settings;
        bool tools=!mode && (area is Area.Performance or Area.Intelligence or Area.Diff or Area.Automation ||
            ToolsMode && ToolList().Any(x=>x.Area==area));
        if(!sections.TryGetValue(mediaArea?Area.Optimizer:area,out var target))return;
        if(Page!=target || Current?.Area!=area)
        {
            synchronizing=true;
            try
            {
                if(Page!=target)Page.Leave();
                if(OptimizerMode!=mode || ToolsMode!=tools)
                {
                    OptimizerMode=mode;
                    ToolsMode=tools;
                    RebuildNavigation();
                    foreach(var key in new[]{nameof(OptimizerMode),nameof(MediaCaption),nameof(ToolsMode),nameof(ToolSwitchName),nameof(ToolsLabel),nameof(ToolSwitchHint),nameof(AtlasStatus),nameof(SwitchLabel),nameof(SwitchIcon),nameof(Navigation),nameof(RailNavigation)})
                        OnPropertyChanged(key);
                }
                if(Page!=target && (target==Media || Page==Media || target==Models || Page==Models))SearchText="";
                if(mediaArea)Media.Switch(area);
                Page=target;
                current=RailNavigation.Single(x=>x.Area==area);
                OnPropertyChanged(nameof(Current));
                OnPropertyChanged(nameof(Page));
                OnPropertyChanged(nameof(SearchHint));
                OnPropertyChanged(nameof(SearchHelp));
                OnPropertyChanged(nameof(ShowingModels));
                OnPropertyChanged(nameof(MediaStatusBar));
                OnPropertyChanged(nameof(Inspector));
            }
            finally{synchronizing=false;}
        }
        await target.EnterAsync();
    }

    public void InvalidateInspector() => OnPropertyChanged(nameof(Inspector));
    public void SaveOptions(Preferences value)
    {
        Options = value.Validated();
        // The index writer may hold its transaction for minutes. Never queue a UI write behind it.
        if (Busy) deferredPreferences = true;
        else Db.Save(Options);
        Ui.ApplyTheme(Options.Light);
        if (L.Spanish != (Options.Language == "es"))
        {
            synchronizing = true;
            try
            {
                L = new(Options.Language == "es");
                RebuildNavigation();
                current = RailNavigation.Single(item => item.Area == Page.Area);
                OnPropertyChanged(nameof(Navigation));
                OnPropertyChanged(nameof(RailNavigation));
                OnPropertyChanged(nameof(Current));
                OnPropertyChanged(string.Empty);
                foreach (var section in sections.Values) section.Changed();
            }
            finally { synchronizing = false; }
        }
    }

    public void SaveWindow(double width, double height, bool maximized, double inspector)
    {
        try
        {
            Options = (Options with { Width = width, Height = height, Maximized = maximized,
                InspectorWidth = inspector, ActiveProject = Active?.Id ?? 0 }).Validated();
            Db.Save(Options);
        }
        catch (Exception ex) { state.Log("settings", ex); }
    }

    public void Notify(string text, bool persistent = false)
    {
        notification?.Cancel();
        notification?.Dispose();
        Notice = text;
        if (persistent) { notification = null; return; }
        notification = new();
        _ = Expire(notification.Token);
    }

    async Task Expire(CancellationToken ct)
    {
        try { await Task.Delay(4500, ct); if (!ct.IsCancellationRequested) Notice = ""; }
        catch (OperationCanceledException) { }
    }

    public async Task TryAsync(Func<Task> action)
    {
        try { await action(); }
        catch (OperationCanceledException) { Notify(L.Cancelled); }
        catch (Exception ex)
        {
            state.Log("operation", ex);
            Notify(L.Error(ex), true);
        }
    }

    public async Task RunAsync(string task, Func<CancellationToken, Task> action)
    {
        if (Busy || disposed) return;
        using var source = new CancellationTokenSource();
        generation++;
        operation = source;
        OperationText = task;
        OperationItem = "";
        Percent = 0;
        UnknownProgress = true;
        Busy = true;
        Notice = "";
        try { await TryAsync(() => action(source.Token)); }
        finally
        {
            operation = null;
            generation++;
            while (deferredPreferences)
            {
                deferredPreferences = false;
                var pending = Options;
                await TryAsync(() => Task.Run(() => Db.Save(pending)));
            }
            Busy = false;
            OperationText = "";
            OperationItem = "";
        }
    }

    public IProgress<WorkProgress> Progress()
    {
        var currentGeneration = generation;
        return new Progress<WorkProgress>(value =>
        {
            if (currentGeneration != generation || disposed) return;
            UnknownProgress = value.Percent is null;
            Percent = value.Percent ?? 0;
            OperationItem = value.Stage=="editLease"?L.T("Approve in Unity · Coordinate asset quarantine · ","Aprueba en Unity · Coordinate asset quarantine · ")+value.Item:
                (value.Total.HasValue ? $"{value.Done:N0} / {value.Total:N0}" : $"{value.Done:N0}") +
                (value.Bytes > 0 ? "   ·   " + Units.Size(value.Bytes) : "") + "   " + value.Item;
        });
    }

    [RelayCommand] public void Cancel()
    {
        if (operation == null) return;
        OperationText = L.Stopping;
        operation.Cancel();
    }

    [RelayCommand] void Dismiss() => Notice = "";
    [RelayCommand] void ToggleInspector() => ShowInspector = !ShowInspector;
    [RelayCommand] void ToggleSidebar()
    {
        Compact = !Compact;
        Options = Options with { CompactSidebar = Compact };
    }
    [RelayCommand] public Task RefreshAsync() => TryAsync(Page.RefreshAsync);
    [RelayCommand] public Task SwitchWorkspaceAsync()=>TryAsync(()=>NavigateAsync(OptimizerMode?Area.Overview:Area.Optimizer));
    [RelayCommand] public Task ShowProjectsAsync() => TryAsync(() => NavigateAsync(Area.Projects));
    [RelayCommand] public Task ShowSettingsAsync() => TryAsync(() => NavigateAsync(Area.Settings));
    [RelayCommand] public Task AddProjectAsync() => Section<ProjectsModel>().ImportAsync();
    [RelayCommand] public Task DiscoverAsync() => Section<ProjectsModel>().DiscoverAsync();
    [RelayCommand] public Task OpenAsync() => Section<ProjectsModel>().LaunchAsync(Active);
    [RelayCommand] public Task ShowFolderAsync() => TryAsync(() =>
    {
        if (Active != null) Native.ShowFolder(Active.Root);
        return Task.CompletedTask;
    });
    [RelayCommand] public Task CopyPathAsync() => TryAsync(async () =>
    {
        if (Active != null) { await Ui.Copy(Active.Root); Notify(L.Copied); }
    });

    [RelayCommand] public Task PaletteAsync() => TryAsync(async () =>
    {
        var list = QuickRoutes().Select(n => new ActionItem(ToolCaption(n), () => NavigateAsync(n.Area))).ToList();
        if (!Busy)
        {
            list.Add(new(SwitchLabel+"    Ctrl+Shift+O",SwitchWorkspaceAsync));
            if(OptimizerMode)list.Add(new(L.MediaImport+"    Ctrl+O",ImportWorkspaceAsync));
            list.Add(new(L.AddProject + (OptimizerMode?"":"    Ctrl+O"), AddProjectAsync));
            list.Add(new(L.UseDemo, OpenDemoAsync));
            list.Add(new(L.Documentation + "    F1", DocumentationAsync));
            list.Add(new(L.Discover, DiscoverAsync));
            list.Add(new(L.Refresh + "    F5", RefreshAsync));
            if (Active != null)
            {
                list.Add(new(L.Scan, ScanAsync));
                list.Add(new(L.Rebuild, RebuildAsync));
                list.Add(new(L.OpenProject, OpenAsync));
                list.Add(new(L.OpenFolder, ShowFolderAsync));
                list.Add(new(L.CopyPath, CopyPathAsync));
            }
            list.AddRange(Page.Actions());
        }
        else list.Add(new(L.Cancel + "    Esc", () => { Cancel(); return Task.CompletedTask; }));
        list.Add(new(L.ToggleInspector + "    Ctrl+I", () => { ToggleInspector(); return Task.CompletedTask; }));
        list.Add(new(L.ToggleSidebar + "    Ctrl+B", () => { ToggleSidebar(); return Task.CompletedTask; }));
        int? chosen = await Ui.Choose(L.Commands, list.Select(x => x.Title).ToList());
        if (chosen is int index) await list[index].Execute();
    });

    [RelayCommand] public async Task SearchAsync()
    {
        ActionItem? selected=null;
        var project=Active?.Id;
        await RunAsync(L.Search,async ct=>
        {
            string text=SearchText.Trim();
            bool global=text.StartsWith('>');
            if(global)text=text[1..].Trim();
            if(!global && Page==Models){await Models.FindAsync(text);return;}
            if(!global && Page==Media)
            {
                if(Media.Home && text.Length>0)
                {
                    await NavigateAsync(Area.Queue);
                    SearchText=text;
                }
                Media.Find(text,true);
                return;
            }
            if(text.Length==0)return;
            var projects=await Task.Run(()=>Db.Projects(text),ct);
            var matches=projects.Select(p=>new ActionItem(L.Project+"    "+p.Name,()=>SelectAsync(p.Id,Area.Overview))).ToList();
            matches.AddRange(QuickRoutes().Where(n=>MatchTool(n,text)).Select(n=>new ActionItem(ToolCaption(n),()=>NavigateAsync(n.Area))));
            await AddSearchResults(matches,text,ct);
            await AddToolResults(matches,text,ct);
            ct.ThrowIfCancellationRequested();
            if(matches.Count==0){Notify(L.NoMatch);return;}
            if(await Ui.Choose(L.Search,matches.Select(x=>x.Title).ToList()) is int index)
            {
                ct.ThrowIfCancellationRequested();
                selected=matches[index];
            }
        });
        // Release the search operation before starting a new cancellable command.
        if(selected!=null && !disposed && Active?.Id==project)
        {
            SearchText="";
            await TryAsync(selected.Execute);
        }
    }

    Task AddSearchResults(List<ActionItem> list, string text, CancellationToken ct) =>
        sections.Values.OfType<ISearchProvider>().SingleOrDefault()?.SearchAsync(list, text, ct) ?? Task.CompletedTask;

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        StopRules();
        operation?.Cancel();
        notification?.Cancel();
        notification?.Dispose();
        foreach (var item in sections.Values.OfType<IDisposable>()) item.Dispose();
    }
}

public interface ISearchProvider
{
    Task SearchAsync(List<ActionItem> actions, string text, CancellationToken ct);
}
