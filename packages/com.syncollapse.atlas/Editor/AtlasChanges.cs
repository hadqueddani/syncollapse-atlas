using System;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEditor;
using UnityEngine.Profiling;

namespace Syncollapse.Atlas
{
    // Input is read once, explicitly reviewed, then revalidated against the current project.
    // No JSON deserialization into UnityEngine.Object, executable commands, URLs or arbitrary options.
    internal static partial class AtlasChanges
    {
#pragma warning disable CS0649
        [Serializable] internal sealed class Request
        {
            public string schema,kind,id,plan,projectKey,unity,platform,target;
            public int version;
            public long created,expires;
            public Item[] files;
        }
        [Serializable] internal sealed class Item
        {
            public string path,guid,sourceHash,metaHash,restoreHash,risk;
            public Change[] changes;
        }
        [Serializable] internal sealed class Change { public string action,value,target; }
#pragma warning restore CS0649
        [Serializable] internal sealed class Row
        {
            public string path,guid,sourceHash,beforeHash,metaHash,before,after;
            public bool sameReferences;
            public int importErrors;
            public long nativeBefore,nativeAfter;
            public string[] references;
        }
        [Serializable] internal sealed class Receipt
        {
            public string schema="atlas.receipt",id,plan,projectKey,result;
            public int version=1;
            public bool success;
            public Row[] files;
        }
        internal sealed class Review
        {
            internal Request request;
            internal Row[] preview;
            internal string digest;
        }

        internal static bool Spanish => EditorPrefs.GetBool("Syncollapse.Atlas.Es",Application.systemLanguage==SystemLanguage.Spanish);
        internal static string L(string en,string es) => Spanish?es:en;
        static string Family
        {
            get
            {
                switch(EditorUserBuildSettings.activeBuildTarget)
                {
                    case BuildTarget.StandaloneWindows:
                    case BuildTarget.StandaloneWindows64: return "Windows";
                    case BuildTarget.StandaloneLinux64: return "Linux";
                    case BuildTarget.StandaloneOSX: return "MacOS";
                    case BuildTarget.iOS: return "IOS";
                    case BuildTarget.Android: return "Android";
                    case BuildTarget.WebGL: return "Web";
                    default: return "";
                }
            }
        }
        static bool Hex(string value,int width=64) => value!=null && value.Length==width && value.All(c=>c>='0'&&c<='9'||c>='a'&&c<='f');
        static void Require(bool ok)
        {
            if(!ok)throw new InvalidDataException(L("Review blocked. Check target, version, GUIDs, hashes, permissions and expiry.",
                "Revisión bloqueada. Comprueba la plataforma, versión, GUID, hashes, permisos y vigencia."));
        }
        static void Envelope(Request q,bool recovering=false)
        {
            long now=DateTime.UtcNow.Ticks;
            Require(q!=null && q.schema=="atlas.change" && q.version==1 && Hex(q.id,32) && Hex(q.plan,32) &&
                (q.kind=="apply" || q.kind=="undo") && q.unity==Application.unityVersion &&
                q.projectKey==AtlasPaths.ProjectKey && AtlasInventory.Target==q.target && Family!="" && q.platform==Family &&
                q.files!=null && q.files.Length>0 && q.files.Length<=2000 && q.created>0 &&
                q.created<=now && q.expires>q.created && q.expires-q.created<=TimeSpan.FromHours(2).Ticks &&
                (recovering || q.expires>now));
            var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var item in q.files)
            {
                Require(item!=null && Hex(item.guid,32) && Hex(item.sourceHash) && Hex(item.metaHash) &&
                    (q.kind=="apply" || Hex(item.restoreHash)) && !string.IsNullOrWhiteSpace(item.path) &&
                    seen.Add(item.path) && item.path.Length<=4096 && !item.path.EndsWith(".meta",StringComparison.OrdinalIgnoreCase) &&
                    !item.path.Split('/').Any(s=>s.StartsWith(".",StringComparison.Ordinal)) &&
                    !item.path.Any(c=>char.IsControl(c) || c>=0x202a && c<=0x202e || c>=0x2066 && c<=0x2069) &&
                    new[]{"Low","Moderate","High","Unknown"}.Contains(item.risk) &&
                    item.changes!=null && item.changes.Length>0 && item.changes.Length<=3 &&
                    item.changes.All(c=>c!=null && c.target==q.target && c.value!=null && c.value.Length<=32 &&
                        c.action!=null && c.action.Length<=32) &&
                    item.changes.Select(c=>c.action).Distinct().Count()==item.changes.Length);
                AtlasPaths.Asset(item.path);
            }
            Require(AtlasPaths.Ready);
        }

