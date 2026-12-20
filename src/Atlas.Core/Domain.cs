namespace Atlas.Core;

public enum AssetKind { Other, Texture, Audio, Video, Model, Scene, Prefab, Material, Shader, Script, Animation, Plugin, Metadata }
public enum Origin { Source, Generated, Temporary, VersionControl }
public enum Severity { Information, Warning, Error }
public enum Confidence { Confirmed, Inferred, Uncertain }
public enum FileOrder { Name, Size, Extension, Modified }
public enum ProjectOrder { Recent, Name, Size, Modified, Version }
public enum Scope { All, Assets, Generated, Source, VersionControl, Temporary }

public sealed record ProjectInfo(string Root, string Version, string Pipeline, bool HasGit, long ModifiedUtc,
    bool HasAssets, bool HasSettings, bool HasManifest)
{
    public string Name => Path.GetFileName(Root);
    public bool Complete => HasAssets && HasSettings && Version.Length > 0 && HasManifest;
}

public sealed record Project(long Id, ProjectInfo Info, bool Favorite = false, string Tags = "", bool Archived = false,
    long LastOpenedUtc = 0, long TotalBytes = 0, long FileCount = 0, long ScannedUtc = 0)
{
    public string Name => Info.Name;
    public string Root => Info.Root;
    public long ModifiedUtc => Info.ModifiedUtc;
}

public sealed record Preferences(string Language = "en", bool Light = false, long ActiveProject = 0,
    string EditorRoot = "", string BackupRoot = "", int LargeFileMiB = 50, int GitLimitMiB = 100,
    bool Grid = false, double Width = 1420, double Height = 900, bool Maximized = false, bool HideMetadata = true,
    string GitExecutable = "", string ConverterExecutable = "", bool IncludeGenerated = false,
    bool CompactSidebar = false, double InspectorWidth = 310)
{
    public Preferences Validated() => this with
    {
        Language = Language == "es" ? "es" : "en",
        Width = double.IsFinite(Width) ? Math.Clamp(Width, 810, 8192) : 1420,
        Height = double.IsFinite(Height) ? Math.Clamp(Height, 440, 4320) : 900,
        InspectorWidth = double.IsFinite(InspectorWidth) ? Math.Clamp(InspectorWidth, 255, 560) : 310,
        LargeFileMiB = Math.Clamp(LargeFileMiB, 1, 1_048_576),
        GitLimitMiB = Math.Clamp(GitLimitMiB, 1, 1_048_576)
    };
}

public sealed record IndexEntry(string Path, long Bytes, long ModifiedUtc, AssetKind Kind, Origin Origin,
    string? Guid = null, string? Hash = null, string? ReadIssue = null)
{
    public string Name => RelativePath.Name(Path);
    public string Folder => RelativePath.Parent(Path);
    public string Extension => System.IO.Path.GetExtension(Path).ToLowerInvariant();
    public bool IsMetadata => Kind == AssetKind.Metadata;
}

public sealed record FileQuery(string Folder = "", bool Recurse = true, string Search = "", AssetKind? Kind = null,
    Scope Scope = Scope.All, FileOrder Sort = FileOrder.Name, bool Descending = false, bool HideMetadata = false,
    int Offset = 0, int Limit = 200, long MinBytes = 0, string? Hash = null);
public sealed record Page<T>(IReadOnlyList<T> Items, long Total, int Offset)
{
    public bool More => Offset + Items.Count < Total;
}
public sealed record Slice(string Key, long Bytes, long Count, string? Path = null);
public sealed record ScanSummary(long Id, long ProjectId, long Utc, long Bytes, long Count, long Generated,
    long Reused, long ElapsedMs, long Issues, IReadOnlyList<Slice> Categories, IReadOnlyList<Slice> Folders);
public sealed record WorkProgress(string Stage, long Done, long? Total = null, string Item = "", long Bytes = 0)
{
    public double? Percent => Total > 0 ? Math.Clamp(Done * 100d / Total.Value, 0, 100) : null;
}
public sealed record ScanIssue(string Path, string Code);
public sealed record Finding(string Code, string Path, Severity Severity, Confidence Confidence, string Detail = "",
    long Bytes = 0, long Recoverable = 0);
public sealed record Link(string Path, string? Target, string? Guid, Confidence Confidence, string Source);
public sealed record Neighborhood(string Path, IReadOnlyList<Link> Dependencies, IReadOnlyList<Link> Referencers,
    int TotalOut, int TotalIn);

public interface IProjectCatalog
{
    Project Register(ProjectInfo info);
    Project? Get(long id);
    IReadOnlyList<Project> Projects(string search = "", ProjectOrder order = ProjectOrder.Recent, bool archived = false, bool favorites = false);
    void Organize(long id, bool favorite, string tags, bool archived);
    void RecordOpen(long id, long utc);
    void Relocate(long id, ProjectInfo info);
}

public interface ISettings
{
    Preferences Load();
    void Save(Preferences preferences);
}

public static class Units
{
    public const long MiB = 1024 * 1024;
    public static string Size(long bytes)
    {
        string[] units = ["B", "KiB", "MiB", "GiB", "TiB", "PiB", "EiB"];
        var amount = (double)bytes;
        var i = 0;
        while (Math.Abs(amount) >= 1024 && i < units.Length - 1) { amount /= 1024; i++; }
        return $"{amount:0.##} {units[i]}";
    }
    public static long Now => DateTime.UtcNow.Ticks;
}
