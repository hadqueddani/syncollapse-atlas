using System.Diagnostics;
using System.Text.Json;
using Atlas.Core;
using Atlas.Infrastructure;

namespace Atlas.Unity;

public sealed class EditorLocator
{
    public string? Locate(string exactVersion, string? custom = null)
    {
        if (string.IsNullOrWhiteSpace(exactVersion) || exactVersion.Length > 50 ||
            !exactVersion.All(c => char.IsAsciiLetterOrDigit(c) || c == '.')) return null;
        foreach (var path in Roots(custom).Distinct(RelativePath.Comparer))
        {
            foreach (var candidate in new[] { Path.Combine(path, exactVersion, "Editor", "Unity.exe"),
                Path.Combine(path, "Editor", "Unity.exe"), Path.Combine(path, "Unity.exe") })
            {
                try
                {
                    if (!File.Exists(candidate)) continue;
                    var local = SafeFileSystem.ExistingFile(candidate);
                    var file = FileVersionInfo.GetVersionInfo(local);
                    var actual = file.ProductVersion?.Split('_', ' ')[0];
                    if (file.ProductName == "Unity" && actual == exactVersion) return local;
                }
                catch (Exception ex) when (SafeFileSystem.Recoverable(ex)) { }
            }
        }
        return null;
    }

    static IEnumerable<string> Roots(string? custom)
    {
        if (!string.IsNullOrWhiteSpace(custom) && Path.IsPathFullyQualified(custom)) yield return custom;
        string? hubRoot = null;
        try
        {
            var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "UnityHub", "secondaryInstallPath.json");
            if (File.Exists(file)) hubRoot = JsonSerializer.Deserialize<string>(Streams.Text(file, 4096, true));
        }
        catch (Exception ex) when (SafeFileSystem.Recoverable(ex) || ex is JsonException) { }
        if (!string.IsNullOrWhiteSpace(hubRoot) && Path.IsPathFullyQualified(hubRoot)) yield return hubRoot;
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Unity", "Hub", "Editor");
    }

    public ProcessStartInfo Prepare(ProjectInfo info, string? custom = null)
    {
        if (!info.HasAssets || !info.HasSettings || info.Version.Length == 0)
            throw new InvalidOperationException("The project is incomplete.");
        var exe = Locate(info.Version, custom) ?? throw new FileNotFoundException("Matching Unity Editor not found.");
        var args = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)! };
        args.ArgumentList.Add("-projectPath");
        args.ArgumentList.Add(SafeFileSystem.Root(info.Root));
        return args;
    }
}
