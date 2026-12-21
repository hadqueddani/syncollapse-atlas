using System.Text.Json.Serialization;
using Atlas.Core;
using static Atlas.Optimizer.Geometry.MeshLimits;

namespace Atlas.Optimizer.Geometry;

public sealed record MeshSettings(MeshRecipe Recipe, bool KeepFolders = true, string Destination = "", int History = 500,
    MeshMode Mode = MeshMode.Shaded, MeshBackdrop Background = MeshBackdrop.Theme, bool Grid = true,
    bool Axes = true, bool Textures = true, bool Orthographic = false, float Light = 1, float Spacing = 0)
{
    public void Validate()
    {
        if (Recipe == null || Recipe.Regions is not {Length:0} || Destination == null || Destination.Length > 32000 ||
            !Enum.IsDefined(Mode) || !Enum.IsDefined(Background) || History is < 20 or > 10000 ||
            Light is not (>= .15f and <= 3) || Spacing is not (>= 0 and <= 1e12f))
            throw new MediaException("mesh-settings");
        Recipe.Validate();
    }
}

public sealed record MeshProfile(string Name, MeshRecipe Recipe)
{
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Name) || Name.Length > 64 || Name.Any(char.IsControl) ||
            Name != Name.Trim() || Recipe?.Regions is not {Length:0}) throw new MediaException("invalid-preset");
        Recipe.Validate();
    }
}

public sealed record MeshInput(string Path, string Relative, MeshFile[] Files, int Triangles, int Vertices,
    int Parts, MeshChannels Channels, MeshFeatures Features, string? Blocked, bool MissingTextures)
{
    [JsonIgnore] public long Bytes => Files.Sum(x => x.Bytes);
    public static MeshInput From(MeshAsset asset, string? relative = null) =>
        new(asset.Path, relative ?? System.IO.Path.GetFileName(asset.Path), asset.Sources, asset.TriangleCount, asset.VertexCount,
            asset.Parts.Length, asset.Channels, asset.Features, asset.ReadOnlyReason,
            asset.MissingTextures || asset.Features.MissingLibraries > 0);

    internal void Validate()
    {
        if (string.IsNullOrWhiteSpace(Path) || !System.IO.Path.IsPathFullyQualified(Path) || !GeometryEngine.CanRead(Path) ||
            Files is not {Length: >0 and <= MaxTextures+128} || Features == null ||
            (uint)Channels >= 128 || !RelativePath.Comparer.Equals(RelativePath.Name(RelativePath.Validate(Relative)),System.IO.Path.GetFileName(Path)))
            throw new MediaException("bad-data");
        Count(Triangles,MaxTriangles,1);
        Count(Vertices,MaxVertices,1);
        Count(Parts,MaxParts,1);
        foreach (var file in Files)
        {
            if (file?.Hash is not {Length:64} || file.Bytes < 0) throw new MediaException("bad-data");
            RelativePath.Validate(file.Relative);
        }
        Require(RelativePath.Comparer.Equals(Files[0].Relative,System.IO.Path.GetFileName(Path)), "bad-data");
    }
}

public sealed record MeshJob(string Id, MeshInput Source, MeshRecipe Options, long Created, long Updated,
    int Priority = 0, MediaStatus Status = MediaStatus.Ready, string? Error = null, string? Destination = null,
    string? Batch = null, MeshExport? Output = null)
{
    [JsonInclude] internal MeshPending? Pending { get; init; }
    [JsonIgnore] public bool Verified => Status == MediaStatus.Complete && Output != null;

    public static MeshJob New(MeshInput input, MeshRecipe recipe, int priority = 0) =>
        new(Guid.NewGuid().ToString("N"), input, recipe, Units.Now, Units.Now, priority);

    internal void Validate()
    {
        if (!Guid.TryParseExact(Id,"N",out _) || !Enum.IsDefined(Status) || Source == null || Options == null ||
            Priority is < -100 or > 100 || Pending != null && (Pending.Id != Id || Pending.Destination != Destination ||
            Pending.Members is not { Length: <= 33000 } || Pending.Members.Any(x=>x == null || string.IsNullOrEmpty(x.Identity))) ||
            Status == MediaStatus.Complete && Output == null) throw new MediaException("bad-data");
        Source.Validate();
        Options.Validate(Source.Parts);
        if (Output != null)
        {
            Require(Output.Directory == Destination && !string.IsNullOrEmpty(Destination) && Output.Levels is {Length: >= 1 and <= 8} &&
                Output.Files is {Length: > 0 and <= 33000}, "bad-data");
            foreach (var file in Output.Files)
            {
                if (file?.Sha256 is not {Length:64} || file.Bytes < 0) throw new MediaException("bad-data");
                RelativePath.ValidateName(file.Name);
            }
            foreach (var level in Output.Levels)
            {
                if (level == null || !GeometryEngine.CanRead(level.Name)) throw new MediaException("bad-data");
                RelativePath.ValidateName(level.Name);
            }
        }
    }
}

public sealed record MeshImport(MeshJob[] Added, ImportProblem[] Problems, int Skipped);

public sealed class MeshPlan
{
    public string Batch { get; } = Guid.NewGuid().ToString("N");
    public IReadOnlyList<MeshJob> Jobs { get; }
    public string Root { get; }
    readonly string[] fingerprints;
    int used;
    internal MeshPlan(string root, MeshJob[] jobs)
    {
        Root = root;
        fingerprints = jobs.Select(MediaJson.Pack).ToArray();
        Jobs = Array.AsReadOnly(jobs);
    }
    internal void Claim(Dictionary<string,MeshJob> stored)
    {
        if (Interlocked.Exchange(ref used,1) != 0) throw new MediaException("expired");
        for (int i = 0; i < Jobs.Count; i++)
        {
            var job = Jobs[i];
            if (!stored.TryGetValue(job.Id,out var original) || MediaJson.Pack(job) != fingerprints[i] ||
                MediaJson.Pack(original with { Destination = job.Destination }) != fingerprints[i]) throw new MediaException("expired");
        }
    }
}

public sealed record MeshEvent(string Id,int Percent,string Stage,int Level = -1,MeshJob? Job = null);
