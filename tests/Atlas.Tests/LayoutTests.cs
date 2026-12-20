using Atlas.Desktop;
using Atlas.Infrastructure;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.Tests;

public sealed partial class WindowTests
{
    [AvaloniaFact]
    public async Task InspectorKeyboardResizePersistsWithoutSavingAutomaticCollapse()
    {
        using var f=new Fixture();
        var state=new LocalState(f.State);
        using var provider=App.BuildServices(state,new TestInteraction());
        var shell=provider.GetRequiredService<ShellModel>();
        var w=new MainWindow();
        w.Connect(shell);
        w.Show();
        double intended=0;
        try
        {
            await shell.InitializeAsync();
            var handle=w.FindControl<GridSplitter>("InspectorSplitter")!;
            var pane=w.FindControl<Border>("DetailsPane")!;
            void Arrange() { w.UpdateLayout(); Dispatcher.UIThread.RunJobs(); w.UpdateLayout(); }
            Arrange();
            Assert.Equal(310,pane.Bounds.Width);
            Assert.True(handle.Focus());
            w.KeyPressQwerty(PhysicalKey.ArrowLeft,RawInputModifiers.None);
            w.KeyReleaseQwerty(PhysicalKey.ArrowLeft,RawInputModifiers.None);
            Arrange();
            intended=pane.Bounds.Width;
            Assert.Equal(326,intended);
            var origin=handle.TranslatePoint(new Point(handle.Bounds.Width/2,65),w)!.Value;
            var end=new Point(origin.X-44,origin.Y);
            w.MouseMove(origin,RawInputModifiers.None);
            w.MouseDown(origin,MouseButton.Left,RawInputModifiers.LeftMouseButton);
            w.MouseMove(end,RawInputModifiers.LeftMouseButton);
            w.MouseUp(end,MouseButton.Left,RawInputModifiers.None);
            Arrange();
            intended=pane.Bounds.Width;
            Assert.Equal(370,intended);
            shell.ToggleInspectorCommand.Execute(null);
            Arrange();
            Assert.False(pane.IsVisible);
            Assert.Equal(0,w.FindControl<Grid>("PageLayout")!.ColumnDefinitions[2].ActualWidth);
            shell.ToggleInspectorCommand.Execute(null);
            Arrange();
            Assert.Equal(intended,pane.Bounds.Width);
            w.Width=950;
            Arrange();
            Assert.True(shell.Compact);
            Assert.False(shell.ShowInspector);
            shell.ToggleInspectorCommand.Execute(null);
            Arrange();
            Assert.Equal(260,pane.Bounds.Width);
            w.Width=1420;
            Arrange();
            Assert.False(shell.Compact);
            Assert.Equal(intended,pane.Bounds.Width);
            w.Width=950;
            Arrange();
        }
        finally { w.Close(); }
        var saved=shell.Db.Load();
        Assert.Equal(intended,saved.InspectorWidth);
        Assert.False(saved.CompactSidebar);
        using var restarted=App.BuildServices(state,new TestInteraction());
        var next=restarted.GetRequiredService<ShellModel>();
        var wide=new MainWindow();
        wide.Connect(next);
        wide.Width=1420;
        wide.Show();
        try
        {
            await next.InitializeAsync();
            wide.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(intended,wide.FindControl<Border>("DetailsPane")!.Bounds.Width);
            Assert.False(next.Compact);
        }
        finally { wide.Close(); }
    }

