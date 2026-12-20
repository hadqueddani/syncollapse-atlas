using System.Text.Json;
using Atlas.Core;
using Atlas.Infrastructure;

namespace Atlas.Unity;

public static class PackageInspection
{
    const string Manifest = "Packages/manifest.json";
    const string Lockfile = "Packages/packages-lock.json";

    public static IReadOnlyList<Finding> Check(string root)
    {
        var findings = new List<Finding>();
        var manifest = Read(root, Manifest, findings, true);
        var locked = Read(root, Lockfile, findings, false);
        if (manifest == null) return findings;
        foreach (var item in manifest)
        {
            if (item.Value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(item.Value.GetString()))
            {
                findings.Add(new("packageInvalid", Manifest, Severity.Error, Confidence.Confirmed, Name(item.Key)));
                continue;
            }
            var version = item.Value.GetString()!;
            if (version.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            {
                // Do not follow local references to paths outside the project.
                string local = version[5..].Replace('\\','/');
                if (local.StartsWith("../", StringComparison.Ordinal)) local = local[3..];
                else local = "Packages/" + local;
                try
                {
                    var path = SafeFileSystem.Child(root, local);
                    if (!Directory.Exists(path) && !File.Exists(path))
                        findings.Add(new("localPackage", Manifest, Severity.Warning, Confidence.Inferred, Name(item.Key)));
                }
                catch (Exception ex) when (SafeFileSystem.Recoverable(ex))
                { findings.Add(new("externalPackage",Manifest,Severity.Information,Confidence.Uncertain,Name(item.Key))); }
                continue;
            }
            if (locked == null) continue;
            if (!locked.TryGetValue(item.Key, out var resolved))
            {
                findings.Add(new("missingPackage", Lockfile, Severity.Warning, Confidence.Inferred, Name(item.Key)));
                continue;
            }
            if (resolved.ValueKind != JsonValueKind.Object || !resolved.TryGetProperty("version",out var value) ||
                value.ValueKind != JsonValueKind.String)
            {
                findings.Add(new("packageInvalid", Lockfile, Severity.Warning, Confidence.Confirmed, Name(item.Key)));
                continue;
            }
            if (Version.TryParse(version, out _) && Version.TryParse(value.GetString(), out _) && version != value.GetString())
                findings.Add(new("packageMismatch", Lockfile, Severity.Warning, Confidence.Confirmed, Name(item.Key)));
        }
        return findings;
    }

    static string Name(string key) => key.Length <= 180 && key.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-') ? key : "(package)";

    static Dictionary<string, JsonElement>? Read(string root, string key, List<Finding> issues, bool required)
    {
        try
        {
            var file = SafeFileSystem.Child(root, key);
            if (!File.Exists(file))
            {
                if (required) issues.Add(new("manifest", key, Severity.Error, Confidence.Confirmed));
                return null;
            }
            using var json = JsonDocument.Parse(Streams.Text(file, 4 * 1024 * 1024, true));
            if (json.RootElement.ValueKind != JsonValueKind.Object ||
                !json.RootElement.TryGetProperty("dependencies", out var deps) || deps.ValueKind != JsonValueKind.Object)
                throw new JsonException();
            var result = new Dictionary<string, JsonElement>();
            foreach (var item in deps.EnumerateObject())
            {
                if (!result.TryAdd(item.Name, item.Value.Clone()))
                    issues.Add(new("packageInvalid", key, Severity.Warning, Confidence.Confirmed, Name(item.Name)));
            }
            return result;
        }
        catch (JsonException) { issues.Add(new("packageJson", key, Severity.Error, Confidence.Confirmed)); }
        catch (Exception ex) when (SafeFileSystem.Recoverable(ex)) { issues.Add(new("unreadable", key, Severity.Warning, Confidence.Confirmed)); }
        return null;
    }
}
