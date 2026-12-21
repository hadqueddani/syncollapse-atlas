using System.Numerics;
using System.Text.Json.Serialization;
using static Atlas.Optimizer.Geometry.MeshLimits;

namespace Atlas.Optimizer.Geometry;

public enum GeometryPreset
{
    PreserveQuality, Balanced, Mobile, LowPoly, BackgroundObjects, EnvironmentProps, LodGeneration,
    GeometryCleanup, MaximumReduction, Custom
}

public enum GeometryFormat { Glb, Gltf, Obj }
public enum IndexChoice { Automatic, UInt16, UInt32 }

/// <param name="KeepPercent">Fraction of the original triangle count to keep, in percent.</param>
/// <param name="Transition">Lower screen-relative height for this LOD, from 0 to 1.</param>
/// <param name="Distance">Optional review distance in model-space units. Not used as a Unity transition.</param>
public sealed record LodStep(double KeepPercent, float Transition, float Error, float Distance);

/// <summary>Part = -1 applies the sphere to the entire model. Radius = 0 protects a whole submesh.</summary>
public sealed record ProtectedRegion(int Part, float X = 0, float Y = 0, float Z = 0, float Radius = 0)
{
    [JsonIgnore] public Vector3 Center => new(X,Y,Z);
}

public sealed record MeshRecipe
{
    public GeometryPreset Preset { get; init; } = GeometryPreset.Balanced;
    public double Reduction { get; init; } = 45;
    public int TargetTriangles { get; init; }
    public float Error { get; init; } = .02f;
    public bool Borders { get; init; } = true;
    public bool Silhouette { get; init; } = true;
    public bool UvSeams { get; init; } = true;
    public bool Normals { get; init; } = true;
    public bool Materials { get; init; } = true;
    public bool Attributes { get; init; } = true;
    public bool Deduplicate { get; init; } = true;
    public bool TrimDegenerate { get; init; }
    public bool RebuildNormals { get; init; }
    public bool Cache { get; init; } = true;
    public bool Fetch { get; init; } = true;
    public bool Overdraw { get; init; }
    public bool Quantize { get; init; }
    public bool Compress { get; init; }
    public IndexChoice Indices { get; init; }
    public GeometryFormat Format { get; init; }
    public bool GenerateLods { get; init; }
    public bool UnityGroup { get; init; }
    public LodStep[] Levels { get; init; } =
    [
        new(100, .60f, 0, 1), new(65, .30f, .012f, 2), new(35, .15f, .035f, 4), new(15, .02f, .075f, 8)
    ];
    public ProtectedRegion[] Regions { get; init; } = [];

    public static MeshRecipe For(GeometryPreset kind)
    {
        var basic = new MeshRecipe { Preset = kind };
        return kind switch
        {
            GeometryPreset.PreserveQuality => basic with { Reduction = 15, Error = .004f },
            GeometryPreset.Mobile => basic with { Reduction = 65, Error = .04f, Overdraw = true, Quantize = true },
            GeometryPreset.LowPoly => basic with { Reduction = 78, Error = .09f, Borders = false, Normals = false },
            GeometryPreset.BackgroundObjects => basic with { Reduction = 85, Error = .125f, Borders = false, Silhouette = false,
                Normals = false, Overdraw = true, Quantize = true },
            GeometryPreset.EnvironmentProps => basic with { Reduction = 55, Error = .025f, Overdraw = true },
            GeometryPreset.LodGeneration => basic with { GenerateLods = true, Overdraw = true },
            GeometryPreset.GeometryCleanup => basic with { Reduction = 0, Error = 0, TrimDegenerate = true },
            GeometryPreset.MaximumReduction => basic with { Reduction = 95, Error = .3f, Borders = false, Silhouette = false,
                Normals = false, UvSeams = false, Attributes = false, Quantize = true, Overdraw = true },
            _ => basic
        };
    }

    public void Validate(int? partCount = null)
    {
        const string invalid = "mesh-settings";
        Require(Enum.IsDefined(Preset) && Enum.IsDefined(Indices) && Enum.IsDefined(Format) &&
            Reduction is >= 0 and <= 100 && TargetTriangles is >= 0 and <= MaxTriangles &&
            Error is >= 0 and <= 1 && Regions is { Length: <= 64 } && Levels is { Length: >= 2 and <= 8 }, invalid);
        Require(Format != GeometryFormat.Obj || (!Quantize && !Compress && Indices == IndexChoice.Automatic), "mesh-obj");
        foreach (var zone in Regions)
            Require(zone != null && zone.Part >= -1 && zone.Part < (partCount ?? MaxParts) &&
                zone.Radius is >= 0 and <= 1e12f && (zone.Part >= 0 || zone.Radius > 0) &&
                float.IsFinite(zone.Center.LengthSquared()), invalid);
        // Inactive tables are still bound by the desktop editor. Reject non-finite values on read.
        foreach (var level in Levels)
            Require(level != null && level.KeepPercent is >= 0 and <= 100 && level.Transition is >= 0 and <= 1 &&
                level.Error is >= 0 and <= 1 && level.Distance is >= 0 and <= 1e12f, "mesh-levels");
        if (!GenerateLods) return;
        float threshold = 1.01f, distance = -1;
        double keep = 101;
        for (int i = 0; i < Levels.Length; i++)
        {
            var level = Levels[i];
            if (level == null || !(level.KeepPercent > 0 && level.KeepPercent < keep && level.KeepPercent <= 100
                && (i > 0 || level.KeepPercent == 100) && level.Transition is >= 0 and <= 1 && level.Transition < threshold
                && level.Error is >= 0 and <= 1 && level.Distance > distance && level.Distance <= 1e12f))
                throw new MediaException("mesh-levels");
            threshold = level.Transition;
            keep = level.KeepPercent;
            distance = level.Distance;
        }
    }

    public int SelectLod(float screenRelativeHeight, float bias = 1)
    {
        if (!GenerateLods) return 0;
        for (int i = 0; i < Levels.Length; i++)
            if (screenRelativeHeight * bias >= Levels[i].Transition) return i;
        return -1;
    }

    public int Target(int triangles, int level = -1)
    {
        if (level < 0 && TargetTriangles > 0) return Math.Min(TargetTriangles, triangles);
        var keep = level >= 0 ? Levels[level].KeepPercent : 100 - Reduction;
        return Math.Clamp((int)Math.Round(triangles * keep / 100d, MidpointRounding.AwayFromZero), 1, triangles);
    }
}
