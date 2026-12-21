namespace Atlas.Core;

public static class AssetRules
{
    public static AssetKind Classify(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".png" or ".jpeg" or ".jpg" or ".tga" or ".exr" or ".hdr" or ".psd" or ".tif" or ".tiff" or ".bmp" or ".gif" or ".webp" or ".dds" or ".svg" or ".ktx" => AssetKind.Texture,
        ".wav" or ".aiff" or ".aif" or ".mp3" or ".ogg" or ".flac" or ".m4a" or ".mod" or ".xm" or ".it" => AssetKind.Audio,
        ".mp4" or ".mov" or ".avi" or ".m4v" or ".webm" or ".mpg" or ".mkv" or ".ogv" => AssetKind.Video,
        ".fbx" or ".obj" or ".blend" or ".dae" or ".3ds" or ".gltf" or ".glb" or ".stl" or ".ply" or ".ma" or ".mb" => AssetKind.Model,
        ".unity" => AssetKind.Scene,
        ".prefab" => AssetKind.Prefab,
        ".mat" or ".physicmaterial" or ".physicsmaterial2d" => AssetKind.Material,
        ".shader" or ".shadergraph" or ".shadersubgraph" or ".hlsl" or ".cginc" or ".compute" or ".glsl" or ".raytrace" => AssetKind.Shader,
        ".cs" or ".js" or ".boo" or ".asmdef" or ".asmref" or ".rsp" => AssetKind.Script,
        ".anim" or ".controller" or ".overridecontroller" or ".mask" or ".playable" => AssetKind.Animation,
        ".dll" or ".so" or ".dylib" or ".a" or ".aar" or ".jar" or ".bundle" or ".lib" or ".jslib" => AssetKind.Plugin,
        ".meta" => AssetKind.Metadata,
        _ => AssetKind.Other
    };

    public static Origin OriginOf(string path)
    {
        int slash = path.IndexOf('/');
        if (slash < 0) return path.Equals(".git", StringComparison.OrdinalIgnoreCase) ? Origin.VersionControl : Origin.Source;
        return path[..slash].ToLowerInvariant() switch
        {
            "library" or "obj" or "logs" => Origin.Generated,
            "temp" => Origin.Temporary,
            ".git" => Origin.VersionControl,
            _ => Origin.Source
        };
    }

    public static bool Cache(string path) => OriginOf(path) is Origin.Generated or Origin.Temporary;
    public static bool IsAsset(string path) => path.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase);
    public static bool CanSerialize(string path) => Path.GetExtension(path).ToLowerInvariant() is
        ".unity" or ".prefab" or ".asset" or ".mat" or ".anim" or ".controller" or ".overridecontroller" or
        ".playable" or ".physicmaterial" or ".physicsmaterial2d" or ".preset" or ".mask" or ".spriteatlas" or
        ".rendertexture" or ".lighting" or ".guiskin" or ".cubemap" or ".terrainlayer" or ".mixer" or ".fontsettings";
    public static bool ExpectsMeta(string path) => IsAsset(path) && Classify(path) != AssetKind.Metadata &&
        !path.Split('/').Any(s => s.StartsWith('.') || s.EndsWith('~') || s.Equals("cvs", StringComparison.OrdinalIgnoreCase))
        && !path.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase);
    public static bool IsGuid(string? id) => id is { Length: 32 } && id.All(char.IsAsciiHexDigit);
    public static bool IsBuiltIn(string id) => id is "00000000000000000000000000000000" or "0000000000000000f000000000000000" or "0000000000000000e000000000000000";
}
