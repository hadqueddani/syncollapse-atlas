using Atlas.Desktop;
using Atlas.Infrastructure;
using Avalonia.Headless.XUnit;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.Tests;

public sealed partial class WindowTests
{
    [AvaloniaFact]
    public async Task StorageComparisonsAndNavigation()
    {
        using var fx = new Fixture().Unity();
        static void Sized(Fixture f, string path, long size)
        {
            using var stream = File.OpenWrite(f.Put(path, ""));
            stream.SetLength(size);
        }
        Sized(fx,"Assets/Music/Track.wav", 10 * Units.MiB);
        Sized(fx,"Assets/Art/Sea.png", 7 * Units.MiB);
        Sized(fx,"Library/Artifacts/artifact.bin", 16 * Units.MiB);
        Sized(fx,"Library/ShaderCache/cache.bin", 11 * Units.MiB);
        Sized(fx,"Logs/Editor.log", 2 * Units.MiB);
        Sized(fx,"Temp/Job/data.tmp", 3 * Units.MiB);
        var ui = new TestInteraction { FolderResult = fx.Project };
        using var services = App.BuildServices(new LocalState(fx.State), ui);
        var shell = services.GetRequiredService<ShellModel>();
        var window = new MainWindow();
        window.Connect(shell);
        window.Show();
        try
        {
            await shell.InitializeAsync();
            await shell.AddProjectAsync();
            await shell.NavigateAsync(Area.Storage);
            await shell.ScanAsync();
            var page = shell.Section<StorageModel>();
            Assert.False(page.HasHistory);
            Sized(fx, "Assets/Models/Ship.fbx", 6 * Units.MiB);
            await shell.ScanAsync();
            Sized(fx, "Library/Artifacts/import.bin", 4 * Units.MiB);
            await shell.ScanAsync();
            Assert.True(page.HasHistory, shell.Notice);
            shell.DismissCommand.Execute(null);
            Assert.Equal("+4 MiB", page.Delta);
            page.ComparePointCommand.Execute(page.Points[0]);
            Assert.Equal("+10 MiB", page.Delta);
            Assert.Equal("+4 MiB", page.GeneratedDelta);
            Assert.Equal("+2", page.CountDelta);
            Assert.Equal("Library/Artifacts/artifact.bin", page.Largest[0].Title);
            Capture(window, "08-storage");
            await page.DrillAsync(page.Map[0]);
            var explorer = shell.Section<AssetsModel>();
            Assert.Equal(Area.Assets, shell.Page.Area);
            Assert.Equal("Library", explorer.Folder);
            Assert.Equal(3, explorer.Rows.Count);
            await shell.NavigateAsync(Area.Storage);
            page.MapType = 1;
            Capture(window, "09-storage-types");
            await page.DrillAsync(page.Categories.First(x => x.Query.Kind == AssetKind.Model));
            Assert.Equal("Ship.fbx", Assert.Single(explorer.Rows).Name);
        }
        finally { window.Close(); }
    }
}
