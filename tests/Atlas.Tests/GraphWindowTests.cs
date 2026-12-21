using Atlas.Desktop;
using Atlas.Infrastructure;
using Atlas.Unity;
using Avalonia.Headless.XUnit;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.Tests;

public sealed partial class WindowTests
{
    [AvaloniaFact]
    public Task TraverseOfflineGraph() => TraverseGraph(false);

    [AvaloniaFact]
    public Task TraverseGraphAndCompareUnityEvidence()
    {
        Assert.SkipUnless(File.Exists(Path.Combine(SampleTests.CompanionLab, CompanionReader.Location)), "Run VerifyCompanion.ps1 first.");
        return TraverseGraph(true);
    }

    async Task TraverseGraph(bool exported)
    {
        using var fx = new Fixture();
        var lab = SampleTests.CompanionLab;
        var ui = new TestInteraction { FolderResult = exported ? lab : SampleTests.Sample };
        using var services = App.BuildServices(new LocalState(fx.State),ui);
        var shell = services.GetRequiredService<ShellModel>();
        var window = new MainWindow();
        window.Connect(shell);
        window.Show();
        try
        {
            await shell.InitializeAsync();
            await shell.AddProjectAsync();
            await shell.ScanAsync();
            await shell.NavigateAsync(Area.Dependencies);
            var page = shell.Section<DependenciesModel>();
            if (!exported || File.Exists(Path.Combine(lab,"Assets/Harbor/Scenes/Marker Run.unity")))
            {
                Assert.Equal("Marker Run.unity",page.Name);
                while (!page.Outgoing.Any(r=>r.Name=="MarkerRun.cs") && page.NextOut)
                    await page.PageCommand.ExecuteAsync("out+");
                var route=page.Outgoing.Single(r=>r.Name=="MarkerRun.cs");
                Assert.Equal(Confidence.Inferred,route.Edge.Confidence);
                await page.FollowAsync(route);
                Assert.Contains(page.Incoming,r=>r.Name=="Marker Run.unity");
                page.Query="Signal Harbor.unity";
                await page.PickAsync();
            }
            Assert.Equal("Signal Harbor.unity",page.Name);
            while (!page.Outgoing.Any(r => r.Name=="North Light.prefab") && page.NextOut)
                await page.PageCommand.ExecuteAsync("out+");
            var light = page.Outgoing.Single(r=>r.Name=="North Light.prefab");
            Assert.Equal(Confidence.Inferred,light.Edge.Confidence);
            await page.FollowAsync(light);
            Assert.True(page.HasGuid);
            Assert.True(page.CanGoBack);
            Assert.Contains(page.Incoming,r => r.Name=="Signal Harbor.unity");
            Assert.True(page.NextOut);
            await page.PageCommand.ExecuteAsync("out+");
            Assert.Contains(page.Outgoing,r => r.Name=="HarborBeacon.cs");
            await page.PageCommand.ExecuteAsync("out-");
            Assert.Equal(exported,page.Available);
            if (exported)
            {
                await page.ImportAsync();
                Assert.True(page.Imported, shell.Notice);
                Assert.Equal(Confidence.Confirmed,page.Incoming.Single(r => r.Name=="Signal Harbor.unity").Edge.Confidence);
                Assert.True(page.HasEditorInfo);
            }
            shell.DismissCommand.Execute(null);
            Capture(window,exported ? "12-graph" : "12-offline");
            page.Filter = (int)AssetKind.Script + 1;
            await Until(() => !page.Loading);
            Assert.Equal("HarborBeacon.cs",Assert.Single(page.Outgoing).Name);
            await page.FollowAsync(page.Outgoing[0]);
            Assert.Equal("HarborBeacon.cs",page.Name);
            await page.BackCommand.ExecuteAsync(null);
            Assert.Equal("North Light.prefab",page.Name);
            page.Query = "Signal pair.wav";
            await page.PickAsync();
            Assert.Equal("Signal pair.wav",page.Name);
            await page.InAssetsCommand.ExecuteAsync(null);
            Assert.Equal(page.Key,shell.Section<AssetsModel>().Selected?.Path);
        }
        finally { window.Close(); }
    }
}
