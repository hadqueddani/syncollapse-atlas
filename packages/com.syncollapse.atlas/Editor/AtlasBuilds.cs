using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using static Syncollapse.Atlas.AtlasDocument;

namespace Syncollapse.Atlas
{
    public sealed class AtlasBuilds : IPostprocessBuildWithReport
    {
        const string Auto=AtlasPaths.Menu+"Build/Record future builds";
        const string Last=AtlasPaths.Menu+"Build/Export latest build";
        const string Detailed=AtlasPaths.Menu+"Build/Build Windows x64 with details...";
        static string Key=>"Syncollapse.Atlas.Build."+AtlasPaths.ProjectKey;
        static bool explicitBuild;
        public int callbackOrder=>int.MaxValue;

        [MenuItem(Auto,true)] static bool AutoValid(){ Menu.SetChecked(Auto,EditorPrefs.GetBool(Key,false));return true; }
        [MenuItem(Auto)] static void Toggle()
        {
            bool value=!EditorPrefs.GetBool(Key,false);
            EditorPrefs.SetBool(Key,value);
            Menu.SetChecked(Auto,value);
        }

        public void OnPostprocessBuild(BuildReport report)
        {
            // Do not change EditorBuildSettings, BuildOptions or callback success. Defer work until the Editor is idle.
            try
            {
                if(explicitBuild || !EditorPrefs.GetBool(Key,false))return;
                if(Application.isBatchMode) TryRecord(report);
                else EditorApplication.delayCall+=()=>TryRecord(report);
            }
            catch(Exception ex){ Debug.LogWarning("[Atlas] Automatic report skipped. "+ex.GetType().Name); }
        }

        static void TryRecord(BuildReport report)
        {
            try { if(report)Export(report); }
            catch(Exception ex){ Debug.LogWarning("[Atlas] Build evidence unavailable. "+ex.GetType().Name); }
        }
        [MenuItem(Last,true)] static bool Ready()=>AtlasPaths.Ready;
        [MenuItem(Last)] public static void ExportLatest()
        {
            BuildReport report=BuildReport.GetLatestReport();
            if (!report){ Debug.LogWarning("[Atlas] No BuildReport is available in this project.");return; }
            TryRecord(report);
        }

