using System.Runtime.InteropServices;
using Atlas.Infrastructure;
using Avalonia;

namespace Atlas.Desktop;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if(args is ["--verify-installation"])return InstallationCheck.RunAsync().GetAwaiter().GetResult();
        LocalState? state = null;
        try
        {
            state = LocalState.Default();
            App.Home = state;
            using var held = new FileStream(SafeFileSystem.Child(state.Home, "session.lock"),
                FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            AppDomain.CurrentDomain.UnhandledException += (_, evt) =>
            {
                if (evt.ExceptionObject is Exception ex) state.Log("fatal", ex);
            };
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            state?.Log("startup", ex);
            if (OperatingSystem.IsWindows())
                MessageBox(IntPtr.Zero, ex is IOException && (ex.HResult & 0xffff) is 32 or 33
                    ? "Atlas is already running for this workspace."
                    : "Atlas could not start. Check access to local data and the operations log.\n" + ex.GetType().Name,
                    "SYNCOLLAPSE Atlas", 0x10);
            return 1;
        }
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UseWin32().UseSkia().UseHarfBuzz().LogToTrace();

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "MessageBoxW")]
    static extern int MessageBox(IntPtr owner, string message, string caption, uint type);
}
