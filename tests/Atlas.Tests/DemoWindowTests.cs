using Atlas.Analytics;
using Atlas.Desktop;
using Atlas.Infrastructure;
using Atlas.Unity;
using Avalonia.Controls;
using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.Tests;

public sealed partial class WindowTests
{
    [AvaloniaFact]
    public async Task DemoCopiesOnceDrillsDownAndDetectsIntendedPair()
    {
        using var f=new Fixture();
        var ui=new TestInteraction {FolderResult=f.Destination,Answer="Signal Harbor"};
        using var provider=App.BuildServices(new LocalState(f.State),ui);
        var shell=provider.GetRequiredService<ShellModel>();
        var window=new MainWindow();
        window.Connect(shell);
        window.Show();
        try
        {
            await shell.InitializeAsync();
            Capture(window,"16-first-use");
            var picture=window.GetVisualDescendants().OfType<Image>().First(i=>i.Source!=null);
            var caption=window.GetVisualDescendants().OfType<TextBlock>().First(t=>t.Text==shell.L.DemoHint);
            Assert.True(picture.TranslatePoint(new Point(picture.Bounds.Width,0),window)!.Value.X<=caption.TranslatePoint(new Point(0,0),window)!.Value.X);
            await shell.OpenDemoAsync();
            var sample=shell.Active;
            Assert.NotNull(sample);
            Assert.True(shell.Indexed,shell.Notice);
            Assert.True(RelativePath.Under(sample.Root,f.Destination));
            Assert.True(sample.Info.Complete);
            var overview=shell.Section<OverviewModel>();
            Assert.Equal(5,overview.Largest.Count);
            shell.DismissCommand.Execute(null);
            Capture(window,"17-signal-harbor");
            var bars=window.GetVisualDescendants().OfType<Grid>().Where(g=>g.Classes.Contains("assetBar")).ToList();
            Assert.Equal(5,bars.Count);
            foreach(var bar in bars)
            {
                var size=bar.Children[1].Bounds;
                var track=bar.Children[2].Bounds;
                Assert.True(size.Right <= track.Left && track.Right <= bar.Children[3].Bounds.Left,$"{size} / {track} / {bar.Children[3].Bounds}");
            }
            var biggest=overview.Largest[0];
            await overview.OpenFileCommand.ExecuteAsync(biggest);
            Assert.Equal(biggest.Title,shell.Section<AssetsModel>().Selected?.Path);
            await shell.NavigateAsync(Area.Dependencies);
            var graph=shell.Section<DependenciesModel>();
            Assert.Equal("Marker Run.unity",graph.Name);
            Assert.True(graph.HasOut);
            graph.Query="Signal Harbor.unity";
            await graph.PickAsync();
            Assert.Equal("Signal Harbor.unity",graph.Name);
            Assert.True(graph.HasOut);
            graph.Query="North Light.prefab";
            await graph.PickAsync();
            Assert.Equal("North Light.prefab",graph.Name);
            Assert.Contains(graph.Incoming,x=>x.Name=="Signal Harbor.unity");
            Capture(window,"18-harbor-graph");
            await shell.NavigateAsync(Area.Diagnostics);
            var reports=shell.Section<DiagnosticsModel>();
            await reports.ChangeTabAsync("2");
            await reports.CheckAsync();
            Assert.Contains(reports.Results,r=>r.Data.Path.Contains("Tide") && r.Data.Code=="duplicate");
            shell.DismissCommand.Execute(null);
            Capture(window,"19-harbor-duplicates");
            await reports.ChangeTabAsync("0");
            await reports.CheckAsync();
            Assert.DoesNotContain(reports.Results,x=>x.Data.Severity==Severity.Error);
            var ct=TestContext.Current.CancellationToken;
            await Assert.ThrowsAsync<IOException>(()=>shell.Manager.CopySampleAsync(f.Destination,"Signal Harbor",ct));
            Assert.Single(shell.Catalog);
            Assert.True(File.Exists(Path.Combine(sample.Root,"Assets/Harbor/Audio/Signal pair.wav.meta")));
            Assert.False(File.Exists(Path.Combine(sample.Root,CompanionReader.Location)));
        }
        finally {window.Close();}
    }
}
