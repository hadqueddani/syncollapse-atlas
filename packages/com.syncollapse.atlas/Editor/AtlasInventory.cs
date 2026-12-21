using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Rendering;
using static Syncollapse.Atlas.AtlasDocument;
using UO=UnityEngine.Object;

namespace Syncollapse.Atlas
{
    public static class AtlasInventory
    {
        const string Command=AtlasPaths.Menu+"Memory/Export imported resources";
        static IEnumerator<string> job;
        static int progress=-1;
        static bool cancelled;
        [MenuItem(Command,true)] static bool Ready()=>AtlasPaths.Ready && job==null;
        [MenuItem(Command)]
        static void Start()
        {
            if(!Ready())return;
            progress=Progress.Start("SYNCOLLAPSE Atlas","Reading imported resources");
            cancelled=false;
            Progress.RegisterCancelCallback(progress,()=>{cancelled=true;return true;});
            job=Rows().GetEnumerator();
            EditorApplication.update+=Pump;
            AssemblyReloadEvents.beforeAssemblyReload+=Close;
            EditorApplication.quitting+=Close;
        }

        static void Pump()
        {
            if(cancelled || !AtlasPaths.Ready){ Close(); return; }
            try
            {
                double until=EditorApplication.timeSinceStartup+0.008;
                while(EditorApplication.timeSinceStartup<until)
                    if(!job.MoveNext()){ Close(); return; }
            }
            catch(Exception ex){ Close(); Debug.LogWarning("[Atlas] Inventory interrupted. "+ex.GetType().Name); }
        }
        static void Close()
        {
            EditorApplication.update-=Pump;
            AssemblyReloadEvents.beforeAssemblyReload-=Close;
            EditorApplication.quitting-=Close;
            job?.Dispose();
            job=null;
            if(progress>=0 && Progress.Exists(progress))Progress.Remove(progress);
            progress=-1;
        }

        public static void ExportBatch()
        {
            if (!Application.isBatchMode) throw new InvalidOperationException("Use the Tools menu.");
            foreach(var unused in Rows()) { }
        }

        public static string Target
        {
            get
            {
                switch (EditorUserBuildSettings.activeBuildTarget)
                {
                    case BuildTarget.Android:return "Android";
                    case BuildTarget.iOS:return "iPhone";
                    case BuildTarget.WebGL:return "WebGL";
                    case BuildTarget.StandaloneLinux64:
                    case BuildTarget.StandaloneOSX:
                    case BuildTarget.StandaloneWindows:
                    case BuildTarget.StandaloneWindows64:return "Standalone";
                    default:return EditorUserBuildSettings.activeBuildTarget.ToString();
                }
            }
        }

        static IEnumerable<string> Rows()
        {
            string header=Object("kind","header","schema","atlas.inventory","version",1,"utc",DateTime.UtcNow.Ticks,
                "platform",EditorUserBuildSettings.activeBuildTarget.ToString(),"origin","AssetDatabase","label",AtlasPaths.Project,
                "unity",Application.unityVersion,"configuration",Target);
            using(var doc=new AtlasDocument(AtlasPaths.Folder,"inventory",header))
            {
                var paths=AssetDatabase.GetAllAssetPaths().Where(x=>x.StartsWith("Assets/",StringComparison.Ordinal))
                    .OrderBy(x=>x,StringComparer.Ordinal).ToArray();
                for(int i=0;i<paths.Length;i++)
                {
                    var path=paths[i];
                    try
                    {
                        if(!AssetDatabase.IsValidFolder(path)) Inspect(doc,path);
                    }
                    catch(Exception e)
                    {
                        doc.Issues++;
                        if(doc.Issues<5) Debug.LogWarning("[Atlas] Could not inspect a resource. "+e.GetType().Name);
                    }
                    if(progress>=0 && (i%16==0)) Progress.Report(progress,(float)i/Math.Max(1,paths.Length),path);
                    yield return path;
                }
                doc.Complete();
                Debug.Log("[Atlas] Inventory complete. "+Path.GetFileName(doc.Destination)+" · "+doc.Issues+" skipped");
            }
        }

        static bool Relevant(Type type) => type!=null && (typeof(Texture).IsAssignableFrom(type) || typeof(Mesh).IsAssignableFrom(type)
#if ATLAS_AUDIO
            || typeof(AudioClip).IsAssignableFrom(type)
#endif
#if ATLAS_ANIMATION
            || typeof(AnimationClip).IsAssignableFrom(type)
#endif
            );

