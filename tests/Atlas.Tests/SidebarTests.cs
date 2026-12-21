using Atlas.Desktop;
using Atlas.Desktop.Controls;
using Atlas.Infrastructure;
using Avalonia;
using Avalonia.Automation.Peers;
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
    static Point SidebarCenter(Control control, Visual relative) =>
        control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), relative)!.Value;

    static void CheckSidebar(ListBox list, ShellModel shell)
    {
        Assert.Equal(shell.Current, list.SelectedItem);
        Assert.Equal(shell.RailNavigation.Count, list.GetRealizedContainers().Count());
        var scroll = Assert.Single(list.GetVisualDescendants().OfType<ScrollViewer>());
        Assert.True(scroll.Extent.Height <= scroll.Viewport.Height + .01, $"Extent {scroll.Extent} viewport {scroll.Viewport}");
        double previousBottom = 0;
        for (int i = 0; i < shell.RailNavigation.Count; i++)
        {
            var item = Assert.IsType<ListBoxItem>(list.ContainerFromIndex(i));
            var nav = shell.RailNavigation[i];
            var row = item.Presenter;
            Assert.NotNull(row);
            var icon = Assert.Single(row.GetVisualDescendants().OfType<Glyph>());
            var text = Assert.Single(row.GetVisualDescendants().OfType<TextBlock>());
            Assert.InRange(row.Bounds.Height, 35, 37);
            Assert.Equal(nav.Title, ControlAutomationPeer.CreatePeerForElement(item)?.GetName());
            Assert.Equal(nav.Hint, ToolTip.GetTip(row));
            Assert.Equal(shell.Expanded, text.IsVisible);
            Assert.InRange(Math.Abs(SidebarCenter(icon, row).Y - row.Bounds.Height / 2), 0, 1);
            if (shell.Compact)
                Assert.InRange(Math.Abs(SidebarCenter(icon, row).X - row.Bounds.Width / 2), 0, 1);
            else
            {
                Assert.InRange(Math.Abs(SidebarCenter(text, row).Y - row.Bounds.Height / 2), 0, 1);
                Assert.True(text.TranslatePoint(default, row)!.Value.X + text.Bounds.Width <= row.Bounds.Width);
            }

            double top = row.TranslatePoint(default, list)!.Value.Y;
            var divider = item.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("rule"));
            Assert.Equal(nav.SectionStart, divider.IsVisible);
            if (nav.SectionStart)
            {
                double middle = SidebarCenter(divider, list).Y;
                Assert.True(middle - previousBottom >= 5 && top - middle >= 5);
                Assert.InRange(Math.Abs((middle - previousBottom) - (top - middle)), 0, 1.5);
            }
            previousBottom = top + row.Bounds.Height;
        }
    }

    [AvaloniaFact]
    public async Task SidebarKeyboardReachesAllModulesAcrossDividersAndScrolling()
    {
        using var fx = new Fixture();
        using var services = App.BuildServices(new LocalState(fx.State), new TestInteraction());
        var shell = services.GetRequiredService<ShellModel>();
        var window = new MainWindow();
        window.Connect(shell);
        window.Show();
        try
        {
            await shell.InitializeAsync();
            window.Width = 810;
            window.Height = 440;
            var list = window.FindControl<ListBox>("ModuleList")!;
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            Assert.True(shell.Compact);
            Assert.True(Assert.IsType<ListBoxItem>(list.ContainerFromIndex(0)).Focus());
            for (int i = 1; i < shell.RailNavigation.Count; i++)
            {
                window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
                window.KeyReleaseQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var selected = Assert.IsType<ListBoxItem>(list.ContainerFromIndex(i));
                Assert.Equal(shell.RailNavigation[i], shell.Current);
                Assert.Equal(shell.Current, list.SelectedItem);
                Assert.True(selected.IsFocused);
                Assert.NotNull(selected.Presenter?.BorderBrush);
                var icon = Assert.Single(selected.GetVisualDescendants().OfType<Glyph>());
                Assert.InRange(SidebarCenter(icon, list).Y, 9, list.Bounds.Height - 9);
                if (shell.Current!.SectionStart) Capture(window, $"Sidebar-Key-{shell.Current.Area}");
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task SidebarSeparatesGroupsWithoutMovingTheSelectedContent()
    {
        using var fx = new Fixture();
        using var services = App.BuildServices(new LocalState(fx.State),
            new TestInteraction { FolderResult = fx.Destination, Answer = "Signal Harbor", Accept = true });
        var shell = services.GetRequiredService<ShellModel>();
        var window = new MainWindow();
        window.Connect(shell);
        window.Show();
        try
        {
            await shell.InitializeAsync();
            await shell.OpenDemoAsync();
            var list = window.FindControl<ListBox>("ModuleList")!;
            void Layout() { window.UpdateLayout(); Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); }
            void Click(Point point)
            {
                window.MouseMove(point, RawInputModifiers.None);
                window.MouseDown(point, MouseButton.Left, RawInputModifiers.LeftMouseButton);
                window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
                Layout();
            }

            foreach (var (es, scale) in new[] { (false, 1d), (true, 1.25), (false, 1.5), (true, 2d) })
            {
                shell.SaveOptions(shell.Options with { Language = es ? "es" : "en", Light = es });
                window.SetRenderScaling(scale);
                window.Width = 1280;
                window.Height = 720;
                shell.Compact = false;
                await shell.NavigateAsync(Area.Overview);
                shell.DismissCommand.Execute(null);
                Layout();
                CheckSidebar(list, shell);
                foreach (var area in new[] { Area.Storage, Area.VersionControl })
                {
                    var current = shell.Current;
                    var item = Assert.IsType<ListBoxItem>(list.ContainerFromItem(shell.RailNavigation.Single(x => x.Area == area)));
                    var divider = item.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("rule"));
                    Click(SidebarCenter(divider, window));
                    Assert.Equal(current, shell.Current);
                    var point = SidebarCenter(item.GetVisualDescendants().OfType<Glyph>().Single(), window);
                    // Check the icon and the empty end of a row where a scrollbar can steal the click.
                    if (area == Area.VersionControl)
                        point = point.WithX(list.TranslatePoint(new Point(list.Bounds.Width - 5, 0), window)!.Value.X);
                    Click(point);
                    Assert.True(shell.Current?.Area == area, $"At {scale}, click at {point} hit {window.InputHitTest(point)} instead of {area}.");
                    await Until(() => shell.Page.Area == area && shell.Idle);
                    window.MouseMove(new Point(320, 115), RawInputModifiers.None);
                    Layout();
                    CheckSidebar(list, shell);
                    Capture(window, $"Sidebar-{area}-{scale * 100}");
                }
                shell.ToggleSidebarCommand.Execute(null);
                Layout();
                CheckSidebar(list, shell);
                Capture(window, $"Sidebar-Compact-{scale * 100}");
            }
            await shell.SwitchWorkspaceAsync();
            Layout();
            Assert.True(shell.OptimizerMode);
            CheckSidebar(list, shell);
        }
        finally { window.Close(); }
    }
}
