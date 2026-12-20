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
            ui.Result=0;
            Shortcut(PhysicalKey.K);
            await Until(()=>shell.Page.Area==Area.Overview);
        }
        finally {w.Close();}
    }
}
