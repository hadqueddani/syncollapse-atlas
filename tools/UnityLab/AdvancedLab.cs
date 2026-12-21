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
public static class AdvancedLab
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
    public static void Play()
    {
        Check();
        SessionState.SetBool(Key,true);
        SessionState.SetInt(Key+"State",0);
        EditorSceneManager.OpenScene(Primary);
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
            switch(state)
            {
                case 0 when Time.frameCount>15:
                    started=EditorApplication.timeSinceStartup;
                    AtlasPerformance.Begin(Path.GetFullPath("Library/SyncollapseAtlas"),12,"AtlasLab.Render");
                    AtlasUsage.Event("Harbor watch");
                    SessionState.SetInt(Key+"State",1);
                    break;
                case 1 when elapsed>=2:
                    AtlasPerformance.Inventory();
                    SessionState.SetInt(Key+"State",2);
                    break;
                case 2 when elapsed>=5:
                    AtlasUsage.Event("Tidal Station",loading:true);
                    UnityEngine.SceneManagement.SceneManager.LoadScene("Tidal Station");
                    SessionState.SetInt(Key+"State",3);
                    break;
                case 3 when elapsed>=8:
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
        SessionState.EraseBool(Key);
        EditorApplication.Exit(code);
    }
    public static void Development()=>Build(true);
    public static void Production()=>Build(false);
    static void Build(bool dev)
    {
        Check();
        string folder=Path.GetFullPath(dev?"Lab-Development":"Lab-Release");
        if(Directory.Exists(folder))throw new IOException("Choose a new lab.");
        PlayerSettings.companyName="SYNCOLLAPSE-Tests";
        PlayerSettings.productName=new DirectoryInfo(Path.GetFullPath(".")).Name;
        PlayerSettings.enableFrameTimingStats=true;
        PlayerSettings.SetScriptingBackend(UnityEditor.Build.NamedBuildTarget.Standalone,ScriptingImplementation.Mono2x);
        var report=BuildPipeline.BuildPlayer(new BuildPlayerOptions {
            scenes=new[]{Primary,Secondary}, target=BuildTarget.StandaloneWindows64,
            locationPathName=Path.Combine(folder,"AtlasLab.exe"),
            options=BuildOptions.DetailedBuildReport | (dev?BuildOptions.Development:BuildOptions.None) });
        if(report.summary.result!=BuildResult.Succeeded)throw new InvalidOperationException(report.summary.result.ToString());
        Debug.Log("[AtlasLab] "+report.summary.result+" "+report.summary.totalSize);
        EditorApplication.Exit(0);
    }
}
