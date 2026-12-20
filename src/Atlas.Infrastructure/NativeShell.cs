using System.Diagnostics;
using Atlas.Core;

namespace Atlas.Infrastructure;

public sealed class NativeShell
{
    public void ShowFolder(string path)
    {
        path = SafeFileSystem.Root(path);
        if (OperatingSystem.IsWindows())
        {
            var start = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"))
                { UseShellExecute = false };
            start.ArgumentList.Add(path);
            Process.Start(start)?.Dispose();
        }
        else Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
    }

    public void Reveal(string root, string key)
    {
        var file = SafeFileSystem.Child(SafeFileSystem.Root(root), key);
        if (!File.Exists(file)) throw new FileNotFoundException();
        if (!OperatingSystem.IsWindows()) { ShowFolder(Path.GetDirectoryName(file)!); return; }
        // Explorer's /select syntax requires a comma, followed by a quoted path. A legal key cannot contain quotes.
        var start = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"))
            { UseShellExecute = false, Arguments = "/select,\"" + file + "\"" };
        Process.Start(start)?.Dispose();
    }

    public void OpenDocument(string root, string key)
    {
        var file = SafeFileSystem.Child(SafeFileSystem.Root(root), key);
        if (!File.Exists(file)) throw new FileNotFoundException();
        string suffix = Path.GetExtension(file).ToLowerInvariant();
        if (suffix is ".exe" or ".com" or ".bat" or ".cmd" or ".lnk" or ".url" or ".pif" or ".scr" or ".msi"
            or ".ps1" or ".hta" or ".vbs" or ".wsf" or ".reg" or ".js" or ".jse" or ".vbe" or ".cpl"
            or ".application" or ".msc" or ".scf" or ".inf" or ".chm" or ".jar" or ".appref-ms" or ".dll" or ".sh")
            throw new InvalidOperationException("Executable files must be opened manually from Explorer.");
        Process.Start(new ProcessStartInfo(file) { UseShellExecute = true, Verb = "open" })?.Dispose();
    }
}
