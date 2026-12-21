#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.IO;
using Syncollapse.Atlas;
using UnityEngine;
using UnityEngine.SceneManagement;
using Unity.Profiling;

public sealed partial class AdvancedPlayer : MonoBehaviour
{
    static readonly ProfilerMarker Work=new ProfilerMarker("AtlasLab.Render");
    RenderTexture target;
    double begin;
#if !UNITY_EDITOR
    int steps;
#endif
    bool voyage,preview;
    int images;
    double transit;
    void LoadAsset(string path,UnityEngine.Object asset)
    {
        AtlasUsage.Loaded(path,asset);
        Debug.Log("[Atlas voyage] Loaded "+path+" · "+asset.name);
    }
    void Marker(string title)
    {
        AtlasUsage.Event(title,loading:title!="Transit");
        if(title=="Transit")transit=Time.realtimeSinceStartupAsDouble;
        Debug.Log("[Atlas voyage] "+title);
    }
    void Awake()
    {
        SignalHarbor.MarkerRun.Loaded+=LoadAsset;
        SignalHarbor.MarkerRun.Stage+=Marker;
        preview=File.Exists(".route-preview");
#if !UNITY_EDITOR
        EnableCostRun();
#endif
    }
    void Start(){voyage=SceneManager.GetActiveScene().name=="Marker Run";}
    void Capture()
    {
        if(!preview || !voyage || images>=3 || transit==0 || Time.realtimeSinceStartupAsDouble-transit<.25+images*2.2)return;
        var shot=new Texture2D(target.width,target.height,TextureFormat.RGB24,false);
        var previous=RenderTexture.active;
        try
        {
            RenderTexture.active=target;
            shot.ReadPixels(new Rect(0,0,target.width,target.height),0,0);
            shot.Apply(false);
            var contents=shot.EncodeToPNG();
            using(var output=new FileStream("Transit-"+images+".png",FileMode.CreateNew))
                output.Write(contents,0,contents.Length);
            images++;
        }
        finally{RenderTexture.active=previous;Destroy(shot);}
    }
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
        SignalHarbor.MarkerRun.Loaded-=LoadAsset;
        SignalHarbor.MarkerRun.Stage-=Marker;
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
                try { using(Work.Auto()){camera.targetTexture=target;camera.Render();Capture();} }
                finally {camera.targetTexture=previous;}
            }
        }
#if !UNITY_EDITOR
        if(measuring){CostFrame();return;}
        double now=Time.realtimeSinceStartupAsDouble-begin;
        if(now>45){Application.Quit(14);return;}
        if(voyage && steps==0 && now>=3.5){AtlasPerformance.Inventory();steps=2;}
        else if(!voyage && steps==0 && now>=1){AtlasUsage.Event("Signal Harbor");AtlasPerformance.Inventory();steps++;}
        else if(steps==1 && now>=4){AtlasUsage.Event("Switch",true);SceneManager.LoadScene("Tidal Station");steps++;}
        else if(steps==2 && now>=(voyage?10.5:7)){AtlasPerformance.Inventory();steps++;}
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