        [MenuItem(Detailed,true)] static bool CanBuild()=>AtlasPaths.Ready && EditorUserBuildSettings.activeBuildTarget==BuildTarget.StandaloneWindows64;
        [MenuItem(Detailed)]
        static void Build()
        {
            if(!CanBuild())return;
            var scenes=EditorBuildSettings.scenes.Where(x=>x.enabled).Select(x=>x.path).ToArray();
            if(scenes.Length==0){Debug.LogWarning("[Atlas] Enable at least one build scene.");return;}
            var folder=EditorUtility.OpenFolderPanel("Choose a parent folder outside the project","","");
            if(string.IsNullOrEmpty(folder))return;
            AtlasDocument.Local(folder);
            var output=Path.Combine(folder,"AtlasBuild-"+Guid.NewGuid().ToString("N").Substring(0,12),"Player.exe");
            if(Path.GetFullPath(output).StartsWith(AtlasPaths.Root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Select a destination outside the Unity project.");
            var options=BuildOptions.DetailedBuildReport | (EditorUserBuildSettings.development?BuildOptions.Development:BuildOptions.None);
            int mode=EditorUtility.DisplayDialogComplex("SYNCOLLAPSE Atlas",
                "Build the enabled scenes with "+(EditorUserBuildSettings.development?"development":"release")+
                " and detailed reporting? An incremental build can omit cached asset contributions.\n\n"+output,
                "Incremental","Cancel","Full rebuild...");
            if(mode==1)return;
            if(mode==2)
            {
                if(!EditorUtility.DisplayDialog("SYNCOLLAPSE Atlas",
                    "Unity will discard the cached build results and rebuild all scripts and player data. This takes longer and uses extra disk space.",
                    "Clear build cache and build","Cancel"))return;
                options|=BuildOptions.CleanBuildCache;
            }
            Run(new BuildPlayerOptions{ locationPathName=output, scenes=scenes, target=BuildTarget.StandaloneWindows64, options=options });
        }

        // Invoked only by the explicit desktop command for a closed, trusted project.
        // The editor keeps its target, scene list, development preference and custom processors.
        public static void RunBatch()
        {
            if(!Application.isBatchMode || !CanBuild())throw new InvalidOperationException("Windows x64 must already be the active build target.");
            var args=Environment.GetCommandLineArgs();
            int index=Array.IndexOf(args,"-atlasBuildFolder");
            if(index<0 || index+1>=args.Length || !Path.IsPathRooted(args[index+1]))
                throw new ArgumentException("The dedicated local output folder is missing.");
            var directory=Path.GetFullPath(args[index+1]).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
            string name=Path.GetFileName(directory);
            const string prefix="Atlas-build-";
            Local(directory);
            if(!Directory.Exists(directory) || !name.StartsWith(prefix,StringComparison.Ordinal) ||
                !Guid.TryParseExact(name.Substring(prefix.Length),"N",out _) ||
                (directory+Path.DirectorySeparatorChar).StartsWith(AtlasPaths.Root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("A new Atlas output folder outside this project is required.");
            var scenes=EditorBuildSettings.scenes.Where(x=>x.enabled).Select(x=>x.path).ToArray();
            if(scenes.Length==0)throw new InvalidOperationException("Enable at least one scene.");
            var player=Path.Combine(directory,"Player");
            var result=Path.Combine(directory,"BuildReport.json");
            Local(player);
            Local(result);
            if(Directory.Exists(player) || File.Exists(player) || File.Exists(result))
                throw new IOException("The destination is occupied.");
            if(File.Exists(Path.Combine(directory,"cancel.request")))return;
            Directory.CreateDirectory(player);
            Local(player);
            string exe=Path.Combine(player,"AtlasPlayer.exe");
            var options=BuildOptions.DetailedBuildReport | (EditorUserBuildSettings.development?BuildOptions.Development:BuildOptions.None);
            if(Array.IndexOf(args,"-atlasCleanBuildCache")>=0)options|=BuildOptions.CleanBuildCache;
            var build=RunCore(new BuildPlayerOptions{locationPathName=exe, scenes=scenes, target=BuildTarget.StandaloneWindows64, options=options},out string report);
            if(!build || build.summary.result!=BuildResult.Succeeded || string.IsNullOrEmpty(report) || !File.Exists(exe))
                throw new InvalidOperationException("Windows player build did not complete.");
            Local(report);
            Local(result);
            var pending=result+".pending";
            Local(pending);
            File.Copy(report,pending,false);
            File.Move(pending,result);
        }

        // Explicit entry point. For a normal build pipeline, pass its result to Export instead.
        public static BuildReport Run(BuildPlayerOptions build)=>RunCore(build,out _);
        static BuildReport RunCore(BuildPlayerOptions build,out string capture)
        {
            capture=null;
            if(build.target!=EditorUserBuildSettings.activeBuildTarget)
                throw new InvalidOperationException("Select the matching target first.");
            explicitBuild=true;
            try
            {
                var report=BuildPipeline.BuildPlayer(build);
                if(report && report.summary.result==BuildResult.Succeeded)capture=Export(report,build.scenes);
                return report;
            }
            finally { explicitBuild=false; }
        }

        public static string Export(BuildReport report,string[] includedScenes=null)
        {
            if (!report)throw new ArgumentNullException(nameof(report));
            var s=report.summary;
            bool detailed=(s.options&BuildOptions.DetailedBuildReport)!=0;
            bool dev=(s.options&BuildOptions.Development)!=0;
            // Unity 6000.3 returns a UTC value with DateTimeKind.Unspecified. Avoid applying the editor's offset twice.
            var start=s.buildStartedAt;
            long utc=start.Kind==DateTimeKind.Local?start.ToUniversalTime().Ticks:start.Ticks;
            string header=Object("kind","header","schema","atlas.build","version",1,"utc",utc,
                "platform",s.platform.ToString(),"origin","Unity","unity",Application.unityVersion,"project",AtlasPaths.Project,
                "label",Path.GetFileName(s.outputPath),"configuration",dev?"Development":"Release","options","0x"+((int)s.options).ToString("X8"),
                "detailed",detailed,"outputBytes",s.totalSize,"durationMs",(long)Math.Max(0,s.totalTime.TotalMilliseconds),
                "result",s.result.ToString(),"buildId",s.guid.ToString());
            using (var doc=new AtlasDocument(AtlasPaths.Folder,"build",header))
            {
                var output=Path.GetFullPath(s.outputPath);
                string parent=Directory.Exists(output)?output:Path.GetDirectoryName(output);
                var physical=new HashSet<string>(StringComparer.Ordinal);
                foreach (var file in report.GetFiles())
                {
                    string path=AtlasPaths.Key(Path.GetRelativePath(parent,Path.GetFullPath(file.path)));
                    if(string.IsNullOrEmpty(path))
                        path="__External/"+file.id+"/"+Path.GetFileName(file.path);
                    if(!physical.Add(path)) { doc.Issues++;continue; }
                    doc.Add(Object("kind","file","path",path,"bytes",file.size,"role",file.role??""));
                }
                foreach (var step in report.steps)
                {
                    var label=(step.name??"").Replace(AtlasPaths.Root,".").Replace(AtlasPaths.Root.Replace('\\','/'),".");
                    if(string.IsNullOrWhiteSpace(label) || Path.IsPathRooted(label) || label.Length>512 || label.Any(char.IsControl))continue;
                    doc.Add(Object("kind","step","path",label,"durationMs",(long)Math.Max(0,step.duration.TotalMilliseconds),"id",step.depth.ToString()));
                }

                HashSet<string> scenes=new HashSet<string>(includedScenes??Array.Empty<string>(),StringComparer.Ordinal);
                var sourceSizes=new Dictionary<string,long>();
                int set=0;
                foreach(var packed in report.packedAssets??Array.Empty<PackedAssets>())
                {
                    if(!packed)continue;
                    string container=AtlasPaths.Key(packed.shortPath);
                    if(container=="")container="__Packed/"+set;
                    int n=0;
                    foreach(var asset in packed.contents)
                    {
                        string guid=asset.sourceAssetGUID.ToString();
                        string path=AtlasPaths.Key(asset.sourceAssetPath);
                        string type=asset.type==null?"Object":asset.type.Name;
                        string id=set+"-"+asset.offset+"-"+n++;
                        if(path=="" && guid.Trim('0').Length>0)path=AtlasPaths.Key(AssetDatabase.GUIDToAssetPath(guid));
                        if(path=="")path="__Engine/"+(guid.Trim('0').Length>0?guid:type+"/"+id);
                        if(path.EndsWith(".unity",StringComparison.OrdinalIgnoreCase))scenes.Add(path);
                        object bytes=null,variants=null;
                        if(path.StartsWith("Assets/",StringComparison.Ordinal))
                        {
                            try
                            {
                                if(!sourceSizes.TryGetValue(path,out long length))
                                {
                                    string file=AtlasPaths.Asset(path);
                                    length=File.Exists(file)?new FileInfo(file).Length:-1L;
                                    sourceSizes[path]=length;
                                }
                                if(length>=0)bytes=length;
                                if(path.EndsWith(".shadervariants",StringComparison.OrdinalIgnoreCase))
                                {
                                    var collection=AssetDatabase.LoadAssetAtPath<ShaderVariantCollection>(path);
                                    if(collection)variants=collection.variantCount;
                                }
                            }
                            catch (Exception){doc.Issues++;}
                        }
                        doc.Add(Object("kind","asset","path",path,"bytes",asset.packedSize,"guid",guid,"id",id,
                            "role",type,"container",container,"sourceBytes",bytes,"variants",variants));
                    }
                    set++;
                }
                var usage=new HashSet<string>();
                if(detailed)
                {
                    foreach(var block in report.scenesUsingAssets??Array.Empty<ScenesUsingAssets>())
                    foreach(var row in block.list)
                    {
                        string asset=AtlasPaths.Key(row.assetPath);
                        if(asset=="")continue;
                        foreach(var label in row.scenePaths)
                        {
                            int offset=label.IndexOf("Assets/",StringComparison.Ordinal);
                            if(offset<0)offset=label.IndexOf("Packages/",StringComparison.Ordinal);
                            if(offset<0)continue;
                            int end=label.LastIndexOf(".unity",StringComparison.OrdinalIgnoreCase);
                            if(end<offset)continue;
                            string scene=AtlasPaths.Key(label.Substring(offset,end+6-offset));
                            if(!scene.EndsWith(".unity",StringComparison.OrdinalIgnoreCase))continue;
                            scenes.Add(scene);
                            if(asset!=scene && usage.Add(scene+"\n"+asset))
                                doc.Add(Object("kind","usage","path",scene,"target",asset));
                        }
                    }
                }

                var pending=new Queue<string>();
                foreach(var scene in scenes)
                {
                    if(!scene.StartsWith("Assets/",StringComparison.Ordinal) && !scene.StartsWith("Packages/",StringComparison.Ordinal))continue;
                    doc.Add(Object("kind","scene","path",scene));
                    pending.Enqueue(scene);
                }
                var visited=new HashSet<string>(StringComparer.Ordinal);
                while(pending.Count>0)
                {
                    string current=pending.Dequeue();
                    if(!visited.Add(current))continue;
                    try
                    {
                        foreach(var other in AtlasPaths.Direct(current))
                        {
                            doc.Add(Object("kind","edge","path",current,"target",other));
                            pending.Enqueue(other);
                        }
                    }
                    catch(Exception){doc.Issues++;}
                }
                doc.Complete();
                Debug.Log("[Atlas] Build report saved. "+Path.GetFileName(doc.Destination)+" · "+doc.Issues+" skipped");
                return doc.Destination;
            }
        }
    }
}
