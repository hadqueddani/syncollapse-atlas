using Atlas.Core;
using Atlas.Optimizer;
using Atlas.Optimizer.Geometry;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

/// <summary>Standalone 3D workspace. Project selection supplies optional entry points only.</summary>
public sealed partial class ModelsModel : SectionModel, IDisposable
{
    internal static readonly string[] Filters = ["*.obj","*.fbx","*.gltf","*.glb","*.ply","*.stl","*.dae"];
    readonly GeometryEngine engine;
    readonly MediaWorkspace work;
    readonly SemaphoreSlim writes = new(1,1);
    MeshSettings settings = new(new());
    CancellationTokenSource? save;
    string? request;
    string? lastPath;
    int? requestedTab;
    int visit;
    bool loaded, disposed, binding;
    public override Area Area => Area.Models;
    public override object Inspector => this;
    public MeshViewer Viewer { get; }
    public MeshEditor Editor { get; private set; }
    public MeshInspection? Source => Viewer.Source;
    public bool Loaded => Source != null;
    public bool HasRecent => lastPath != null;
    public string LastName => Path.GetFileName(lastPath) ?? "";
    public string PathLabel => Source?.Asset.Path ?? "";
    public string Filename => Path.GetFileName(PathLabel);
    public string Status => Processing ? BatchStatus : Loaded ? Viewer.Summary : L.MFileTypes;
    public string QueueLabel => $"{L.MQueued}   {pending.Length:N0}";
    public bool Scene => Tab == 0;
    public bool Pending => Tab == 1;
    public bool History => Tab == 2;
    public bool Inspecting => Panel == 0;
    public bool Reducing => Panel == 1;
    public bool Levels => Panel == 2;
    public bool ReadOnly => Loaded && Source!.Asset.ReadOnlyReason != null;
    public bool Editable => !Scene || !ReadOnly;
    public bool CanPreview => Loaded && !ReadOnly && Configuration == "";
    public bool CanPublish => CanPreview && Restriction == "";
    public bool Ready => Configuration == "";
    public bool HasRestriction => Restriction != "";
    public bool HasConstraint => HasConfiguration || HasPreviewNote || HasRestriction || ReadOnly;
    public bool HasConfiguration => Configuration != "";
    public string Configuration { get; private set; } = "";
    public string Restriction { get; private set; } = "";
    [ObservableProperty] int tab;
    [ObservableProperty] int panel;
    [ObservableProperty] bool keepFolders = true;
    [ObservableProperty] int historyLimit = 500;
    [ObservableProperty] string destination = "";
    [ObservableProperty] Choice<MeshProfile>? selectedProfile;
    public Choice<MeshProfile>[] Profiles { get; private set; } = [];
    public bool HasProfiles => Profiles.Length > 0;

    public ModelsModel(ShellModel shell, GeometryEngine engine, MediaWorkspace work) : base(shell)
    {
        this.engine = engine; this.work = work;
        Editor = new(this,settings.Recipe);
        Viewer = new(shell,engine);
        Viewer.OptionsChanged += ScheduleSave;
        Viewer.CameraMoved += CameraMoved;
        Viewer.SelectionChanged += SelectionChanged;
        Viewer.Measured += RefreshFacts;
    }

    public void Request(string path) { request = path; requestedTab = 0; }
    public void RequestTab(int number) => requestedTab = number;

    public override async Task EnterAsync()
    {
        var entry = ++visit;
        if (!loaded)
        {
            settings = await Task.Run(work.Store.ModelSettings);
            if (entry != visit || disposed) return;
            binding = true;
            try
            {
                KeepFolders = settings.KeepFolders; Destination = settings.Destination; HistoryLimit = settings.History;
                Editor = new(this,settings.Recipe);
                Viewer.Apply(settings);
                loaded = true;
            }
            finally { binding = false; }
        }
        if (requestedTab is { } next) { requestedTab = null; Tab = next; }
        await ReadProfilesAsync(SelectedProfile?.Label);
        await ReloadAsync();
        if (entry != visit || disposed) return;
        Validate();
        Changed();
        if (request != null)
        {
            var path = request;
            request = null;
            await LoadAsync(path);
        }
    }

