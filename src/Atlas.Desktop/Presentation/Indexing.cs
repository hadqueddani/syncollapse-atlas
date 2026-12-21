using Atlas.Analytics;
using Atlas.Engineering;
using Atlas.Core;
using Atlas.Infrastructure;
using Atlas.Optimizer;
using Atlas.Optimizer.Geometry;
using Atlas.Unity;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.Desktop;

public sealed partial class App
{
    static partial void ConfigureServices(IServiceCollection services)
    {
        services.AddSingleton<GeometryEngine>().AddSingleton<MeshExporter>().AddSingleton<GeometryEvidence>()
            .AddSingleton<ModelSignature>(s=>s.GetRequiredService<GeometryEvidence>().ShapeAsync)
            .AddSingleton<GeometryFacts>(s=>s.GetRequiredService<GeometryEvidence>().InspectAsync);
        services.AddSingleton<AutomationInputs>().AddSingleton<AutomationMedia>().AddSingleton<EventReports>()
            .AddSingleton<IAutomationEffects,AutomationEffects>().AddSingleton<AutomationEngine>().AddSingleton<AutomationSchedule>()
            .AddSingleton<AutomationMonitor>();
        services.AddSingleton<ProjectVersions>().AddSingleton<ProjectDiff>().AddSingleton<DiffDetails>().AddSingleton<DiffEvidence>();
        services.AddSingleton<PerformanceSessions>().AddSingleton<AssetIntelligence>().AddSingleton<AssetSimilarity>();
        services.AddSingleton<EngineeringStore>().AddSingleton<BuildImporter>().AddSingleton<BuildAnalysis>().AddSingleton<UnityRebuild>()
            .AddSingleton<MemoryImporter>().AddSingleton<MemoryAnalysis>().AddSingleton<OptimizationAnalysis>()
            .AddSingleton<OptimizationExecutor>().AddSingleton<EngineeringReports>().AddSingleton<EngineeringWorkspace>();
        services.AddSingleton<Atlas.Backups.BackupService>();
        services.AddSingleton<ToolProcess>().AddSingleton<MediaStore>().AddSingleton<EngineDiscovery>()
            .AddSingleton<MediaProbe>().AddSingleton<MediaCatalog>().AddSingleton<MediaViews>()
            .AddSingleton<MediaEncoder>().AddSingleton<OutputPlanner>().AddSingleton<MediaTransaction>()
            .AddSingleton<MediaQueue>().AddSingleton<MediaExchange>().AddSingleton<MediaWorkspace>();
        services.AddSingleton<CompanionReader>().AddSingleton<DiagnosticService>().AddSingleton<RecoveryService>();
        services.AddSingleton<SerializationReader>().AddSingleton<Scanner>()
            .AddSingleton<PreviewService>().AddSingleton<MediaExporter>().AddSingleton<AudioPreview>();
    }
}

public sealed partial class ShellModel
{
    Scanner scanner = null!;
    public bool Indexed => Active?.ScannedUtc > 0;
    public string ScanLabel => Indexed ? L.Rescan : L.Scan;
    public string IndexTitle => HasProject ? L.IndexHeading : L.EmptyTitle;
    public string IndexHint => HasProject ? L.IndexHint : L.EmptyIntro;

    partial void RegisterSections(IServiceProvider services)
    {
        scanner = services.GetRequiredService<Scanner>();
        Media = new OptimizerModel(this,services.GetRequiredService<MediaWorkspace>());
        Add(Media);
        Engineering=services.GetRequiredService<EngineeringWorkspace>();
        Add(new BuildModel(this));
        Add(new MemoryModel(this));
        Add(new SmartModel(this));
        RegisterTools(services);
        Add(new BackupsModel(this,services.GetRequiredService<Atlas.Backups.BackupService>()));
        Add(new VersionControlModel(this));
        Add(new DependenciesModel(this, services.GetRequiredService<CompanionReader>()));
        Add(new DiagnosticsModel(this, services.GetRequiredService<DiagnosticService>(), services.GetRequiredService<RecoveryService>()));
        Add(new StorageModel(this));
        Add(new AssetsModel(this, services.GetRequiredService<PreviewService>(), services.GetRequiredService<AudioPreview>(), services.GetRequiredService<MediaExporter>()));
    }

    [RelayCommand] public Task ScanAsync() => ScanProjectAsync(false);
    [RelayCommand] public Task RebuildAsync() => ScanProjectAsync(true);
    Task ScanProjectAsync(bool rebuild) => RunAsync(rebuild ? L.Rebuild : L.Scan, async ct =>
    {
        var project = Active;
        if (project == null) return;
        var result = await scanner.ScanAsync(project, ct, Progress(), rebuild);
        Signal(project.Id,AutomationEvent.Scanned,new(ProjectBytes:result.Bytes,
            Growth:project.ScannedUtc>0?result.Bytes-project.TotalBytes:null));
        await SelectAsync(project.Id);
        Notify($"{L.ScanDone}   ·   {L.FileQuantity(result.Count)}   ·   {Units.Size(result.Bytes)}" +
            (result.Issues > 0 ? $"   ·   {L.Skipped}  {result.Issues:N0}" : ""));
    });

    internal async Task RefreshAfterWriteAsync(Project project, CancellationToken ct)
    {
        await scanner.ScanAsync(project, ct, Progress());
        await SelectAsync(project.Id);
    }

    public Task GoFilesAsync(FileQuery query, string? select = null)
    {
        Section<AssetsModel>().SetQuery(query, select);
        return NavigateAsync(Area.Assets);
    }

    public Task GoFileAsync(string key) => GoFilesAsync(new(RelativePath.Parent(key), true, key, HideMetadata: false), key);
    [RelayCommand] public Task BrowseFilesAsync() => TryAsync(() => NavigateAsync(Area.Assets));
    [RelayCommand] public Task StorageAsync() => TryAsync(() => NavigateAsync(Area.Storage));
}

public sealed partial class Words
{
    public string CategoryName(AssetKind kind) => kind switch
    {
        AssetKind.Texture => T("Textures","Texturas"),
        AssetKind.Audio => "Audio",
        AssetKind.Video => "Video",
        AssetKind.Model => T("3D models","Modelos 3D"),
        AssetKind.Scene => T("Scenes","Escenas"),
        AssetKind.Prefab => "Prefabs",
        AssetKind.Material => T("Materials","Materiales"),
        AssetKind.Shader => "Shaders",
        AssetKind.Script => "Scripts",
        AssetKind.Animation => T("Animations","Animaciones"),
        AssetKind.Plugin => "Plugins",
        AssetKind.Metadata => Metadata,
        _ => T("Other files","Otros archivos")
    };

    public string OriginName(Origin origin) => origin switch
    {
        Core.Origin.Generated => Generated,
        Core.Origin.Temporary => Temporary,
        Core.Origin.VersionControl => "Git",
        _ => Source
    };
}
