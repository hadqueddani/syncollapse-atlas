using Atlas.Desktop;
using Atlas.Infrastructure;
using Atlas.Optimizer;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.Tests;

public sealed partial class OptimizerWindowTests
{
    static CancellationToken Ct=>MediaLab.Token;
    static async Task Settle(OptimizerModel media)
    {
        for(int i=0;i<250 && media.PreviewBusy;i++)await Task.Delay(20,Ct);
        await Task.Delay(80,Ct);
        Dispatcher.UIThread.RunJobs();
        Assert.False(media.PreviewBusy);
    }
    [AvaloniaFact]
    public async Task WholeFlowAndRenderedViews()
    {
        using var lab=new MediaLab();
        var fx=lab.Fixture;
        var ui=new TestInteraction{FolderResult=fx.Destination};
        var source=lab.Png("Assets/Graphics/Marina.png",428,294,seed:17);
        lab.Png("Assets/Graphics/Blue-water.png",740,510,seed:21);
        lab.Png("Assets/Graphics/Map_normal.png",740,510,seed:5);
        lab.Png("Assets/Graphics/Marker.png",240,148,seed:21);
        using var services=App.BuildServices(lab.State,ui);
        var shell=services.GetRequiredService<ShellModel>();
        var window=new MainWindow();
        window.Connect(shell);
        window.Show();
        window.Width=1400;
        window.Height=860;
        var media=shell.Media;
        try
        {
            await shell.InitializeAsync();
            await shell.SwitchWorkspaceAsync();
            Assert.True(shell.OptimizerMode);
            Assert.Same(media,shell.Page);
            Assert.Equal(9,shell.Navigation.Count);
            Assert.Equal(Area.Queue,shell.Navigation[5].Area);
            WindowTests.Capture(window,"media-home");
            await media.ImportAsync([fx.Project],true);
            Assert.Equal(Area.Queue,media.Area);
            Assert.True(media.Rows.Count==4,shell.Notice);
            await Settle(media);
            Assert.NotNull(media.BeforeImage);
            WindowTests.Capture(window,"media-queue");
            await shell.NavigateAsync(Area.Optimizer);
            shell.SearchText="Marker";
            await shell.SearchAsync();
            Assert.Equal(Area.Queue,media.Area);
            Assert.Equal("Marker.png",Assert.Single(media.Rows).Name);
            shell.SearchText="";
            await shell.SearchAsync();
            Assert.Equal(4,media.Rows.Count);
            ComboBox Box(string name)=>window.GetVisualDescendants().OfType<ComboBox>().Single(c=>c.Name==name);
            Assert.Equal(0,Box("ExtensionBox").SelectedIndex);
            Assert.True(Box("PresetBox").SelectedIndex>=0);
            Assert.Equal("png",Box("FormatBox").SelectedItem);
            Box("ExtensionBox").SelectedIndex=1;
            Assert.Equal("PNG",media.Extension);
            Box("ExtensionBox").SelectedIndex=0;
            media.Selected=media.Rows.First(x=>x.Name=="Marker.png");
            media.Profile=media.ForType.First(x=>x.Name=="Web Optimized");
            media.Editor.Quality=82;
            media.Rows.First(x=>x.Name=="Blue-water.png").Marked=true;
            await media.ApplyCommand.ExecuteAsync(null);
            Assert.Equal("webp",media.Rows.First(x=>x.Marked).Job.Options.Format);
            media.Rows.First(x=>x.Marked).Marked=false;
            await media.StartAsync();
            Assert.Empty(Directory.GetFiles(fx.Destination));
            Assert.All(media.Rows,r=>Assert.True(r.Pending));
            Assert.Equal(4,ui.LastRows!.Count);
            ui.Accept=true;
            await media.StartAsync();
            Assert.Equal(4,media.Rows.Count);
            Assert.All(media.Rows,r=>Assert.True(r.Job.Verified,r.Job.Error+" "+shell.Notice));
            Assert.Equal(4,media.Totals.Completed);
            Assert.Equal(4,Directory.GetFiles(fx.Destination).Length);
            Assert.NotNull(media.Selected);
            await Settle(media);
            WindowTests.Capture(window,"media-done");
            await media.CompareAsync();
            await Settle(media);
            Assert.NotNull(media.AfterImage);
            media.Split=38;
            WindowTests.Capture(window,"media-split");
            media.CloseComparison();
            await shell.NavigateAsync(Area.History);
            Assert.Equal(4,media.Rows.Count);
            await Settle(media);
            media.Selected=media.Rows.Single(x=>x.Name=="Marker.png");
            Assert.False(media.HasFinished);
            Assert.True(media.ShowParameters);
            Assert.Contains("Q 82",media.RecordedRecipe);
            await Settle(media);
            WindowTests.Capture(window,"media-history");
            await media.ReportCommand.ExecuteAsync("json");
            Assert.Single(Directory.GetFiles(fx.Destination,"*.json"));
            await shell.NavigateAsync(Area.Presets);
            media.Profile=media.LibraryRows.Single(r=>r.Name=="Gameplay Recording");
            Assert.True(media.Editor.Video);
            WindowTests.Capture(window,"media-presets");
            Assert.Equal("H.264",Box("CodecBox").SelectedItem);
            Assert.Same(media.Editor,Box("FormatBox").DataContext);
            Assert.True(media.Engine.Supports("webm"),media.EngineName + " " + media.EngineIssue);
            Assert.False(shell.Busy);
            int dest=Array.IndexOf(media.Editor.OutputFormats,"webm");
            Box("FormatBox").SetCurrentValue(Avalonia.Controls.Primitives.SelectingItemsControl.SelectedIndexProperty,dest);
            Assert.Equal(dest,Box("FormatBox").SelectedIndex);
            Assert.Equal("webm",media.Editor.Format);
            await Settle(media);
            Assert.Equal("webm",media.Editor.Format);
            Assert.Equal("VP8",Box("CodecBox").SelectedItem);
            Assert.False(media.Editor.CanSelectRate);
            Assert.Equal(48000,Formats.Rates[media.Editor.SampleRate]);
            Box("CodecBox").SelectedIndex=1;
            Assert.Equal("VP9",media.Editor.Value.Codec);
            ui.Answer="Atlas Studio 1440";
            media.Editor.MaxEdge=1440;
            await media.SaveProfileCommand.ExecuteAsync(null);
            Assert.Single(lab.Db.Custom());
            Assert.Equal(1440,lab.Db.Custom()[0].Options.MaxEdge);
            shell.SaveOptions(shell.Options with {Light=true,Language="es"});
            await shell.NavigateAsync(Area.Images);
            WindowTests.Capture(window,"media-light");
            window.Width=900;window.Height=525;
            await Task.Delay(100,Ct);
            WindowTests.Capture(window,"media-compact");
            await shell.SwitchWorkspaceAsync();
            Assert.Equal(Area.Overview,shell.Page.Area);
            Assert.False(shell.OptimizerMode);
            Assert.Equal(9,shell.Navigation.Count);
            Assert.True(File.Exists(source));
        }
        finally{window.Close();}
    }
}
