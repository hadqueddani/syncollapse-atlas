using Atlas.Desktop;
using Atlas.Infrastructure;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;

namespace Atlas.Tests;

public sealed partial class WindowTests
{
    internal static async Task Until(Func<bool> condition)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        while (!condition()) await Task.Delay(20, timeout.Token);
    }

    [AvaloniaFact]
    public async Task ChangeLayoutAndReadDuringIndexWriteThenCancelFromKeyboard()
    {
        using var fx = new Fixture().Unity();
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
            await shell.ScanAsync();
            await shell.NavigateAsync(Area.Assets);
            var a = shell.Section<AssetsModel>();
            bool reached=false;
            await shell.RunAsync("Index",async token =>
            {
                using var held=shell.Db.BeginIndex(shell.Active!.Id);
                var timer=System.Diagnostics.Stopwatch.StartNew();
                a.Grid=true;
                a.HideMeta=false;
                Assert.True(timer.Elapsed < TimeSpan.FromSeconds(2), "Preference write blocked behind the index transaction.");
                await Until(()=>!a.Loading);
                Assert.Equal(2, a.Rows.Count);
                Assert.True(shell.Options.Grid);
                Assert.False(shell.Db.Load().Grid);
                window.KeyPressQwerty(Avalonia.Input.PhysicalKey.Escape, Avalonia.Input.RawInputModifiers.None);
                window.KeyReleaseQwerty(Avalonia.Input.PhysicalKey.Escape, Avalonia.Input.RawInputModifiers.None);
                reached=token.IsCancellationRequested;
                token.ThrowIfCancellationRequested();
            });
            Assert.True(reached,shell.Notice);
            Assert.False(shell.Busy);
            Assert.True(shell.Db.Load().Grid);
            Assert.False(shell.Db.Load().HideMetadata);
            Assert.Single(shell.Db.History(shell.Active!.Id));
        }
        finally {window.Close();}
    }

    [AvaloniaFact]
    public async Task ScanBrowsePreviewGridAndSearch()
    {
        using var fx = new Fixture().Unity();
        fx.Put("Assets/Materials/Ocean.mat", "%YAML 1.1\n--- !u!21 &2100000\nMaterial:\n  m_Name: Ocean");
        fx.Put("Assets/Materials/Ocean.mat.meta", "fileFormatVersion: 2\nguid: cccc1111cccc1111cccc1111cccc1111\n");
        fx.Put("Assets/Scenes/Coast.unity", "%YAML 1.1\n--- !u!1 &100000\nGameObject:\n  m_Name: Harbor");
        fx.Put("Assets/Models/Anchor.fbx", "sample");
        fx.Put("Assets/Prefabs/Boat.prefab", "%YAML 1.1\nGameObject:\n  m_Name: Boat");
        fx.Put("Assets/Sound/Sea.ogg", "fixture");
        fx.Put("Library/cache.txt", "generated");
        using (var bitmap = new SKBitmap(256, 128))
        {
            bitmap.Erase(SKColors.RoyalBlue);
            using var data = bitmap.Encode(SKEncodedImageFormat.Png, 95);
            File.WriteAllBytes(Path.Combine(fx.Project, "Assets/Water.png"), data.ToArray());
        }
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
            await shell.NavigateAsync(Area.Assets);
            Assert.False(shell.Indexed);
            await shell.ScanAsync();
            Assert.True(shell.Indexed, shell.Notice);
            shell.DismissCommand.Execute(null);
            var page = shell.Section<AssetsModel>();
            Assert.Equal(7, page.Rows.Count);
            var root = page.Folders.Single(x => x.Key == "Assets");
            await page.ToggleFolderAsync(root);
            Assert.Contains(page.Folders, x => x.Key == "Assets/Materials");
            page.Selected = page.Rows.Single(x => x.Name == "Ocean.mat");
            await Until(() => !page.PreviewLoading);
            Assert.True(page.HasMeta);
            Assert.Equal("cccc1111cccc1111cccc1111cccc1111", page.Guid);
            await page.CopyRelativeCommand.ExecuteAsync(null);
            Assert.Equal(page.Selected.Path, ui.Clipboard);
            shell.DismissCommand.Execute(null);
            Capture(window, "06-assets");
            page.ToggleLayoutCommand.Execute(null);
            await Until(() => !page.Loading && page.Rows.Any(r => r.HasImage));
            page.Selected = page.Rows.Single(x => x.Name == "Water.png");
            await Until(() => !page.PreviewLoading);
            Assert.True(page.HasImage);
            Capture(window, "07-grid");
            page.Filter = "wave";
            await Until(() => !page.Loading);
            Assert.Single(page.Rows);
            Assert.Equal("Wave.cs", page.Selected?.Name);
            await shell.GoFileAsync("Library/cache.txt");
            Assert.Equal("Library/cache.txt", page.Selected?.Path);
            shell.SearchText = "Ocean.mat";
            ui.Result = 1;
            await shell.SearchAsync();
            Assert.Equal("Assets/Materials/Ocean.mat", page.Selected?.Path);
            Assert.Equal("Assets/Materials", page.SelectedFolder?.Key);
            Assert.Contains(window.GetVisualDescendants().OfType<ListBox>(), b => b.IsVisible);
        }
        finally { window.Close(); }
    }
}
