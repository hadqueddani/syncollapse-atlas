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
            or ".application" or ".msc" or ".scf" or ".inf" or ".chm" or ".jar" or ".appref-ms" or ".dll" or ".sh"
            or ".py" or ".pyw" or ".pyc" or ".cmdline" or ".psm1" or ".psd1" or ".ps1xml" or ".vba" or ".ws" or ".wsh"
            or ".msix" or ".msixbundle" or ".appx" or ".appxbundle" or ".appinstaller" or ".msp" or ".mst" or ".diagcab"
            or ".gadget" or ".settingcontent-ms" or ".library-ms" or ".search-ms" or ".website" or ".xll" or ".sct"
            or ".rb" or ".pl" or ".bash" or ".command" or ".desktop" or ".action" or ".scpt" or ".workflow" or ".run")
            throw new InvalidOperationException("Executable files must be opened manually from Explorer.");
        Process.Start(new ProcessStartInfo(file) { UseShellExecute = true, Verb = "open" })?.Dispose();
    }
}