        static AssetImporter Validate(Item item,string expected)
        {
            string asset=AtlasPaths.Asset(item.path);
            string meta=AtlasPaths.Asset(item.path+".meta");
            Require(AssetDatabase.AssetPathToGUID(item.path)==item.guid && AssetDatabase.GUIDToAssetPath(item.guid)==item.path &&
                AtlasPaths.Hash(asset)==item.sourceHash && AtlasPaths.Hash(meta)==expected &&
                AssetDatabase.IsOpenForEdit(item.path+".meta") && (File.GetAttributes(meta)&FileAttributes.ReadOnly)==0);
            using(var check=new FileStream(meta,FileMode.Open,FileAccess.ReadWrite,FileShare.Read)){}
            var importer=AssetImporter.GetAtPath(item.path);
            Require(importer!=null && !EditorUtility.IsDirty(importer));
            return importer;
        }

        static string Settings(AssetImporter importer,string target)
        {
            if(importer is TextureImporter t)
            {
                var s=t.GetPlatformTextureSettings(target);
                bool over=s.overridden;
                if(!over)s=t.GetDefaultPlatformTextureSettings();
                return (over?target:"Default")+" · max "+s.maxTextureSize+" · "+s.format+" · mips "+t.mipmapEnabled+" · R/W "+t.isReadable;
            }
#if ATLAS_AUDIO
            if(importer is AudioImporter a)
            {
                bool over=a.ContainsSampleSettingsOverride(target);
                var s=over?a.GetOverrideSampleSettings(target):a.defaultSampleSettings;
                return (over?target:"Default")+" · "+s.loadType+" · "+s.compressionFormat+" · "+s.sampleRateSetting+" "+s.sampleRateOverride;
            }
#endif
            if(importer is ModelImporter m)return "Global · meshCompression "+m.meshCompression+" · R/W "+m.isReadable;
            throw new InvalidDataException();
        }