    [AvaloniaFact]
    public async Task LocalizedNavigationAndCompactInspection()
    {
        using var f=new Fixture();
        var ui=new TestInteraction {FolderResult=f.Destination,Answer="Signal Harbor"};
        using var provider=App.BuildServices(new LocalState(f.State),ui);
        var shell=provider.GetRequiredService<ShellModel>();
        var w=new MainWindow();
        w.Connect(shell);
        w.Show();
        void Shortcut(PhysicalKey key)
        {
            w.KeyPressQwerty(key, RawInputModifiers.Control);
            w.KeyReleaseQwerty(key, RawInputModifiers.Control);
            Dispatcher.UIThread.RunJobs();
        }
        try
        {
            await shell.InitializeAsync();
            Assert.Equal("Documentation/index.html",shell.Guide);
            Assert.Contains("Work with Atlas",File.ReadAllText(SafeFileSystem.Child(AppContext.BaseDirectory,shell.Guide)));
            await shell.OpenDemoAsync();
            Assert.True(shell.Indexed,shell.Notice);
            Shortcut(PhysicalKey.Digit9);
            Assert.Equal(Area.Settings,shell.Page.Area);
            var settings=shell.Section<SettingsModel>();
            settings.Light=true;
            settings.Language=1;
            await settings.SaveCommand.ExecuteAsync(null);
            shell.DismissCommand.Execute(null);
            Assert.True(shell.L.Spanish);
            Assert.Equal("Documentation/es.html",shell.Guide);
            Assert.Contains("Recorrido con Signal Harbor",File.ReadAllText(SafeFileSystem.Child(AppContext.BaseDirectory,shell.Guide)));
            Assert.Equal("Listo",shell.Banner);
            Shortcut(PhysicalKey.F);
            Assert.True(w.FindControl<TextBox>("GlobalSearch")!.IsFocused);
            Shortcut(PhysicalKey.B);
            Assert.True(shell.Compact);
            Shortcut(PhysicalKey.B);
            Assert.False(shell.Compact);

            foreach (var (width,height) in new[]{ (1280,740), (950,650) })
            {
                w.Width=width;
                w.Height=height;
                w.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(width<1090,!shell.ShowInspector);
                if (!shell.ShowInspector) Shortcut(PhysicalKey.I);
                Assert.True(shell.ShowInspector);
                foreach (var nav in shell.Navigation)
                {
                    await shell.NavigateAsync(nav.Area);
                    Assert.Equal(nav.Area,shell.Current!.Area);
                    if(nav.Area==Area.Assets)
                    {
                        await shell.GoFileAsync("Assets/Harbor/Textures/Tide.png");
                        var a=shell.Section<AssetsModel>();
                        await Until(()=>a.HasImage);
                        Assert.True(a.HasSelection);
                        Assert.Equal("Assets/Harbor/Textures", a.SelectedFolder?.Key);
                    }
                    if(nav.Area==Area.Diagnostics)
                    {
                        var d=shell.Section<DiagnosticsModel>();
                        await d.ChangeTabAsync("2");
                        await d.CheckAsync();
                    }
                    if(nav.Area==Area.Dependencies)
                    {
                        var d=shell.Section<DependenciesModel>();
                        d.Query="North Light.prefab";
                        await d.PickAsync();
                    }
                    shell.DismissCommand.Execute(null);
                    Capture(w,"ES-"+width+"-"+nav.Area);
                    Assert.Contains(w.GetVisualDescendants().OfType<TextBlock>(),t=>t.Text==nav.Title);
                    Assert.NotNull(w.FindControl<Border>("DetailsPane"));
                    Assert.Contains(w.GetVisualDescendants().OfType<TextBlock>(),t=>t.Text==shell.Banner);
                    if (nav.Area==Area.Dependencies)
                    {
                        var lines=w.GetVisualDescendants().OfType<Atlas.Desktop.Controls.GraphLines>().Single();
                        var nodes=w.GetVisualDescendants().OfType<Button>().Where(b=>b.Classes.Contains("graphNode")).ToList();
                        Assert.NotEmpty(nodes);
                        Assert.All(nodes,b=>Assert.Equal(lines.Pitch,b.Bounds.Height+b.Margin.Top+b.Margin.Bottom));
                    }
                }
            }
            w.Width=830;
            w.Height=455;
            w.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            if (shell.ShowInspector) Shortcut(PhysicalKey.I);
            Assert.True(shell.Compact);
            foreach (var nav in shell.Navigation)
            {
                await shell.NavigateAsync(nav.Area);
                shell.DismissCommand.Execute(null);
                Capture(w,"ES-830-"+nav.Area);
                var viewport=w.FindControl<ScrollViewer>("PageViewport")!;
                if (nav.Area is Area.Backups or Area.VersionControl or Area.Dependencies)
                {
                    Assert.True(viewport.Extent.Height>=550);
                    viewport.ScrollToEnd();
                    w.UpdateLayout();
                    Assert.True(viewport.Offset.Y>0);
                }
                if (nav.Area==Area.Assets) Assert.Equal(0,viewport.Offset.Y);
                Assert.True(viewport.Viewport.Height<=400);
                Assert.True(viewport.Bounds.Width>=750);
            }
            Shortcut(PhysicalKey.I);
            Capture(w,"ES-830-Inspector");
            var details=w.FindControl<Border>("DetailsPane")!;
            Assert.True(details.IsVisible);
            Assert.Equal(0,Grid.GetColumn(details));
            Assert.True(details.Bounds.Width>=260);
            TypeKey(w,PhysicalKey.Escape);
            Assert.False(shell.ShowInspector);
            ui.Result=0;
            Shortcut(PhysicalKey.K);
            await Until(()=>shell.Page.Area==Area.Overview);
        }
        finally {w.Close();}
    }
}