        static void Inspect(AtlasDocument doc,string path)
        {
            var importer=AssetImporter.GetAtPath(path);
            if (!importer || (!(importer is ModelImporter) && !Relevant(AssetDatabase.GetMainAssetTypeAtPath(path))))return;
            string source=AtlasPaths.Asset(path);
            string meta=source+".meta";
            var file=new FileInfo(source);
            var side=new FileInfo(meta);
            string hash=AtlasPaths.Hash(source);
            string sideHash=AtlasPaths.Hash(meta);
            var seen=new HashSet<long>();
            foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(path))
            {
                if(!asset || !Relevant(asset.GetType()) || !AssetDatabase.TryGetGUIDAndLocalFileIdentifier(asset,out string guid,out long id)
                    || !seen.Add(id)) continue;
                var fields=new List<object>{"kind","resource","path",path,"guid",guid,"objectId",id.ToString(),
                    "sourceBytes",file.Length,"modified",file.LastWriteTimeUtc.Ticks,"metaModified",side.LastWriteTimeUtc.Ticks,
                    "sourceHash",hash,"metaHash",sideHash,"importer",importer.GetType().Name,"bundle",importer.assetBundleName??""};
                long native=Profiler.GetRuntimeMemorySizeLong(asset);
                if(native>0)fields.AddRange(new object[]{"nativeBytes",native});

                if(asset is RenderTexture rt)
                {
                    var camera=Resources.FindObjectsOfTypeAll<Camera>().FirstOrDefault(c=>c && c.targetTexture==rt);
                    fields.AddRange(new object[]{"render",new Nested("color",TextureData(rt,rt.graphicsFormat.ToString(),false),
                        "depthFormat",rt.depthStencilFormat.ToString(),"samples",Math.Max(1,rt.antiAliasing),
                        "resolve",!rt.bindTextureMS && rt.antiAliasing>1,"camera",camera?camera.name:"")});
                }
                else if(asset is Texture tex)
                {
                    string format=tex.graphicsFormat.ToString();
                    bool read=false;
                    if(tex is Texture2D image) {format=image.format.ToString();read=image.isReadable;}
                    else if(tex is Texture3D volume) {format=volume.format.ToString();read=volume.isReadable;}
                    else if(tex is Texture2DArray array) {format=array.format.ToString();read=array.isReadable;}
                    else if(tex is Cubemap cube){format=cube.format.ToString();read=cube.isReadable;}
                    else if(tex is CubemapArray cubes){format=cubes.format.ToString();read=cubes.isReadable;}
                    if(importer is TextureImporter ti)
                    {
                        ti.GetSourceTextureWidthAndHeight(out int width,out int height);
                        fields.AddRange(new object[]{"use",ti.textureType.ToString(),"sourceAlpha",ti.DoesSourceTextureHaveAlpha(),
                            "override",ti.GetPlatformTextureSettings(Target).overridden?Target:"",
                            "sourceWidth",width,"sourceHeight",height});
                    }
                    fields.AddRange(new object[]{"actualFormat",tex.graphicsFormat.ToString(),"texture",TextureData(tex,format,read)});
                }
#if ATLAS_AUDIO
                else if(asset is AudioClip clip && importer is AudioImporter ai)
                {
                    bool has=ai.ContainsSampleSettingsOverride(Target);
                    var s=has?ai.GetOverrideSampleSettings(Target):ai.defaultSampleSettings;
                    fields.AddRange(new object[]{"override",has?Target:"",
                        "audio",new Nested("frames",clip.samples,"channels",clip.channels,"frequency",clip.frequency,"bits",16,
                            "load",clip.loadType.ToString(),"codec",s.compressionFormat.ToString(),"preload",clip.preloadAudioData,
                            "music",new[]{"music","bgm","song","rhythm","soundtrack","música"}.Any(x=>path.IndexOf(x,StringComparison.OrdinalIgnoreCase)>=0))});
                }
#endif
                else if(asset is Mesh mesh)
                {
                    var strides=Enumerable.Range(0,mesh.vertexBufferCount).Select(mesh.GetVertexBufferStride).ToArray();
                    if(mesh.vertexCount==0 || strides.Length==0)continue;
                    var attrs=mesh.GetVertexAttributes().Select(x=>new Nested("name",x.attribute.ToString(),"format",x.format.ToString(),
                        "dimension",x.dimension,"stream",x.stream,"offset",mesh.GetVertexAttributeOffset(x.attribute))).ToArray();
                    long end=0;
                    for(int i=0;i<mesh.subMeshCount;i++)end=Math.Max(end,(long)mesh.GetIndexStart(i)+mesh.GetIndexCount(i));
                    fields.AddRange(new object[]{"mesh",new Nested("vertices",mesh.vertexCount,"indices",end,
                        "indexBits",mesh.indexFormat==IndexFormat.UInt16?16:32,"strides",strides,"attributes",attrs,
                        "blendShapes",mesh.blendShapeCount,"readable",mesh.isReadable,
                        "compression",importer is ModelImporter model?model.meshCompression.ToString():"")});
                }
#if ATLAS_ANIMATION
                else if(asset is AnimationClip)fields.AddRange(new object[]{"use","AnimationClip"});
#endif
                else continue;
                doc.Add(Object(fields.ToArray()));
            }
        }

        static Nested TextureData(Texture tex,string format,bool readable)
        {
            int depth=1,layers=1;
            bool cube=tex.dimension==TextureDimension.Cube || tex.dimension==TextureDimension.CubeArray;
            if(tex is Texture3D volume)depth=volume.depth;
            if(tex is Texture2DArray array)layers=array.depth;
            if(tex is CubemapArray cubes)layers=cubes.cubemapCount;
            if(tex is RenderTexture rt)
            {
                if(rt.dimension==TextureDimension.Tex3D)depth=rt.volumeDepth;
                else if(rt.dimension==TextureDimension.Tex2DArray)layers=rt.volumeDepth;
                else if(rt.dimension==TextureDimension.CubeArray)layers=Math.Max(1,rt.volumeDepth/6);
            }
            var t=tex as Texture2D;
            return new Nested("width",tex.width,"height",tex.height,"format",format,"mipmaps",tex.mipmapCount>1,
                "mipCount",tex.mipmapCount,"readable",readable,"layers",layers,"depth",depth,"cube",cube,
                "streaming",t && t.streamingMipmaps);
        }
    }
}