        static int Number(string value,int min,int max)
        {
            Require(int.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out int n) && n>=min && n<=max);
            return n;
        }

        static TextureImporterFormat EncodingFor(string value)
        {
            switch(value)
            {
                case "BC1":return TextureImporterFormat.DXT1;
                case "BC3":return TextureImporterFormat.DXT5;
                case "BC7":return TextureImporterFormat.BC7;
                case "ETC2_RGB":return TextureImporterFormat.ETC2_RGB4;
                case "ETC2_RGBA8":return TextureImporterFormat.ETC2_RGBA8;
                case "ASTC_4x4":return TextureImporterFormat.ASTC_4x4;
                case "ASTC_5x5":return TextureImporterFormat.ASTC_5x5;
                case "ASTC_6x6":return TextureImporterFormat.ASTC_6x6;
                case "ASTC_8x8":return TextureImporterFormat.ASTC_8x8;
                default:throw new InvalidDataException();
            }
        }

        // Model compression and sprite mipmaps are global. Every other operation uses the active override.
        static string Edit(AssetImporter importer,Item item,string target,bool apply,bool check=false)
        {
            var delta=new List<string>();
            if(importer is TextureImporter t)
            {
                Require(t.textureShape==TextureImporterShape.Texture2D &&
                    (t.textureType==TextureImporterType.Default || t.textureType==TextureImporterType.Sprite));
                var s=t.GetPlatformTextureSettings(target);
                if(!s.overridden)s=t.GetDefaultPlatformTextureSettings();
                bool set=false,disable=false;
                foreach(var change in item.changes)
                {
                    switch(change.action)
                    {
                        case "TextureLimit":
                            int size=Number(change.value,32,16384);
                            Require((size&(size-1))==0 && (check?s.overridden && s.maxTextureSize==size:s.maxTextureSize>size));
                            delta.Add(target+" · max "+size);
                            s.maxTextureSize=size;
                            set=true;
                            break;
                        case "TextureEncoding":
                            var format=EncodingFor(change.value);
                            Require(TextureImporter.IsPlatformTextureFormatValid(t.textureType,EditorUserBuildSettings.activeBuildTarget,format));
                            if(format==TextureImporterFormat.DXT1 || format==TextureImporterFormat.ETC2_RGB4)
                                Require(!t.DoesSourceTextureHaveAlpha());
                            Require(check?s.overridden && s.format==format:s.format!=format);
                            delta.Add(target+" · "+format);
                            s.format=format;
                            set=true;
                            break;
                        case "DisableMips":
                            Require(t.textureType==TextureImporterType.Sprite && t.mipmapEnabled!=check && !t.streamingMipmaps && change.value=="false");
                            delta.Add("Global · mipmapEnabled = false");
                            disable=true;
                            break;
                        default: throw new InvalidDataException();
                    }
                }
                if(apply && set)
                {
                    s.name=target;
                    s.overridden=true;
                    t.SetPlatformTextureSettings(s);
                }
                if(apply && disable)t.mipmapEnabled=false;
            }
#if ATLAS_AUDIO
            else if(importer is AudioImporter audio)
            {
                Require(!new[]{"music","soundtrack","song","bgm","rhythm","música","beatmap"}.Any(word=>
                    item.path.IndexOf(word,StringComparison.OrdinalIgnoreCase)>=0));
                bool over=audio.ContainsSampleSettingsOverride(target);
                Require(!check || over);
                var s=over?audio.GetOverrideSampleSettings(target):audio.defaultSampleSettings;
                foreach(var change in item.changes)
                {
                    switch(change.action)
                    {
                        case "AudioFrequency":
                            uint rate=(uint)Number(change.value,8000,192000);
                            if(check)Require(s.sampleRateSetting==AudioSampleRateSetting.OverrideSampleRate && s.sampleRateOverride==rate);
                            else Require(AssetDatabase.LoadAssetAtPath<AudioClip>(item.path).frequency>rate);
                            s.sampleRateSetting=AudioSampleRateSetting.OverrideSampleRate;
                            s.sampleRateOverride=rate;
                            delta.Add(target+" · "+rate+" Hz");
                            break;
                        case "AudioLoad":
                            Require(change.value=="CompressedInMemory" &&
                                s.loadType==(check?AudioClipLoadType.CompressedInMemory:AudioClipLoadType.DecompressOnLoad));
                            s.loadType=AudioClipLoadType.CompressedInMemory;
                            delta.Add(target+" · "+s.loadType);
                            break;
                        default: throw new InvalidDataException();
                    }
                }
                if(apply)Require(audio.SetOverrideSampleSettings(target,s));
            }
#endif
            else if(importer is ModelImporter model)
            {
                Require(item.changes.Length==1 && item.changes[0].action=="MeshCompression" && item.changes[0].value=="Medium" &&
                    (check?model.meshCompression==ModelImporterMeshCompression.Medium:
                        model.meshCompression==ModelImporterMeshCompression.Off || model.meshCompression==ModelImporterMeshCompression.Low));
                delta.Add("Global · meshCompression = Medium");
                if(apply)model.meshCompression=ModelImporterMeshCompression.Medium;
            }
            else throw new InvalidDataException();
            if(apply)importer.SaveAndReimport();
            return string.Join(", ",delta);
        }

        static long Native(string path)
        {
            var asset=AssetDatabase.LoadMainAssetAtPath(path);
            Require(asset!=null);
            return Math.Max(0,Profiler.GetRuntimeMemorySizeLong(asset));
        }

        internal static Review Read(string file)
        {
            file=Path.GetFullPath(file);
            AtlasDocument.Local(file);
            Require(!file.StartsWith(AtlasPaths.Root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase) &&
                Path.GetExtension(file).ToLowerInvariant()==".json");
            string content=ReadText(file,4194304);
            var q=JsonUtility.FromJson<Request>(content);
            Envelope(q);
            Require(!File.Exists(Response(q)) && !Directory.Exists(Folder(q)));
            var rows=new List<Row>();
            foreach(var item in q.files)
            {
                var importer=Validate(item,item.metaHash);
                string after;
                if(q.kind=="undo")
                {
                    var old=Before(q,item);
                    Require(AtlasPaths.Direct(item.path).SequenceEqual(old.references));
                    after=old.before;
                }
                else after=Edit(importer,item,q.target,false);
                rows.Add(new Row{path=item.path,guid=item.guid,sourceHash=item.sourceHash,beforeHash=item.metaHash,
                    before=Settings(importer,q.target),after=after,references=AtlasPaths.Direct(item.path)});
            }
            return new Review{request=q,preview=rows.ToArray(),digest=AtlasPaths.Hash(Encoding.UTF8.GetBytes(content))};
        }
    }
}