    public override Task RefreshAsync() => Loaded && Scene ? LoadAsync(PathLabel) : EnterAsync();

    public override void Leave()
    {
        ++visit;
        CancelPreview();
        binding = true;
        try
        {
            Viewer.Clear();
            Simulate = false;
            ResetComparison();
            ResetSelection();
            Editor = new(this,Editor.Value with { Regions = [] });
            ReleaseJobs();
        }
        finally { binding = false; }
        if (loaded && !disposed) ScheduleSave();
    }

    public void Dispose()
    {
        disposed = true;
        Leave();
        save?.Cancel();
        if (loaded && writes.Wait(0))
        {
            try { work.Store.SaveModels(settings); }
            catch (Exception ex) { Shell.Notify(L.Error(ex)); }
            finally { writes.Release(); }
        }
    }

    partial void OnKeepFoldersChanged(bool value) => ScheduleSave();
    partial void OnHistoryLimitChanged(int value) => ScheduleSave();
    partial void OnDestinationChanged(string value) => ScheduleSave();
    void ScheduleSave()
    {
        if (binding || !loaded || disposed) return;
        var recipe = Editor.Value with { Regions = [] };
        try { recipe.Validate(); }
        catch (MediaException) { recipe = settings.Recipe; }
        settings = Viewer.Save(settings with { Recipe = recipe, KeepFolders = KeepFolders, Destination = Destination,
            History = Math.Clamp(HistoryLimit,20,10000) });
        save?.Cancel();
        save = new();
        _ = SaveAsync(save);
    }

