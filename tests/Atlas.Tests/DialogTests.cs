using Atlas.Desktop;
using Atlas.Infrastructure;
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
    static void TypeKey(Window dialog, PhysicalKey key)
    {
        dialog.KeyPressQwerty(key,RawInputModifiers.None);
        if (dialog.IsVisible) dialog.KeyReleaseQwerty(key,RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    static Window Popup(Window owner,string basename)
    {
        Dispatcher.UIThread.RunJobs();
        var popup=Assert.Single(owner.OwnedWindows);
        popup.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        using var frame=popup.CaptureRenderedFrame();
        Assert.NotNull(frame);
        Assert.InRange(frame.PixelSize.Width,420,760);
        Assert.True(frame.PixelSize.Height<=660,$"Dialog too tall at {frame.PixelSize.Height}");
        if (Environment.GetEnvironmentVariable("ATLAS_CAPTURE") is string folder)
        {
            Directory.CreateDirectory(folder);
            frame.Save(Path.Combine(folder,basename+".png"),Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        }
        return popup;
    }

    [AvaloniaFact]
    public async Task ActualReviewRequiresExplicitActionAndPaletteRespectsEscape()
    {
        using var f=new Fixture().Unity();
        var temp=f.Put("Temp/Cache Δ.txt","disposable data");
        var ui=new Interaction();
        using var services=App.BuildServices(new LocalState(f.State),ui);
        var shell=services.GetRequiredService<ShellModel>();
        var w=new MainWindow();
        ui.Owner=w;
        w.Connect(shell);
        w.Show();
        try
        {
            await shell.InitializeAsync();
            var p=shell.Manager.Register(f.Project);
            await shell.SelectAsync(p.Id);
            await shell.ScanAsync();
            shell.DismissCommand.Execute(null);
            var command=shell.PaletteAsync();
            var palette=Popup(w,"20-palette");
            TypeKey(palette,PhysicalKey.Escape);
            await command;
            Assert.Equal(Area.Overview,shell.Page.Area);
            command=shell.PaletteAsync();
            palette=Popup(w,"20-palette");
            palette.KeyTextInput("diagnostics");
            Dispatcher.UIThread.RunJobs();
            TypeKey(palette,PhysicalKey.Enter);
            await command;
            Assert.Equal(Area.Diagnostics,shell.Page.Area);
            var page=shell.Section<DiagnosticsModel>();
            await page.ChangeTabAsync("3");
            var review=page.ReviewAsync();
            await Until(()=>w.OwnedWindows.Count>0 || review.IsCompleted);
            var dialog=Popup(w,"21-confirm");
            var buttons=dialog.GetVisualDescendants().OfType<Button>().ToList();
            Assert.True(buttons.Single(b=>b.IsCancel).IsFocused);
            Assert.DoesNotContain(buttons,b=>b.IsDefault);
            TypeKey(dialog,PhysicalKey.Enter);
            await review.WaitAsync(TimeSpan.FromSeconds(3),TestContext.Current.CancellationToken);
            Assert.True(File.Exists(temp));
            Assert.Empty(page.Batches);
            review=page.ReviewAsync();
            await Until(()=>w.OwnedWindows.Count>0 || review.IsCompleted);
            dialog=Popup(w,"21-confirm");
            TypeKey(dialog,PhysicalKey.Escape);
            await review.WaitAsync(TimeSpan.FromSeconds(3),TestContext.Current.CancellationToken);
            Assert.True(File.Exists(temp));
            Assert.Empty(page.Batches);
            review=page.ReviewAsync();
            await Until(()=>w.OwnedWindows.Count>0 || review.IsCompleted);
            dialog=Popup(w,"21-confirm");
            Assert.True(dialog.GetVisualDescendants().OfType<Button>().Single(b=>b.Content?.ToString()==shell.L.Move).Focus());
            TypeKey(dialog,PhysicalKey.Enter);
            await review.WaitAsync(TimeSpan.FromSeconds(10),TestContext.Current.CancellationToken);
            Assert.False(File.Exists(temp),shell.Notice);
            Assert.Equal("quarantined",Assert.Single(page.Batches).Data.Status);
            var prompt=ui.Prompt("Tags","Testing","old",shell.L.Save);
            dialog=Popup(w,"22-prompt");
            dialog.KeyTextInput("reviewed");
            TypeKey(dialog,PhysicalKey.Enter);
            Assert.Equal("reviewed",await prompt.WaitAsync(TimeSpan.FromSeconds(3),TestContext.Current.CancellationToken));
        }
        finally
        {
            foreach(var popup in w.OwnedWindows.ToArray()) popup.Close();
            w.Close();
        }
    }
}
