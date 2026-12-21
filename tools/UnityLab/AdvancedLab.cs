using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using Syncollapse.Atlas;

// Deliberately outside the distributed companion. Only operations in isolated disposable lab projects.
[InitializeOnLoad]
public static partial class AdvancedLab
{
    const string Key="Atlas.Lab.Advanced";
    const string Primary="Assets/Harbor/Scenes/Signal Harbor.unity";
    const string Secondary="Assets/Harbor/Scenes/Tidal Station.unity";
    static double started;
    static bool Lab=>Application.isBatchMode && File.Exists(".atlas-lab-only") &&
        Application.dataPath.Replace('\\','/').Contains("/artifacts/UnityLab/") && File.Exists(Primary) && File.Exists(Secondary);
    static AdvancedLab()
    {
        if(Lab && SessionState.GetBool(Key,false))Watch();
    }
    static void Check()
    {
        if(!Lab)throw new InvalidOperationException("Isolated lab required.");
    }
    [Serializable] sealed class Level
    {
        public int triangles=0,vertices=0,parts=0;
        public float transition=0;
    }
    [Serializable] sealed class LodCheck { public Level[] levels=Array.Empty<Level>(); }
    public static void Lods()
    {
        Check();
        const string path="Assets/Harbor/Markers/HarborLOD.atlaslod";
        var output=JsonUtility.FromJson<LodCheck>(File.ReadAllText(".lod-expect.json"));
        var go=AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if(!go || output.levels.Length!=4)throw new InvalidDataException("Companion import failed.");
        var group=go.GetComponent<LODGroup>();
        var lods=group.GetLODs();
        if(lods.Length!=output.levels.Length || group.size<=0)throw new InvalidDataException("LODGroup missing.");
        var textures=AssetDatabase.LoadAllAssetsAtPath(path).OfType<Texture2D>().ToArray();
        if(textures.Length!=1 || textures[0].width<2)throw new InvalidDataException("Expected the shared texture.");
        var ids=new System.Collections.Generic.HashSet<long>();
        int withTexture=0;
        string Inspect()
        {
            ids.Clear(); withTexture=0;
            var instance=AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var levels=instance.GetComponent<LODGroup>().GetLODs();
            for(int i=0;i<levels.Length;i++)
            {
                var current=levels[i];
                var target=output.levels[i];
                int tris=0,vertices=0;
                foreach(var r in current.renderers)
                {
                    if(!r || !r.sharedMaterial || !r.sharedMaterial.shader || !r.sharedMaterial.shader.isSupported)
                        throw new InvalidDataException("Invalid material.");
                    if(r.sharedMaterial.mainTexture)withTexture++;
                    var mesh=r.GetComponent<MeshFilter>().sharedMesh;
                    vertices+=mesh.vertexCount;
                    tris+=(int)mesh.GetIndexCount(0)/3;
                    if(!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(mesh,out string _,out long id) || !ids.Add(id))
                        throw new InvalidDataException("Missing sub-asset ID.");
                    if(mesh.uv.Length!=mesh.vertexCount || mesh.normals.Length!=mesh.vertexCount)
                        throw new InvalidDataException("Missing attributes.");
                }
                Debug.Log($"[Atlas group] LOD{i} {tris} triangles, {vertices} vertices, {current.renderers.Length} renderers, threshold {current.screenRelativeTransitionHeight}.");
                if(tris!=target.triangles || vertices!=target.vertices || current.renderers.Length!=target.parts ||
                    Mathf.Abs(current.screenRelativeTransitionHeight-target.transition)>1e-6f)throw new InvalidDataException("LOD mismatch.");
            }
            if(withTexture<1)throw new InvalidDataException("No texture binding.");
            return string.Join(",",ids.OrderBy(n=>n));
        }
        string before=Inspect();
        AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceUpdate|ImportAssetOptions.ForceSynchronousImport);
        if(Inspect()!=before)throw new InvalidDataException("Changed fileIDs.");
        Debug.Log($"[Atlas group] {ids.Count} stable mesh IDs, {withTexture} texture bindings.");
        Imports();
        File.WriteAllText(".lod-passed",before);
    }

    static void Imports()
    {
        var root=Path.Combine("Library","SyncollapseAtlas","imports");
        if(AtlasImports.Enabled || Directory.Exists(root))throw new InvalidOperationException("Unexpected import settings.");
        try
        {
            AtlasImports.Enabled=true;
            for(int i=0;i<19;i++)
            {
                string file="Assets/AtlasImports-"+i.ToString("D2")+".txt";
                using(var stream=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                using(var writer=new StreamWriter(stream))writer.Write("Synthetic import "+i);
                AssetDatabase.ImportAsset(file,ImportAssetOptions.ForceSynchronousImport);
            }
            var entries=Directory.GetFiles(root,"batch-*.json");
            if(entries.Length!=16 || !entries.Any(n=>File.ReadAllText(n).Contains("Assets/AtlasImports-18.txt")) ||
               Directory.GetFiles(root,"*.pending").Length!=0)throw new InvalidDataException("Import ring lost events.");
            Debug.Log("[Atlas imports] 19 imports, 16 local slots, newest event present.");
        }
        finally {AtlasImports.Enabled=false;}
    }

    public static void Models()
    {
        Check();
        const string path="Assets/Harbor/Markers/";
        foreach (var name in new[] {"Breakwater","Nearshore"})
        {
            var asset=AssetDatabase.LoadAssetAtPath<GameObject>(path+name+".obj");
            if(!asset)throw new InvalidOperationException("Model import failed: "+name);
            int parts=0, triangles=0, vertices=0;
            foreach(var filter in asset.GetComponentsInChildren<MeshFilter>(true))
            {
                var mesh=filter.sharedMesh;
                vertices+=mesh.vertexCount;
                parts+=mesh.subMeshCount;
                for(int i=0;i<mesh.subMeshCount;i++)triangles+=(int)mesh.GetIndexCount(i)/3;
            }
            Debug.Log($"[Atlas models] {name}: {triangles} triangles, {vertices} vertices, {parts} submeshes");
            if(triangles!=(name=="Breakwater"?36248:3240) || parts<1)throw new InvalidOperationException("Unexpected mesh topology.");
        }
        if(!AssetDatabase.LoadAssetAtPath<Texture2D>(path+"Waterline.png"))throw new InvalidOperationException("Texture import failed.");
        File.WriteAllText(".models-passed","Two static marker models");
    }

    static void Watch()
    {
        started=EditorApplication.timeSinceStartup;
        EditorApplication.update-=Tick;
        EditorApplication.update+=Tick;
    }
    // The caller owns this intentionally isolated fixture. Never approve requests for other paths.
    static int approvals;
    public static void Lease()
    {
        Check();
        if(!File.Exists("Assets/Lease.txt") || !File.Exists(".git/HEAD"))throw new IOException();
        File.WriteAllText(".lease-running","ready");
        started=EditorApplication.timeSinceStartup;
        EditorApplication.update+=WaitEdit;
    }
    static void WaitEdit()
    {
        if(EditorApplication.timeSinceStartup-started>210){EditorApplication.Exit(82);return;}
        const string folder="Library/SyncollapseAtlas/Edits";
        if(!Lab || !Directory.Exists(folder))return;
        if(File.Exists(".lease-done") && !Directory.EnumerateFiles(folder,"*.ready").Any())
        {
            const string path="Assets/Lease.txt";
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            if(approvals!=2 || AssetDatabase.AssetPathToGUID(path)!="006ec4b90f7d49c1ad55d1e57b432fd8" ||
                AssetDatabase.GetMainAssetTypeAtPath(path)!=typeof(TextAsset)){EditorApplication.Exit(84);return;}
            File.WriteAllText(".lease-passed","2 · original GUID");
            Debug.Log("[AtlasLab] Two edit windows closed. AssetDatabase resolves the original GUID.");
            EditorApplication.Exit(0);
            return;
        }
        if(approvals>=2 || Directory.EnumerateFiles(folder,"*.ready").Any())return;
        foreach(var path in Directory.EnumerateFiles(folder,"*.request"))
        {
            var file=Path.GetFullPath(path);
            const System.Reflection.BindingFlags flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static;
            try
            {
                var type=typeof(AtlasEditWindow);
                object[] args={file,null};
                var data=type.GetMethod("Inspect",flags).Invoke(null,args);
                var paths=(string[])data.GetType().GetField("paths").GetValue(data);
                if(!paths.SequenceEqual(new[]{"Assets/Lease.txt","Assets/Lease.txt.meta"}))throw new IOException();
                type.GetMethod("Begin",flags).Invoke(null,new object[]{file,args[1]});
                approvals++;
                Debug.Log("[AtlasLab] Manual acknowledgement harness "+approvals);
            }
            catch(Exception error)
            {
                Debug.LogError(error);
                EditorApplication.Exit(83);
            }
            break;
        }
    }
    public static void Play()=>Begin(false,false);
    public static void Voyage()=>Begin(true,false);
    public static void Preview()=>Begin(true,true);
    static void Begin(bool route,bool preview)
    {
        Check();
        SessionState.SetBool(Key+"Route",route);
        SessionState.SetBool(Key+"Preview",preview);
        if(route)VerifyRoute();
        if(preview)File.WriteAllText(".route-preview","No telemetry during preview");
        SessionState.SetBool(Key,true);
        SessionState.SetInt(Key+"State",0);
        if(!route)EditorSceneManager.OpenScene(Primary);
        Watch();
        EditorApplication.delayCall+=()=>EditorApplication.delayCall+=EditorApplication.EnterPlaymode;
    }
    static void Tick()
    {
        double elapsed=EditorApplication.timeSinceStartup-started;
        if(elapsed>150){End(10);return;}
        int state=SessionState.GetInt(Key+"State",0);
        if(Application.isPlaying)
        {
            if(SessionState.GetBool(Key+"Pause",false))
            {
                try{TestPausedSave(state);}
                catch(Exception e){Debug.LogError(e);End(12);}
                return;
            }
            bool voyage=SessionState.GetBool(Key+"Route",false);
            if(SessionState.GetBool(Key+"Preview",false))
            {
                if(state<5 && File.Exists("Transit-2.png"))
                {
                    SessionState.SetInt(Key+"State",5);
                    EditorApplication.ExitPlaymode();
                }
                return;
            }
            switch(state)
            {
                case 0 when Time.frameCount>15:
                    started=EditorApplication.timeSinceStartup;
                    AtlasPerformance.Begin(Path.GetFullPath("Library/SyncollapseAtlas"),12,"AtlasLab.Render");
                    AtlasUsage.Event(voyage?"Marker Run":"Harbor watch");
                    SessionState.SetInt(Key+"State",1);
                    break;
                case 1 when voyage && elapsed>=3.5:
                    AtlasPerformance.Inventory();
                    SessionState.SetInt(Key+"State",3);
                    break;
                case 1 when !voyage && elapsed>=2:
                    AtlasPerformance.Inventory();
                    SessionState.SetInt(Key+"State",2);
                    break;
                case 2 when elapsed>=5:
                    AtlasUsage.Event("Tidal Station",loading:true);
                    UnityEngine.SceneManagement.SceneManager.LoadScene("Tidal Station");
                    SessionState.SetInt(Key+"State",3);
                    break;
                case 3 when elapsed>=(voyage?10.5:8):
                    AtlasPerformance.Inventory();
                    SessionState.SetInt(Key+"State",4);
                    break;
                case 4 when !AtlasPerformance.Running:
                    if(AtlasPerformance.LastFailed || !File.Exists(AtlasPerformance.LastFile)){End(11);return;}
                    Debug.Log("[AtlasLab] Completed Play Mode capture "+Path.GetFileName(AtlasPerformance.LastFile));
                    SessionState.SetInt(Key+"State",5);
                    EditorApplication.ExitPlaymode();
                    break;
            }
        }
        else if(state==5 && !EditorApplication.isPlayingOrWillChangePlaymode)End(0);
    }
    static void End(int code)
    {
        EditorApplication.update-=Tick;
        SessionState.EraseBool(Key+"Route");
        SessionState.EraseBool(Key+"Preview");
        SessionState.EraseBool(Key+"Pause");
        SessionState.EraseBool(Key);
        EditorApplication.Exit(code);
    }
    public static void Development()=>Build(true);
    public static void Overhead()=>Build(true);
    public static void Production()=>Build(false);
    public static void DevelopmentRoute()=>Build(true,true);
    static void Build(bool dev,bool route=false)
    {
        Check();
        string folder=Path.GetFullPath(dev?"Lab-Development":"Lab-Release");
        if(Directory.Exists(folder))throw new IOException("Choose a new lab.");
        PlayerSettings.companyName="SYNCOLLAPSE-Tests";
        PlayerSettings.productName=new DirectoryInfo(Path.GetFullPath(".")).Name;
        PlayerSettings.enableFrameTimingStats=true;
        PlayerSettings.SetScriptingBackend(UnityEditor.Build.NamedBuildTarget.Standalone,ScriptingImplementation.Mono2x);
        var build=new BuildPlayerOptions {
            scenes=route?new[]{RunScene,Primary,Secondary}:new[]{Primary,Secondary}, target=BuildTarget.StandaloneWindows64,
            locationPathName=Path.Combine(folder,"AtlasLab.exe"),
            options=BuildOptions.DetailedBuildReport | (dev?BuildOptions.Development:BuildOptions.None) };
        // Marker Run is also the end-to-end fixture for the desktop's new-build observer.
        var report=route?AtlasBuilds.Run(build):BuildPipeline.BuildPlayer(build);
        if(report.summary.result!=BuildResult.Succeeded)throw new InvalidOperationException(report.summary.result.ToString());
        Debug.Log("[AtlasLab] "+report.summary.result+" "+report.summary.totalSize);
        EditorApplication.Exit(0);
    }
}