    async Task SaveAsync(CancellationTokenSource ticket)
    {
        using (ticket)
        try
        {
            await Task.Delay(280,ticket.Token);
            await writes.WaitAsync(ticket.Token);
            try
            {
                var snapshot = settings;
                await Task.Run(()=>work.Store.SaveModels(snapshot),ticket.Token);
            }
            finally { writes.Release(); }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!disposed) Shell.Notify(L.Error(ex)); }
        finally { if (save == ticket) save = null; }
    }

    void Validate()
    {
        Configuration = "";
        Restriction = "";
        try { Editor.Value.Validate(Source?.Asset.Parts.Length); }
        catch (MediaException ex) { Configuration = L.Error(ex); }
        if (Source is { } source && GeometryEngine.ExportBlocker(source.Asset, Editor.Value) is { } reason)
            Restriction = L.MediaError(reason);
        foreach (var name in new[] { nameof(Configuration),nameof(HasConstraint),nameof(Restriction),nameof(CanPublish),nameof(CanPreview),
            nameof(HasConfiguration),nameof(HasRestriction),nameof(Ready),nameof(CanApply),nameof(Editable),nameof(ReadOnly) })
            OnPropertyChanged(name);
    }

    partial void OnTabChanged(int value)
    {
        if (binding) return;
        Panel = 0;
        if (value != 0) CancelPreview();
        else if (Loaded && Result == null && CanPreview && !Viewer.Culled) Preview();
        FilterRows();
        Changed();
    }
    partial void OnPanelChanged(int value)
    {
        OnPropertyChanged(nameof(Inspecting)); OnPropertyChanged(nameof(Reducing)); OnPropertyChanged(nameof(Levels));
        if (Scene && Loaded && value != 0 && Viewer.Pair && Viewer.Comparison?.Value == MeshCompare.Original)
            Viewer.Comparison = Viewer.Comparisons.First(x=>x.Value==MeshCompare.SideBySide);
    }

    [RelayCommand] public void SwitchTab(string? key)
    {
        if (int.TryParse(key,out int index) && index is >= 0 and <= 2 && !Processing) Tab = index;
    }
    [RelayCommand] public void SwitchPanel(string? key)
    {
        if (int.TryParse(key,out int index) && index is >= 0 and <= 2) Panel = index;
        Shell.ShowInspector = true;
    }

    [RelayCommand] public Task ImportFilesAsync() => Safe(async () =>
    {
        var paths = await Ui.Files(L.ModelsTitle, Filters);
        if (paths.Length > 0) await ImportAsync(paths);
    });
    [RelayCommand] public Task AddFolderAsync() => Safe(async () =>
    {
        if (await Ui.Folder(L.MediaFolder) is { } folder) await AddAsync([folder]);
    });
    [RelayCommand] public Task OpenAsync() => Safe(async () =>
    {
        if (await Ui.File(L.MOpen,Filters) is { } path) await LoadAsync(path);
    });
    [RelayCommand] public Task RecentAsync() => lastPath == null ? Task.CompletedTask : LoadAsync(lastPath);
    public Task ImportAsync(string[] paths) => paths.Length == 1 && GeometryEngine.CanRead(paths[0]) && !Directory.Exists(paths[0])
        && !Pending ? LoadAsync(paths[0]) : AddAsync(paths);

    public Task LoadAsync(string path, MeshJob? job = null) => Run(L.MLoading,async ct =>
    {
        var entry = visit;
        CancelPreview();
        var progress = Shell.Progress();
        var source = await engine.InspectAsync(path,ct,new Progress<int>(value => progress.Report(new("geometry",value,100,Path.GetFileName(path)))));
        ct.ThrowIfCancellationRequested();
        if (disposed || entry != visit) return;
        if (job != null && !job.Source.Files.SequenceEqual(source.Asset.Sources)) throw new MediaException("changed");
        lastPath = source.Asset.Path;
        binding = true;
        try
        {
            Tab = 0; Panel = 0; Simulate = false;
            ResetComparison();
            Viewer.Load(source);
            Editor = new(this,job?.Options ?? Editor.Value with { Regions = [] });
            Level = Editor.GenerateLods ? 1 : -1;
            ConfigureInspection(source);
        }
        finally { binding = false; }
        Validate();
        ScheduleSave();
        Changed();
        if (CanPreview) Preview(true);
    });

    [RelayCommand] public Task SaveProfileAsync() => Safe(async () =>
    {
        var name = await Ui.Prompt(L.MediaSaveProfile,L.MProfileHint,"",L.MediaSaveProfile);
        if (name == null) return;
        var profile = new MeshProfile(name,Editor.Value with { Regions = [] });
        profile.Validate();
        if (Profiles.Any(x=>x.Label.Equals(name,StringComparison.OrdinalIgnoreCase)) && !await Ui.Confirm(L.MediaSaveProfile,
            L.T("Replace the existing profile?","¿Reemplazar el perfil existente?")+"   "+name,L.MediaSaveProfile)) return;
        await Task.Run(()=>work.Store.SaveModelProfile(profile));
        await ReadProfilesAsync(name);
    });

    async Task ReadProfilesAsync(string? name = null)
    {
        var rows = await Task.Run(work.Store.ModelProfiles);
        Profiles = rows.Select(x=>new Choice<MeshProfile>(x,x.Name)).ToArray();
        SelectedProfile = Profiles.FirstOrDefault(x=>x.Label==name) ?? Profiles.FirstOrDefault();
        OnPropertyChanged(nameof(Profiles)); OnPropertyChanged(nameof(HasProfiles));
    }
    [RelayCommand] public void ApplyProfile()
    {
        if (SelectedProfile is { } profile) Editor.Apply(profile.Value.Recipe with { Regions = Editor.Value.Regions });
    }
    [RelayCommand] public Task DeleteProfileAsync() => Safe(async () =>
    {
        if (SelectedProfile is not { } profile ||
            !await Ui.Confirm(L.MediaDeleteProfile,profile.Label,L.MediaDeleteProfile)) return;
        await Task.Run(()=>work.Store.RemoveModelProfile(profile.Label));
        await ReadProfilesAsync();
    });

    public override IEnumerable<ActionItem> Actions()
    {
        yield return new(L.MOpen,OpenAsync);
        yield return new(L.MediaFolder,AddFolderAsync);
        yield return new(L.MQueued,()=> { Tab = 1; return Task.CompletedTask; });
        yield return new(L.MRecent,()=> { Tab = 2; return Task.CompletedTask; });
        if (Loaded && CanPublish)
        {
            yield return new(L.MToQueue,EnqueueAsync);
            yield return new(L.MExport,ExportAsync);
        }
        if (Viewer.Pair && Scene) yield return new(L.MMeasure,Viewer.MeasureAsync);
    }
}
