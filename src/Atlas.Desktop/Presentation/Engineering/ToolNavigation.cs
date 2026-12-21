using Atlas.Engineering;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.Desktop;

public sealed partial class Words
{
    public string PerformanceTitle=>T("Performance","Rendimiento");
    public string IntelligenceTitle=>T("Asset Intelligence","Uso de recursos");
    public string DiffTitle=>T("Project Diff","Comparar proyectos");
    public string AutomationTitle=>T("Automation","Automatización");
    public string ModelsTitle=>T("3D models","Modelos 3D");
    public string ToolsTitle=>T("Tools","Herramientas");
}

public sealed partial class ShellModel
{
    public bool ToolsMode {get;private set;}
    public string ToolsLabel=>ToolsMode?L.ToolsTitle.ToUpperInvariant():L.T("WORKSPACE","ESPACIO");
    public string ToolSwitchName=>ToolsMode?L.T("Workspace","Espacio"):L.ToolsTitle;
    public string ToolSwitchHint=>ToolSwitchName+"   Ctrl+Shift+T";
    public bool MediaCaption=>OptimizerMode && Expanded;

    void RegisterTools(IServiceProvider services)
    {
        BindAutomations(services);
        Models = new(this,services.GetRequiredService<Atlas.Optimizer.Geometry.GeometryEngine>(),services.GetRequiredService<MediaWorkspace>());
        Add(Models);
        Add(new AutomationModel(this));
        Add(new DiffModel(this,services.GetRequiredService<ProjectVersions>(),services.GetRequiredService<ProjectDiff>(),
            services.GetRequiredService<DiffDetails>(),services.GetRequiredService<DiffEvidence>(),services.GetRequiredService<Atlas.Optimizer.EngineDiscovery>(),
            services.GetRequiredService<Atlas.Optimizer.Geometry.GeometryEngine>()));
        Add(new PerformanceModel(this,services.GetRequiredService<PerformanceSessions>()));
        Add(new IntelligenceModel(this,services.GetRequiredService<AssetIntelligence>(),services.GetRequiredService<AssetSimilarity>(),
            services.GetRequiredService<PerformanceSessions>(),services.GetRequiredService<Atlas.Optimizer.EngineDiscovery>(),services.GetRequiredService<GeometryEvidence>()));
    }

    public ModelsModel Models {get;private set;}=null!;
    public bool ShowingModels=>Page==Models;
    public bool MediaStatusBar=>OptimizerMode && !ShowingModels;
    public Task GoModelsAsync(string path)=>TryAsync(async()=>
    {
        if(Busy)return;
        Models.Request(path);
        await NavigateAsync(Area.Models);
    });
    [RelayCommand] public Task ImportWorkspaceAsync()=>ShowingModels?Models.ImportFilesAsync():Media.ImportFilesAsync();

    public Task GoUsageAsync(string path)=>TryAsync(async()=>
    {
        if(Busy || Active==null)return;
        Section<IntelligenceModel>().Request(path.EndsWith(".meta",StringComparison.OrdinalIgnoreCase)?path[..^5]:path);
        await NavigateAsync(Area.Intelligence);
    });

    [RelayCommand] public Task ToggleToolsAsync()=>TryAsync(()=>NavigateAsync(ToolsMode?Area.Overview:Area.Performance));

    static readonly Area[] accelerators=[Area.Builds,Area.Memory,Area.Smart,Area.Performance,Area.Intelligence,Area.Diff,Area.Automation,Area.Models];
    public static Area ToolShortcut(int index)=>accelerators[index];

    Navigation[] ToolList()
    {
        Navigation Item(Area area,string name,bool start=false)
        {
            var index=Array.IndexOf(accelerators,area);
            var hint=index<0?Navigation.FirstOrDefault(n=>n.Area==area)?.Hint??name:name+"    Ctrl+Shift+"+(index+1);
            return new(area,name,area.ToString(),hint,start);
        }
        Navigation[] all=[
            Item(Area.Performance,L.PerformanceTitle), Item(Area.Memory,L.MemoryTool), Item(Area.Builds,L.BuildTool),
            Item(Area.Intelligence,L.IntelligenceTitle,true), Item(Area.Dependencies,L.Dependencies), Item(Area.Smart,L.SmartTool),
            Item(Area.Diff,L.DiffTitle,true), Item(Area.Automation,L.AutomationTitle),Item(Area.Backups,L.Backups)
        ];
        return all.Where(x=>sections.ContainsKey(x.Area)).ToArray();
    }

    IEnumerable<Navigation> QuickRoutes()
    {
        var routes=RailNavigation.Concat(ToolList()).Concat(Navigation);
        if(sections.ContainsKey(Area.Models)) routes=routes.Append(new(Area.Models,L.ModelsTitle,"Models",L.ModelsTitle+"    Ctrl+Shift+8"));
        return routes.DistinctBy(x=>x.Area);
    }
}
