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
        Assert.Equal(0,summary.Failures);
        if(File.Exists(Path.Combine(lab,"Assets/Harbor/Scenes/Tidal Station.unity")))
        {
            if(File.Exists(Path.Combine(lab,"Assets/Harbor/Scenes/Marker Run.unity")))
            {
                Assert.Equal(46,summary.Assets);
                Assert.Equal(61,summary.Edges);
                Assert.Contains("com.syncollapse.atlas@1.3.0-preview.1",summary.Packages);
                var buoy=db.Graph(project.Id,"Assets/Harbor/Resources/Signal/Marker.prefab",ct);
                foreach(string file in new[]{"Breakwater","Nearshore"})
                {
                    string model="Assets/Harbor/Markers/"+file+".obj";
                    Assert.Contains(buoy.Dependencies,x=>x.Target==model && x.Confidence==Confidence.Confirmed);
                    var mesh=db.Graph(project.Id,model,ct);
                    Assert.Contains(mesh.Dependencies,x=>x.Target=="Assets/Harbor/Markers/Cobalt.mat" && x.Confidence==Confidence.Confirmed);
                }
            }
            else
            {
                Assert.Equal(26,summary.Assets);
                Assert.Equal(40,summary.Edges);
                Assert.Contains("com.syncollapse.atlas@1.2.0-rc.1",summary.Packages);
            }
            const string material="Assets/Harbor/Station/Sounding grid.mat";
            var station=db.Graph(project.Id,"Assets/Harbor/Scenes/Tidal Station.unity",ct);
            Assert.Contains(station.Dependencies,x=>x.Target==material && x.Confidence==Confidence.Confirmed);
            var grid=db.Graph(project.Id,material,ct);
            Assert.Contains(grid.Dependencies,x=>x.Target=="Assets/Harbor/Station/Tidal chart.png" && x.Confidence==Confidence.Confirmed);
        }
        else
        {
            // Keep the complete compatibility check for the unexpanded legacy fixture.
            Assert.Equal(16,summary.Assets);
            Assert.Equal(21,summary.Edges);
            Assert.Contains("com.syncollapse.atlas@1.0.0",summary.Packages);
        }
        var graph = db.Graph(project.Id,"Assets/Harbor/Scenes/Signal Harbor.unity",ct);
        Assert.Contains(graph.Dependencies,x => x.Target=="Assets/Harbor/Prefabs/North Light.prefab" && x.Confidence==Confidence.Confirmed);
    }
}
