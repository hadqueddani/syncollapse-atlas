using Atlas.Infrastructure;
using Atlas.Storage;
using Atlas.Unity;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.Desktop;

public sealed partial class App : Application
{
    public static LocalState? Home { get; set; }

    public static ServiceProvider BuildServices(LocalState state, IInteraction ui)
    {
        var services = new ServiceCollection()
            .AddSingleton(state)
            .AddSingleton(ui)
            .AddSingleton<NativeShell>()
            .AddSingleton<AtlasDatabase>()
            .AddSingleton<Core.IOperations>(s => s.GetRequiredService<AtlasDatabase>())
            .AddSingleton<Core.ISettings>(s => s.GetRequiredService<AtlasDatabase>())
            .AddSingleton<Core.IProjectCatalog>(s => s.GetRequiredService<AtlasDatabase>())
            .AddSingleton<ProjectProbe>()
            .AddSingleton<EditorLocator>()
            .AddSingleton<ProjectManager>()
            .AddSingleton<ShellModel>();
        ConfigureServices(services);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }
    static partial void ConfigureServices(IServiceCollection services);

    public override void Initialize() => AvaloniaXamlLoader.Load(this);
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var interaction = new Interaction();
            var services = BuildServices(Home ?? LocalState.Default(), interaction);
            var model = services.GetRequiredService<ShellModel>();
            var window = new MainWindow();
            interaction.Owner = window;
            window.Connect(model);
            desktop.MainWindow = window;
            desktop.Exit += (_, _) => services.Dispose();
        }
        base.OnFrameworkInitializationCompleted();
    }
}
