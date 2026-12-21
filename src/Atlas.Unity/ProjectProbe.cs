using System.Text.Json;
using System.Text.RegularExpressions;
using Atlas.Core;
using Atlas.Infrastructure;

namespace Atlas.Unity;

public sealed partial class ProjectProbe
{
    [GeneratedRegex(@"(?m)^m_EditorVersion:[ \t]*(\d+\.\d+\.\d+[abcfpx]\d+(?:c\d+)?)[ \t]*\r?$", RegexOptions.CultureInvariant)]
    private static partial Regex VersionLine();
    [GeneratedRegex(@"(?m)^\s*m_(?:CustomRenderPipeline|RenderPipelineAsset):\s*\{fileID:\s*(-?\d+)", RegexOptions.CultureInvariant)]
    private static partial Regex PipelineLine();

    public ProjectInfo Inspect(string path)
    {
        string root = SafeFileSystem.Root(path);
        bool assets = Directory.Exists(SafeFileSystem.Child(root, "Assets"));
        bool settings = Directory.Exists(SafeFileSystem.Child(root, "ProjectSettings"));
        var manifest = SafeFileSystem.Child(root, "Packages/manifest.json");
        var versionPath = SafeFileSystem.Child(root, "ProjectSettings/ProjectVersion.txt");
        bool hasManifest = File.Exists(manifest);
        bool hasVersion = File.Exists(versionPath);
        if (!hasVersion && !(assets && (settings || hasManifest)))
            throw new InvalidDataException("No Unity project markers found.");
        string version = EditorVersion(TryText(versionPath, 4096));
        string pipeline = InferPipeline(root, manifest);
        long modified = new[] { root, versionPath, manifest, Path.Combine(root, "Assets"), Path.Combine(root, "ProjectSettings") }
            .Max(p => File.GetLastWriteTimeUtc(p).Ticks);
        return new(root, version, pipeline, RepositoryRoot(root) != null, modified, assets, settings, hasManifest);
    }

    public static string? RepositoryRoot(string root)
    {
        for (var cursor = new DirectoryInfo(root); cursor != null; cursor = cursor.Parent)
        {
            var marker = Path.Combine(cursor.FullName, ".git");
            if (Directory.Exists(marker) || File.Exists(marker)) return cursor.FullName;
        }
        return null;
    }

    static string TryText(string path, int limit)
    {
        if (!File.Exists(path)) return "";
        try { return Streams.Text(path, limit); }
        catch (Exception ex) when (SafeFileSystem.Recoverable(ex)) { return ""; }
    }

    public static string EditorVersion(string settings)=>VersionLine().Match(settings).Groups[1].Value;
    public static string PipelineId(string graphics)=>PipelineLine().Match(graphics).Groups[1].Value;
    static string InferPipeline(string root,string manifest)=>DescribePipeline(
        PipelineId(TryText(SafeFileSystem.Child(root,"ProjectSettings/GraphicsSettings.asset"),256*1024)),
        PipelinePackages(TryText(manifest,1024*1024)));

    public static int PipelinePackages(string manifest)
    {
        bool urp = false, hdrp = false;
        try
        {
            using var json = JsonDocument.Parse(manifest);
            if (json.RootElement.ValueKind == JsonValueKind.Object &&
                json.RootElement.TryGetProperty("dependencies", out var deps) && deps.ValueKind == JsonValueKind.Object)
            {
                urp = deps.TryGetProperty("com.unity.render-pipelines.universal", out _);
                hdrp = deps.TryGetProperty("com.unity.render-pipelines.high-definition", out _);
            }
        }
        catch (JsonException) { }
        return (urp?1:0)|(hdrp?2:0);
    }

    public static string DescribePipeline(string pipelineId,int packages)
    {
        if(pipelineId=="0")return "Built-in (default)";
        if(packages is 1 or 2)return (packages==1?"URP":"HDRP")+(pipelineId!=""?" (inferred)":" (package)");
        return pipelineId!=""?"SRP":"Unknown";
    }

    static bool SkipDiscovery(string directory)
    {
        // Name-only sentinel, never parsed. This also keeps build/test workspaces out of a parent scan.
        if (File.Exists(Path.Combine(directory, ".atlasignore"))) return true;
        var name = Path.GetFileName(directory);
        if (!name.EndsWith(".partial", StringComparison.OrdinalIgnoreCase)) return false;
        string stem = name[..^8];
        foreach (string prefix in new[] { ".atlas-copy-", "Atlas-Restore-" })
            if (stem.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                Guid.TryParseExact(stem.AsSpan(prefix.Length), "N", out _)) return true;
        return false;
    }

    public IReadOnlyList<ProjectInfo> Discover(string folder, CancellationToken ct, IProgress<WorkProgress>? progress = null,
        Action<ScanIssue>? skipped = null)
    {
        var root = SafeFileSystem.Root(folder);
        var results = new List<ProjectInfo>();
        var pending = new Stack<string>();
        var gate = new ProgressGate(progress);
        pending.Push(root);
        int inspected = 0;
        while (pending.TryPop(out var current))
        {
            ct.ThrowIfCancellationRequested();
            gate.Report("discover", ++inspected, item: Path.GetFileName(current));
            try
            {
                if (current != root) SafeFileSystem.Child(root, Path.GetRelativePath(root, current));
                if (SkipDiscovery(current)) continue;
                if (File.Exists(Path.Combine(current, "ProjectSettings", "ProjectVersion.txt")) ||
                    Directory.Exists(Path.Combine(current, "Assets")) &&
                    (Directory.Exists(Path.Combine(current, "ProjectSettings")) || File.Exists(Path.Combine(current, "Packages", "manifest.json"))))
                {
                    results.Add(Inspect(current));
                    continue;
                }
                foreach (var sub in new DirectoryInfo(current).EnumerateDirectories())
                {
                    ct.ThrowIfCancellationRequested();
                    if ((sub.Attributes & FileAttributes.ReparsePoint) != 0)
                    {
                        skipped?.Invoke(new(Path.GetRelativePath(root, sub.FullName), "link"));
                        continue;
                    }
                    if (sub.Name.ToLowerInvariant() is ".git" or ".vs" or ".idea" or "node_modules") continue;
                    pending.Push(sub.FullName);
                }
            }
            catch (Exception ex) when (SafeFileSystem.Recoverable(ex))
            {
                skipped?.Invoke(new(Path.GetRelativePath(root, current), "access"));
            }
        }
        gate.Report("discover", inspected, inspected, force: true);
        return results.OrderBy(x => x.Name).ToList();
    }
}
