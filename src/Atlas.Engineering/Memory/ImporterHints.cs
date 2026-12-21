using Atlas.Core;
using Atlas.Optimizer;
using Atlas.Storage;

namespace Atlas.Engineering;

/// <summary>Read the scalar subset of Unity importer YAML. Unknown values stay unknown.</summary>
internal static class ImporterHints
{
    static int Value(Dictionary<string,string> values,string key,int fallback=0) =>
        int.TryParse(values.GetValueOrDefault(key),out int v)?v:fallback;

    internal static ResourceSpec Read(IndexedAsset asset,MediaInfo media,string yaml,PlatformProfile profile,string metaHash)
    {
        Dictionary<string,string> main=[],defaults=[],target=[],audio=[];
        Dictionary<string,string>? block=null;
        string mode="";
        void Flush()
        {
            if (block==null) return;
            var name=block.GetValueOrDefault("buildTarget");
            if (name=="DefaultTexturePlatform") defaults=block;
            if (name==profile.ImportTarget && Value(block,"overridden")==1) target=block;
            block=null;
        }
        foreach (var raw in yaml.Split('\n'))
        {
            string line=raw.Trim();
            if (line.Length==0) continue;
            int colon=line.IndexOf(':');
            if (colon<0) continue;
            string key=line[..colon],value=line[(colon+1)..].Trim();
            int indent=raw.Length-raw.TrimStart().Length;
            if (line.StartsWith("- ",StringComparison.Ordinal) && mode=="texture")
            {
                Flush(); block=[]; continue;
            }
            if (indent<=2)
            {
                Flush();
                mode=key switch
                {
                    "platformSettings"=>"texture","defaultSettings"=>"audio","platformSettingOverrides"=>"overrides",_=>""
                };
            }
            if (mode=="texture" && block!=null) block[key]=value;
            else if (mode=="audio") audio[key]=value;
            else if (mode!="overrides") main[key]=value;
        }
        Flush();
        ResourceSpec result=new("resource",asset.File.Path,asset.Guid,"source",asset.File.Bytes,asset.File.ModifiedUtc,asset.MetaModified,
            MetaHash:metaHash,SourceHash:asset.File.Hash??"",Bundle:main.GetValueOrDefault("assetBundleName",""),
            Origin:yaml.Length==0?DataOrigin.FileHeader:DataOrigin.Sidecar,Platform:PlatformProfile.Defaults[(int)profile.Target].Name);
        if (media.Family==Family.Image)
        {
            var active=target.Count>0?target:defaults;
            int format=Value(active,"textureFormat",-1),max=Value(active,"maxTextureSize",Value(main,"maxTextureSize",0));
            if (Value(main,"textureShape",1)!=1) return result with {Note="shapeUnknown"};
            string use=Value(main,"textureType",-1) switch
            {
                0=>"Default",1=>"NormalMap",2=>"GUI",7=>"Cookie",8=>"Sprite",10=>"SingleChannel",_=>""
            };
            return result with
            {
                Use=use, SourceAlpha=media.Alpha, SourceWidth=media.Width,SourceHeight=media.Height,
                Importer=main.ContainsKey("TextureImporter")?"TextureImporter":"",
                Override=target.Count>0?profile.ImportTarget:"",
                Texture=new(media.Width,media.Height,FormatName(format),Value(main,"enableMipMap")==1,Value(main,"isReadable")==1,
                    Maximum:max,Streaming:Value(main,"streamingMipmaps")==1),
                Note=format<0?"autoFormat":"sidecar"
            };
        }
        if (media.Family==Family.Audio && media.Channels>0 && media.SampleRate>0 && media.Duration>0)
        {
            int frequency=Value(audio,"sampleRateSetting")==2?Value(audio,"sampleRateOverride",media.SampleRate):media.SampleRate;
            var load=Value(audio,"loadType",-1) switch
            {
                0=>LoadPolicy.DecompressOnLoad,1=>LoadPolicy.CompressedInMemory,2=>LoadPolicy.Streaming,_=>LoadPolicy.Unknown
            };
            bool overridden=main.ContainsKey("platformSettingOverrides") && main["platformSettingOverrides"]!="{}";
            string codec=Value(audio,"compressionFormat",-1) switch { 0=>"PCM",1=>"Vorbis",2=>"ADPCM",3=>"MP3",_=>"Unknown" };
            return result with
            {
                Audio=new(checked((long)Math.Round(frequency*media.Duration)),frequency,Value(main,"forceToMono")==1?1:media.Channels,
                    16,overridden?LoadPolicy.Unknown:load,codec,audio.ContainsKey("preloadAudioData")?Value(audio,"preloadAudioData")==1:null,
                    Music:IsMusic(asset.File.Path)), Importer=main.ContainsKey("AudioImporter")?"AudioImporter":"",
                Note=overridden?"audioOverride":"sidecar"
            };
        }
        if (media.Family==Family.Video) return result with
        {
            Video=new(media.Width,media.Height,media.Duration,media.BitRate), Note="videoSource"
        };
        return result with {Note="dataMissing"};
    }

    internal static bool IsMusic(string path) =>
        new[]{"music","soundtrack","song","bgm","rhythm","música","beatmap"}.Any(key=>path.Contains(key,StringComparison.OrdinalIgnoreCase));

    // TextureImporterFormat values. Automatic choices need an actual import to establish the format.
    static string FormatName(int value) => value switch
    {
        -1=>"Automatic",1=>"Alpha8",2=>"ARGB4444",3=>"RGB24",4=>"RGBA32",5=>"ARGB32",7=>"RGB565",
        9=>"R16",10=>"DXT1",12=>"DXT5",13=>"RGBA4444",14=>"BGRA32",15=>"RHalf",16=>"RGHalf",17=>"RGBAHalf",
        18=>"RFloat",19=>"RGFloat",20=>"RGBAFloat",24=>"BC6H",25=>"BC7",26=>"BC4",27=>"BC5",28=>"DXT1Crunched",
        29=>"DXT5Crunched",30=>"PVRTC_RGB2",31=>"PVRTC_RGBA2",32=>"PVRTC_RGB4",33=>"PVRTC_RGBA4",34=>"ETC_RGB4",
        41=>"EAC_R",42=>"EAC_R_SIGNED",43=>"EAC_RG",44=>"EAC_RG_SIGNED",45=>"ETC2_RGB",46=>"ETC2_RGBA1",
        47=>"ETC2_RGBA8",48=>"ASTC_4x4",49=>"ASTC_5x5",50=>"ASTC_6x6",51=>"ASTC_8x8",52=>"ASTC_10x10",
        53=>"ASTC_12x12",62=>"RG16",63=>"R8",64=>"ETC_RGB4Crunched",65=>"ETC2_RGBA8Crunched",
        _=>"Unknown ("+value+")"
    };
}
