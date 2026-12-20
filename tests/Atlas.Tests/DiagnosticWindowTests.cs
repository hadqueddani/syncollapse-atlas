using Atlas.Desktop;
using Atlas.Infrastructure;
using Avalonia.Headless.XUnit;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.Tests;

public sealed partial class WindowTests
{
    [AvaloniaFact]
    public async Task ReviewFindingsAndRefuseThenRestoreCleanup()
    {
        using var fx = new Fixture().Unity();
        var temp = fx.Put("Temp/some.tmp","only temporary");
        fx.Put("Assets/First.txt","equal");
        fx.Put("Assets/Second.txt","equal");
        fx.Put("Assets/Scene.unity","%YAML 1.1\n  object: {guid: 12345678901234567890123456789012}\n");
        fx.Put("Assets/Bad.mat.meta", "guid: aaaa1111aaaa1111aaaa1111aaaa1111\n");
        var ui = new TestInteraction { FolderResult = fx.Project };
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
            shell.DismissCommand.Execute(null);
            await shell.NavigateAsync(Area.Diagnostics);
            var page = shell.Section<DiagnosticsModel>();
            await page.CheckAsync();
            Assert.True(page.HasCheck,shell.Notice);
            Assert.Contains(page.Results,x => x.Data.Code == "unresolved");
            Capture(window,"10-diagnostics");
            await page.ChangeTabAsync("2");
            await page.CheckAsync();
            Assert.Equal("duplicate",Assert.Single(page.Results).Data.Code);
            await page.ShowAsync();
            Assert.Equal(2,shell.Section<AssetsModel>().Rows.Count);
            await shell.NavigateAsync(Area.Diagnostics);
            await page.ChangeTabAsync("3");
            await page.ReviewAsync();
            Assert.True(File.Exists(temp));
            Assert.Single(ui.LastRows!);
            ui.Accept = true;
            await page.ReviewAsync();
            Assert.False(File.Exists(temp),shell.Notice);
            Assert.True(page.HasBatch,shell.Notice);
            Capture(window,"11-recovery");
            await page.RestoreCommand.ExecuteAsync(null);
            Assert.Equal("only temporary",File.ReadAllText(temp));
        }
        finally { window.Close(); }
    }
}
