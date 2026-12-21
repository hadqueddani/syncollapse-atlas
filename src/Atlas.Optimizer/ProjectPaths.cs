using Atlas.Core;
using Atlas.Infrastructure;

namespace Atlas.Optimizer;

public static class ProjectPaths
{
    internal static bool Reserved(string path,LocalState state)=>Reserved(path,state.Home);
    public static bool Reserved(string path,string stateHome)
    {
        if(RelativePath.Under(path,stateHome,true) || RelativePath.Under(path,AppContext.BaseDirectory,true))
            return true;
        if(OperatingSystem.IsWindows())
        {
            var system=Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if(system.Length>0 && RelativePath.Under(path,system,true))return true;
        }
        return path.Split(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar)
            .Any(s=>s.ToLowerInvariant() is ".git" or ".svn" or ".hg" or "$recycle.bin" or "system volume information");
    }

    public static string? UnityRoot(string path)
    {
        var folder=Directory.Exists(path) ? path : Path.GetDirectoryName(path);
        while(!string.IsNullOrEmpty(folder))
        {
            if (Directory.Exists(Path.Combine(folder,"ProjectSettings")) &&
                (Directory.Exists(Path.Combine(folder,"Assets")) || File.Exists(Path.Combine(folder,"ProjectSettings","ProjectVersion.txt"))) ||
                Directory.Exists(Path.Combine(folder,"Assets")) && File.Exists(Path.Combine(folder,"Packages","manifest.json")))
                return SafeFileSystem.Root(folder);
            folder=Path.GetDirectoryName(folder);
        }
        return null;
    }

    public static Location Classify(string relative)
    {
        var path=RelativePath.Validate(relative);
        var parts=path.Split('/');
        if(parts.Any(p=>p.ToLowerInvariant() is ".git" or ".svn" or ".hg" or ".vs" or "obj" or "logs" or
            "usersettings" or "memorycaptures" or "recordings" or "node_modules")) return Location.Generated;
        return parts[0].ToLowerInvariant() switch
        {
            "assets"=>Location.Assets, "packages"=>Location.Packages, "projectsettings"=>Location.ProjectSettings,
            "library"=>Location.Library, "temp"=>Location.Temp, "build" or "builds" or "buildcache"=>Location.Build,
            _=>Location.ProjectRoot
        };
    }

    static TextureUse FileHint(string path)
    {
        var stem=Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
        var words=stem.Split(['_','-',' ','.'],StringSplitOptions.RemoveEmptyEntries);
        if(words.Any(w=>w is "normals" or "normal" or "normalmap" or "norm" or "nrm" or "bump" or "ddn" or "n")
            || stem.EndsWith("normalmap",StringComparison.Ordinal)) return TextureUse.Normal;
        if(words.Any(w=>w is "m" or "mask" or "maskmap" or "masks" or "orm" or "rma" or "roughness" or "rough" or
            "smoothness" or "metallic" or "metalness" or "occlusion" or "ao" or "height" or "displacement" or
            "splat" or "sdf" or "lightmap" or "lut" or "depth")) return TextureUse.Mask;
        return TextureUse.Color;
    }

    public static async Task<LocationInfo> InspectAsync(string path,CancellationToken ct)
    {
        path=SafeFileSystem.ExistingFile(path);
        var root=UnityRoot(path);
        Location where=root==null?Location.External:Classify(Path.GetRelativePath(root,path));
        var hint=FileHint(path);
        if(root==null && path.Split(Path.DirectorySeparatorChar).Any(s=>s.ToLowerInvariant() is ".git" or ".svn" or ".hg"))
            where=Location.Generated;
        if(where is not (Location.Assets or Location.Packages))
            return new(root,where,Hint:hint);
        var sidecar=SafeFileSystem.Child(Path.GetDirectoryName(path)!,Path.GetFileName(path)+".meta");
        if(!File.Exists(sidecar))return new(root,where,Hint:hint);
        var meta=SafeFileSystem.ExistingFile(sidecar);
        await using var hold=Streams.Read(meta);
        if(hold.Length>32*Units.MiB) throw new MediaException("limit");
        string signature=await Streams.HashAsync(meta,ct);
        string text=Streams.Text(meta,128*1024);
        string? guid=null;
        var settings=new List<string>();
        foreach(var line in text.Split('\n'))
        {
            string trimmed=line.Trim();
            int sep=trimmed.IndexOf(':');
            if(sep<1)continue;
            string key=trimmed[..sep],value=trimmed[(sep+1)..].Trim();
            if(key=="guid" && !char.IsWhiteSpace(line[0]) && AssetRules.IsGuid(value))guid=value;
            if(key=="textureType" && value=="1" || key=="convertToNormalMap" && value=="1")hint=TextureUse.Normal;
            if(key=="textureType" && value=="12")hint=TextureUse.Mask;
            if(key=="sRGBTexture" && value=="0" && hint==TextureUse.Color)hint=TextureUse.Linear;
            if(settings.Count<30 && value.Length<96 && key is "TextureImporter" or "AudioImporter" or "VideoClipImporter" or
                "textureType" or "sRGBTexture" or "maxTextureSize" or "textureCompression" or "alphaIsTransparency" or
                "alphaSource" or "enableMipMap" or "mipMapMode" or "spriteMode" or "spritePixelsToUnits" or "normalMap" or
                "loadType" or "sampleRateSetting" or "sampleRateOverride" or "compressionFormat" or "quality" or "forceToMono" or
                "frameRate" or "keepAlpha" or "buildTarget")
                settings.Add(trimmed);
        }
        return new(root,where,guid,signature,settings.Count==0?null:string.Join("\n",settings),hint);
    }

    public static void PermitOutput(string source, LocationInfo unity, string destination, OutputMode mode, LocalState state)
    {
        var root=SafeFileSystem.Root(destination);
        if(Reserved(root,state))
            throw new MediaException("unsafe");
        if (mode==OutputMode.External)
        {
            if(UnityRoot(root)!=null || RelativePath.Comparer.Equals(root,Path.GetDirectoryName(source)))
                throw new MediaException("external");
            return;
        }
        if(!RelativePath.Comparer.Equals(root,Path.GetDirectoryName(source)) || unity.Protected ||
            Reserved(source,state))
            throw new MediaException("protected");
        if(unity.Root==null)return;
        if(SafeFileSystem.EditorActive(unity.Root))throw new MediaException("editor");
        if(mode==OutputMode.Replace && unity.Guid==null)throw new MediaException("sidecar");
    }
}
