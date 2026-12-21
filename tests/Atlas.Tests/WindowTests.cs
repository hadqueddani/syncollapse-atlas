using Atlas.Desktop;
using Atlas.Infrastructure;
using Atlas.Unity;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;

[assembly: AvaloniaTestApplication(typeof(Atlas.Tests.AtlasTestApp))]

namespace Atlas.Tests;

public static class AtlasTestApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UseSkia().UseHarfBuzz()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

public sealed class TestInteraction : IInteraction
{
    public string? FolderResult { get; set; }
    public string? FileResult { get; set; }
    public string[]? FilesResult { get; set; }
    public Task<string[]> Files(string title,string[] patterns) =>
        Task.FromResult(FilesResult??(FileResult is string one?[one]:Array.Empty<string>()));
    public bool Accept { get; set; }
    public Queue<bool> ConfirmationAnswers {get;}=new();
    public string? Answer { get; set; }
    public int? Result { get; set; }
    public string? Clipboard { get; private set; }
    public IReadOnlyList<string>? LastRows { get; private set; }
    public Task<string?> Folder(string title, string? hint = null) => Task.FromResult(FolderResult);
    public Task<string?> File(string title, string[] patterns) => Task.FromResult(FileResult);
    public Task Copy(string value) { Clipboard = value; return Task.CompletedTask; }
    public Task<bool> Confirm(string title, string explanation, string action, IReadOnlyList<string>? rows = null)
    { LastRows = rows; return Task.FromResult(ConfirmationAnswers.TryDequeue(out bool answer)?answer:Accept); }
    public Task<string?> Prompt(string title, string explanation, string initial, string action, bool allowEmpty = false)
        => Task.FromResult(Answer);
    public IReadOnlyList<string> LastChoices {get;private set;}=[];
    public Task<int?> Choose(string title, IReadOnlyList<string> items, string initial = "")
    {
        LastChoices=items;
        return Task.FromResult(Result);
    }
    public void ApplyTheme(bool light) => Application.Current!.RequestedThemeVariant = light ? ThemeVariant.Light : ThemeVariant.Dark;
}

public sealed partial class WindowTests
{
    internal static void Capture(Window window, string key)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        Assert.True(frame.PixelSize.Width >= 810);
        if (Environment.GetEnvironmentVariable("ATLAS_CAPTURE") is string folder)
        {
            Directory.CreateDirectory(folder);
            frame.Save(Path.Combine(folder, key + ".png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        }
    }

    [AvaloniaFact]
    public async Task ImportNavigateChangeLanguageAndRestart()
    {
        using var fx = new Fixture().Unity();
        var ui = new TestInteraction { FolderResult = fx.Project };
        var state = new LocalState(fx.State);
        using var services = App.BuildServices(state, ui);
        var shell = services.GetRequiredService<ShellModel>();
        var window = new MainWindow();
        window.Connect(shell);
        window.Show();
        try
        {
            await shell.InitializeAsync();
            Assert.True(shell.NoProject);
            Capture(window, "01-first-run");
            await shell.AddProjectAsync();
            Assert.True(shell.HasProject, shell.Notice);
            Assert.Equal(fx.Project, shell.Active!.Root);
            await shell.CopyPathAsync();
            Assert.Equal(fx.Project, ui.Clipboard);
            await shell.NavigateAsync(Area.Projects);
            var catalog = shell.Section<ProjectsModel>();
            Assert.Single(catalog.Rows);
            Assert.NotNull(catalog.Selected);
            Capture(window, "02-catalog");
            await catalog.FavoriteCommand.ExecuteAsync(null);
            Assert.True(shell.Active.Favorite);
            await catalog.ArchiveCommand.ExecuteAsync(null);
            Assert.True(shell.HasProject);
            Assert.False(shell.Busy);
            await shell.NavigateAsync(Area.Settings);
            var settings = shell.Section<SettingsModel>();
            settings.Language = 1;
            settings.Light = true;
            await settings.SaveCommand.ExecuteAsync(null);
            Assert.True(shell.L.Spanish, shell.Notice);
            Assert.Equal(ThemeVariant.Light, Application.Current!.RequestedThemeVariant);
            window.Width = 990;
            window.Height = 710;
            Capture(window, "03-settings");
            Assert.Equal(shell.Active, window.FindControl<ComboBox>("ProjectPicker")!.SelectedItem);
            Assert.Equal(shell.Current, window.FindControl<ListBox>("ModuleList")!.SelectedItem);
            Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Ajustes");
            await shell.NavigateAsync(Area.Overview);
            Capture(window, "04-overview-small");
        }
        finally { window.Close(); }
        using var restarted = App.BuildServices(state, ui);
        var next = restarted.GetRequiredService<ShellModel>();
        Assert.Equal("es", next.Options.Language);
        Assert.True(next.Options.Light);
        Assert.Equal(fx.Project, next.Active?.Root);
    }
}
