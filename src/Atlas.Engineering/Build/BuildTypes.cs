using System.Text.Json.Serialization;
using Atlas.Core;

namespace Atlas.Engineering;

public enum BuildCategory
{
    Texture, Audio, Video, Model, Animation, Shader, Material, Scene, Script, Plugin,
    Native, StreamingAssets, Shared, Addressables, AssetBundle, Engine, Other, Prefab
}
public enum BuildMetric { Output, Packed, Bundles }
public enum ChangeKind { Added, Removed, Modified, Moved }
public enum BuildScope { FolderOnly, Partial, Detailed, BundleLayout }
public enum Placement { Unknown, Local, Remote }

/// <summary>Files describe physical output. Assets describe contributions inside containers. Never sum the two sets.</summary>
public sealed record BuildPart(string Kind, string Path, long? Bytes = null, string Guid = "",
    string Id = "", string Container = "", string Role = "", string Target = "", string Group = "",
    Placement Location = Placement.Unknown, long? SourceBytes = null, long? ImportedBytes = null,
    long? RawBytes = null, long? DurationMs = null, string Fingerprint = "", int? Variants = null)
{
    internal BuildPart Checked()
    {
        Guard.Text(Kind,24,true);
        Guard.Text(Role,128);
        Guard.Text(Id,250);
        Guard.Text(Group,512);
        Guard.Text(Fingerprint,256);
        Guard.Hex(Guid,32);
        Guard.Bytes(Bytes,SourceBytes,ImportedBytes,RawBytes,DurationMs,Variants);
        if (Kind == "step")
        {
            Guard.Text(Path,512,true);
            Guard.Require(DurationMs.HasValue);
        }
        else
        {
            Guard.Require(Kind is "file" or "asset" or "scene" or "edge" or "bundle" or "member" or "requires" or "usage");
            Guard.Require(Kind is not ("asset" or "file" or "bundle") || Bytes.HasValue);
            Guard.Require(Kind != "scene" || Path?.EndsWith(".unity", StringComparison.OrdinalIgnoreCase) == true);
            Guard.Require(Kind != "member" || !string.IsNullOrEmpty(Container));
            Guard.Require(Kind is not ("edge" or "requires" or "usage") || !string.IsNullOrEmpty(Target));
        }
        return this with
        {
            Guid = Guid == "00000000000000000000000000000000" ? "" : Guid.ToLowerInvariant(),
            Path = Kind == "step" ? Path! : Guard.Path(Path,Kind is "scene" or "edge" or "member" or "usage"),
            Target = Target == "" ? "" : Guard.Path(Target,Kind == "edge"),
            Container = Container == "" ? "" : Guard.Path(Container)
        };
    }

    [JsonIgnore] public BuildCategory Category => BuildClassification.Category(Path,Role,Kind);
}

public sealed record Contribution(string Key, string Path, string Guid, BuildCategory Category, long Bytes,
    long? SourceBytes, long? ImportedBytes, long? RawBytes, string Fingerprint, string[] Containers,
    Placement Location, string Group, string Role, int? Variants = null)
{
    // Only raw and encoded sizes of the same representation support a compression ratio.
    public double? Compression => RawBytes > 0 && Bytes > 0 ? (double)RawBytes / Bytes : null;
}
public sealed record CategoryTotal(BuildCategory Category, long Bytes, int Count, double Share);
public sealed record BuildLimit(string Code, string Path, double Value, double Limit, BuildCategory? Category = null);
public sealed record BuildBudget(long? Output = null, long? File = null, double? GrowthPercent = null, long? Bundle = null,
    Dictionary<BuildCategory,long>? Categories = null)
{
    public void Validate()
    {
        Guard.Bytes(Output,File,Bundle);
        Guard.Require(GrowthPercent == null || GrowthPercent is >= 0 and <= 1_000_000, "budget");
        if (Categories != null) foreach (var pair in Categories)
            Guard.Require(Enum.IsDefined(pair.Key) && pair.Value >= 0,"budget");
    }
}

public static class BuildClassification
{
    public static BuildCategory Category(string path,string role,string kind)
    {
        string p = "/" + path.ToLowerInvariant(), name = RelativePath.Name(p);
        string r = role.ToLowerInvariant();
        if (kind == "bundle") return string.IsNullOrEmpty(role) || r != "addressables" ? BuildCategory.AssetBundle : BuildCategory.Addressables;
        if (p.Contains("/streamingassets/aa/") || p.Contains("/addressables/") || r == "addressables") return BuildCategory.Addressables;
        if (p.Contains("/streamingassets/") || r == "streamingassets") return BuildCategory.StreamingAssets;
        if (p.StartsWith("/__engine/",StringComparison.Ordinal) || p is "/resources/unity_builtin_extra" or "/library/unity default resources" ||
            r is "player" or "playerbinary" or "engine" or "unityextensions" ||
            name is "unityplayer.dll" or "unityplayer.so" or "unityplayer.dylib" or "globalgamemanagers" or "boot.config"
                or "unitycrashhandler64.exe" || name.EndsWith(".wasm")) return BuildCategory.Engine;
        if (r is "managedlibrary" or "managedassembly" or "monoscript" or "script" or "scriptingruntime"
            || p.Contains("/managed/") && name.EndsWith(".dll")) return BuildCategory.Script;
        if (r is "plugin" or "nativeplugin" || p.Contains("/plugins/")) return BuildCategory.Plugin;
        if (r is "library" or "nativelibrary" || name.EndsWith(".dll") || name.EndsWith(".so") || name.EndsWith(".dylib")) return BuildCategory.Native;
        if (r is "assetbundle" || name.EndsWith(".bundle") || name.EndsWith(".unity3d")) return BuildCategory.AssetBundle;
        if (name.StartsWith("sharedassets", StringComparison.Ordinal) || name.StartsWith("resources.",StringComparison.Ordinal)) return BuildCategory.Shared;
        if (r.StartsWith("texture",StringComparison.Ordinal) || r is "cubemap" or "sprite") return BuildCategory.Texture;
        return r switch
        {
            "mesh" or "skinnedmeshrenderer" => BuildCategory.Model, "audioclip" => BuildCategory.Audio,
            "videoclip" => BuildCategory.Video, "material" => BuildCategory.Material, "scene" => BuildCategory.Scene,
            "shader" or "computeshader" => BuildCategory.Shader, "animationclip" => BuildCategory.Animation,
            _ => Enum.TryParse<BuildCategory>(AssetRules.Classify(path).ToString(), out var category) ? category : BuildCategory.Other
        };
    }

    public static string PlatformFromName(string path)
    {
        var p = "/" + path.ToLowerInvariant();
        if (p.EndsWith(".apk") || p.EndsWith(".aab") || p.EndsWith("libunity.so") && p.Contains("/lib/")) return "Android";
        if (p.EndsWith("/unityplayer.dll")) return "Windows";
        if (p.EndsWith("/unityplayer.so") || p.EndsWith(".x86_64")) return "Linux";
        if (p.Contains(".app/contents/")) return "macOS";
        if (p.EndsWith(".ipa") || p.Contains("unity-iphone.xcodeproj/")) return "iOS";
        if (p.Contains(".wasm") || p.EndsWith(".loader.js")) return "Web";
        return "Unknown";
    }
}
