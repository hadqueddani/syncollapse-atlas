using Atlas.Desktop;
using Atlas.Infrastructure;
using Avalonia.Headless.XUnit;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.Tests;

public sealed partial class WindowTests
{
    [AvaloniaFact]
    public async Task CreateVerifyRestoreAndRegisterFromBackupsWindow()
    {
        using var f=new Fixture().Unity();
        var ui=new TestInteraction { FolderResult=f.Project };
        using var provider=App.BuildServices(new LocalState(f.State),ui);
        var shell=provider.GetRequiredService<ShellModel>();
        var window=new MainWindow();
        window.Connect(shell);
        window.Show();
        try
        {
            await shell.InitializeAsync();
            Assert.Equal(9,shell.Navigation.Count);
            await shell.NavigateAsync(Area.Backups);
            var page=shell.Section<BackupsModel>();
            Assert.True(page.External);
            await shell.AddProjectAsync();
            await shell.NavigateAsync(Area.Backups);
            Assert.True(page.InProject);
            ui.FolderResult=f.Destination;
            await page.ChooseAsync();
            await page.CreateAsync("full");
            Assert.Empty(page.Records);
            ui.Accept=true;
            await page.CreateAsync("full");
            Assert.True(page.HasManifest,shell.Notice+" "+page.ReadError);
            Assert.Equal(4,page.Files.Count);
            var path=page.Place;
            f.Put("Assets/Wave.cs","class Sea {}");
            await page.CreateAsync("delta");
            Assert.Equal(2,page.Records.Count);
            Assert.Equal(3,page.Info?.Reused);
            Assert.True(page.HasPacks);
            await page.VerifyAsync();
            Assert.True(page.HasManifest,shell.Notice);
            shell.DismissCommand.Execute(null);
            Capture(window,"15-backups");
            var lists=window.GetVisualDescendants().OfType<ListBox>().ToList();
            Assert.Equal(page.Selected,lists.Single(l=>l.ItemsSource==page.Records).SelectedItem);
            Assert.Equal(page.File,lists.Single(l=>l.ItemsSource==page.Files).SelectedItem);
            page.Search="wave.cs.meta";
            await Until(()=>page.Files.Count==1);
            ui.FolderResult=f.Home;
            ui.Answer="recovered.cs.meta";
            await page.RestoreAsync("file");
            Assert.True(File.Exists(Path.Combine(f.Home,ui.Answer)),shell.Notice);
            Assert.Equal("restore-file",page.Selected?.Record.Type);
            ui.FileResult=path;
            await page.OpenBackupAsync();
            Assert.True(page.External);
            Assert.True(page.HasManifest,shell.Notice);
            ui.Answer="Recovered project";
            await page.RestoreAsync("all");
            Assert.True(page.CanRegister,shell.Notice);
            await page.RegisterAsync();
            Assert.Equal(Area.Overview,shell.Page.Area);
            Assert.Equal("Recovered project",shell.Active?.Name);
            Assert.Equal(2,shell.Catalog.Count);
            Assert.Equal("class Wave {}",await File.ReadAllTextAsync(Path.Combine(shell.Active!.Root,"Assets","Wave.cs"),TestContext.Current.CancellationToken));
        }
        finally { window.Close(); }
    }
}
