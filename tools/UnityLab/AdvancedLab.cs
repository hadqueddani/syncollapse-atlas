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
    static void Watch()
    {
        started=EditorApplication.timeSinceStartup;
        EditorApplication.update-=Tick;
        EditorApplication.update+=Tick;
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
