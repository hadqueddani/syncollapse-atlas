using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using Syncollapse.Atlas;

[InitializeOnLoad]
public static class EditorCapture
{
    const string Flag="Atlas.RecordingDemo";
    static double started;
    static bool IsLab => Application.isBatchMode && File.Exists(".atlas-lab-only") &&
        Application.dataPath.Replace('\\','/').Contains("/artifacts/UnityLab/");

    static EditorCapture()
    {
        if(IsLab && SessionState.GetBool(Flag,false)) Watch();
    }
    static void Watch()
    {
        started=EditorApplication.timeSinceStartup;
        EditorApplication.update-=Tick;
        EditorApplication.update+=Tick;
    }

    public static void Play()=>Start(false);
    public static void ChangeScenes()=>Start(true);

    static void Start(bool transition)
    {
        if(!IsLab) throw new InvalidOperationException();
        var report=BuildReport.GetLatestReport();
        if(report)
        {
            var summary=report.summary;
            Debug.Log("[AtlasLab] start kind "+summary.buildStartedAt.Kind+" value "+summary.buildStartedAt.ToString("O")+
                " raw "+((int)summary.options).ToString("X8")+" scenes "+report.scenesUsingAssets.Length);
            foreach(var b in report.scenesUsingAssets)
                foreach(var entry in b.list.Take(2))Debug.Log("[AtlasLab] scene usage "+entry.assetPath+" = "+string.Join(" / ",entry.scenePaths));
        }
        SessionState.SetBool(Flag,true);
        SessionState.SetInt("Atlas.CaptureStatus",0);
        SessionState.SetBool("Atlas.TransitionDemo",transition);
        EditorSceneManager.OpenScene(transition?"Assets/Harbor/Scenes/Signal Harbor.unity":"Assets/Harbor/Scenes/Tidal Station.unity");
        Watch();
        EditorApplication.delayCall+=()=>EditorApplication.delayCall+=EditorApplication.EnterPlaymode;
    }
    static void Tick()
    {
        if(EditorApplication.timeSinceStartup-started>100)
        {
            SessionState.EraseBool(Flag);
            Debug.LogError("[AtlasLab] Capture stalled.");
            EditorApplication.Exit(9);return;
        }
        int state=SessionState.GetInt("Atlas.CaptureStatus",0);
        if(Application.isPlaying)
        {
            if(state==0 && Time.frameCount>2)
            {
                Debug.Log("[AtlasLab] Start at frame "+Time.frameCount);
                started=EditorApplication.timeSinceStartup;
                AtlasRecorder.Begin(Path.GetFullPath("Library/SyncollapseAtlas"),12,true);
                SessionState.SetInt("Atlas.CaptureStatus",1);
            }
            else if(state==1 && SessionState.GetBool("Atlas.TransitionDemo",false) &&
                EditorApplication.timeSinceStartup-started>=5.3)
            {
                AtlasRecorder.Snapshot();
                SessionState.SetBool("Atlas.TransitionDemo",false);
                UnityEngine.SceneManagement.SceneManager.LoadScene("Tidal Station");
                Debug.Log("[AtlasLab] Switching to Tidal Station");
            }
            else if(state==1 && !AtlasRecorder.Running)
            {
                Debug.Log("[AtlasLab] End at frame "+Time.frameCount);
                SessionState.SetInt("Atlas.CaptureStatus",2);
                EditorApplication.ExitPlaymode();
            }
        }
        else if(state==2 && !EditorApplication.isPlayingOrWillChangePlaymode)
        {
            EditorApplication.update-=Tick;
            SessionState.EraseBool(Flag);
            EditorApplication.Exit(0);
        }
    }
}
