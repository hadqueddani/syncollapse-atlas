#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.IO;
using Syncollapse.Atlas;
using UnityEngine;
using UnityEngine.SceneManagement;
using Unity.Profiling;

public sealed class AdvancedPlayer : MonoBehaviour
{
    static readonly ProfilerMarker Work=new ProfilerMarker("AtlasLab.Render");
    RenderTexture target;
    double begin;
    int steps;
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Enter()
    {
        if(!Application.isBatchMode || !Application.dataPath.Replace('\\','/').Contains("/artifacts/UnityLab/"))return;
        Application.runInBackground=true;
        QualitySettings.vSyncCount=0;
        Application.targetFrameRate=144;
        using(Work.Auto()){}
        var owner=new GameObject("Atlas QA");
        DontDestroyOnLoad(owner);
        owner.AddComponent<AdvancedPlayer>().begin=Time.realtimeSinceStartupAsDouble;
    }
    void OnDestroy()
    {
        if(target){target.Release();Destroy(target);}
    }
    void Update()
    {
        // Batch mode does not present a window. Force an actual render to a fixed-size offscreen target.
        if(SystemInfo.graphicsDeviceType!=UnityEngine.Rendering.GraphicsDeviceType.Null)
        {
            if(!target){target=new RenderTexture(960,540,24);target.Create();}
            var camera=Camera.main;
            if(!camera)camera=FindAnyObjectByType<Camera>();
            if(camera)
            {
                var previous=camera.targetTexture;
                try { using(Work.Auto()){camera.targetTexture=target;camera.Render();} }
                finally {camera.targetTexture=previous;}
            }
        }
#if !UNITY_EDITOR
        double now=Time.realtimeSinceStartupAsDouble-begin;
        if(now>45){Application.Quit(14);return;}
        if(steps==0 && now>=1){AtlasUsage.Event("Signal Harbor");AtlasPerformance.Inventory();steps++;}
        else if(steps==1 && now>=4){AtlasUsage.Event("Switch",true);SceneManager.LoadScene("Tidal Station");steps++;}
        else if(steps==2 && now>=7){AtlasPerformance.Inventory();steps++;}
        else if(steps==3 && now>=12 && !AtlasPerformance.Running)
        {
            bool success=File.Exists(AtlasPerformance.LastFile) && !AtlasPerformance.LastFailed;
            Debug.Log("[AtlasLab] Player saved = "+success);
            Application.Quit(success?0:12);
        }
#endif
    }
}
#endif
