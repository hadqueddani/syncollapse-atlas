using Atlas.Analytics;
using Atlas.Infrastructure;
using Atlas.Storage;
using Atlas.Unity;

namespace Atlas.Tests;

public sealed class SampleTests
{
    internal static string Root
    {
        get
        {
            var folder = new DirectoryInfo(AppContext.BaseDirectory);
            while (folder != null && !File.Exists(Path.Combine(folder.FullName,"Atlas.slnx"))) folder=folder.Parent;
            return folder?.FullName ?? throw new DirectoryNotFoundException();
        }
    }

    internal static string CompanionLab => Path.Combine(Root, "artifacts","UnityLab",Environment.GetEnvironmentVariable("ATLAS_COMPANION_LAB") ?? "ShippingCompanion");

    public static string Sample => Path.Combine(Root, "samples","Signal Harbor");

    [Fact]
    public async Task OriginalSampleWorksWithOfflineEvidence()
    {
        using var f = new Fixture();
        var ct = TestContext.Current.CancellationToken;
        var db = new AtlasDatabase(new LocalState(f.State));
        var project = db.Register(new ProjectProbe().Inspect(Sample));
        var scanner = new Scanner(db,new(),new());
        var report = await scanner.ScanAsync(project,ct);
        Assert.True(report.Count>40);
        var graph = db.Graph(project.Id,"Assets/Harbor/Scenes/Signal Harbor.unity",ct);
        Assert.Contains(graph.Dependencies,x => x.Target == "Assets/Harbor/Prefabs/North Light.prefab");
        var light = db.Graph(project.Id,"Assets/Harbor/Prefabs/North Light.prefab",ct);
        Assert.Contains(light.Dependencies,x => x.Target == "Assets/Harbor/Scripts/HarborBeacon.cs");
        Assert.Contains(light.Dependencies,x => x.Target == "Assets/Harbor/Audio/Signal pair.wav");
        var diagnostics = new DiagnosticService(db,new());
        await diagnostics.CheckAsync(project,new(),DiagnosticService.Duplicates,ct);
        Assert.Contains(db.Findings(project.Id,DiagnosticService.Duplicates).Items,x => x.Code == "duplicate" && x.Path.Contains("Tide"));
    }

    [Fact]
    public async Task ReadUnityGeneratedExportWhenLabIsPresent()
    {
        var lab = CompanionLab;
        Assert.SkipUnless(File.Exists(Path.Combine(lab,CompanionReader.Location)), "Run VerifyCompanion.ps1 to exercise Unity integration.");
        using var f = new Fixture();
        var ct = TestContext.Current.CancellationToken;
        var db = new AtlasDatabase(new LocalState(f.State));
        var project = db.Register(new ProjectProbe().Inspect(lab));
        var scanner = new Scanner(db,new(),new());
        await scanner.ScanAsync(project,ct);
        var reader = new CompanionReader();
        var summary = db.ImportSnapshot(project.Id,reader.Read(project,ct),ct);
        Assert.Equal(16,summary.Assets);
        Assert.Equal(21,summary.Edges);
        Assert.Equal(0,summary.Failures);
        Assert.Contains("com.syncollapse.atlas@1.0.0",summary.Packages);
        var graph = db.Graph(project.Id,"Assets/Harbor/Scenes/Signal Harbor.unity",ct);
        Assert.Contains(graph.Dependencies,x => x.Target=="Assets/Harbor/Prefabs/North Light.prefab" && x.Confidence==Confidence.Confirmed);
    }
}
