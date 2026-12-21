#if (UNITY_EDITOR || DEVELOPMENT_BUILD) && !ATLAS_DISABLE_PERFORMANCE
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Globalization;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Unity.Profiling;
using Unity.Profiling.LowLevel.Unsafe;
using Watch=System.Diagnostics.Stopwatch;

namespace Syncollapse.Atlas
{
    [DefaultExecutionOrder(-31000)]
    public sealed class AtlasPerformance : MonoBehaviour
    {
        static readonly ProfilerMarker SampleMarker=new ProfilerMarker("Atlas.CaptureFrame");
        static AtlasPerformance current;
        public static bool Running => current && current.stream!=null;
        public static bool Finishing => current && current.finishing;
        public static int Frames => Running?current.stream.Count:0;
        public static string LastFile {get; private set;}
        public static bool LastFailed {get; private set;}
        readonly long[] row=new long[AtlasFrameStream.Stride];
        readonly List<Counter> counters=new List<Counter>();
        readonly List<string> names=new List<string>();
        readonly FrameTiming[] timing=new FrameTiming[1];
        AtlasFrameStream stream;
        double end;
        int startedFrame,target,sync,quality,width,height;
        bool timings,finishing;
        ulong timeStamp;
        string scene;
        struct Counter
        {
            public int Index;
            public bool Time;
            public ProfilerRecorder Recorder;
        }

#if !UNITY_EDITOR && DEVELOPMENT_BUILD && !UNITY_WEBGL
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void CommandLine()
        {
            var args=Environment.GetCommandLineArgs();
            int pos=Array.IndexOf(args,"-atlas-performance");
            if(!Debug.isDebugBuild || pos<0 || pos+1>=args.Length || !int.TryParse(args[pos+1],out int seconds)
                || seconds<1 || seconds>3600 || string.IsNullOrEmpty(Application.persistentDataPath)) return;
            Begin(Path.Combine(Application.persistentDataPath,"SyncollapseAtlas"),seconds);
        }
#endif

        public static void Begin(string folder,int seconds,string customMarker="")
        {
            if(!Application.isPlaying || current || seconds<1 || seconds>3600 ||
                (!Application.isEditor && !Debug.isDebugBuild) || Application.platform==RuntimePlatform.WebGLPlayer)return;
            LastFailed=false;
            LastFile=null;
            try
            {
                current=new GameObject("Atlas local performance recorder").AddComponent<AtlasPerformance>();
                DontDestroyOnLoad(current.gameObject);
                current.Open(folder,seconds,Safe(customMarker));
            }
            catch(Exception ex)
            {
                LastFailed=true;
                Debug.LogWarning("[Atlas] Could not start performance recording. "+ex.GetType().Name);
                StopCapture();
            }
        }

        static string Safe(string value)=>new string((value??"").Where(c=>!char.IsControl(c) && !(c>=0x202a && c<=0x202e) &&
            !(c>=0x2066 && c<=0x2069)).Take(480).ToArray());

        void Discover(string custom)
        {
            var handles=new List<ProfilerRecorderHandle>();
            var available=new Dictionary<string,ProfilerRecorderHandle>(StringComparer.Ordinal);
            try
            {
                ProfilerRecorderHandle.GetAvailable(handles);
                foreach(var h in handles)
                {
                    if(!h.Valid)continue;
                    var desc=ProfilerRecorderHandle.GetDescription(h);
                    if(!string.IsNullOrEmpty(desc.Name)) available[desc.Name]=h;
                }
            }
            catch(Exception){return;}
            void Try(int index,ProfilerMarkerDataUnit unit,params string[] choices)
            {
                foreach(var name in choices)
                {
                    if(string.IsNullOrEmpty(name) || !available.TryGetValue(name,out var handle)) continue;
                    ProfilerRecorder recorder=default;
                    try
                    {
                        var desc=ProfilerRecorderHandle.GetDescription(handle);
                        if(desc.UnitType!=unit)continue;
                        recorder=new ProfilerRecorder(handle,1,ProfilerRecorderOptions.SumAllSamplesInFrame|ProfilerRecorderOptions.WrapAroundWhenCapacityReached|ProfilerRecorderOptions.StartImmediately);
                        if(!recorder.Valid)continue;
                        counters.Add(new Counter {Index=index,Time=unit==ProfilerMarkerDataUnit.TimeNanoseconds,Recorder=recorder});
                        names.Add(index.ToString(CultureInfo.InvariantCulture)+"="+Safe(name).Substring(0,Math.Min(180,Safe(name).Length)));
                        return;
                    }
                    catch(Exception){if(recorder.Valid)recorder.Dispose();}
                }
            }
            const ProfilerMarkerDataUnit ms=ProfilerMarkerDataUnit.TimeNanoseconds, count=ProfilerMarkerDataUnit.Count,
                bytes=ProfilerMarkerDataUnit.Bytes;
            Try(2,ms,"Main Thread","PlayerLoop");
            Try(3,ms,"Render Thread");
            Try(4,ms,"BehaviourUpdate","Update.ScriptRunBehaviourUpdate");
            Try(5,ms,"Physics.Simulate","Physics.Processing","FixedUpdate.PhysicsFixedUpdate");
            Try(6,ms,"Animator.Update","Animation.Update","DirectorUpdateAnimationBegin");
            Try(7,ms,"UI.Rendering","Canvas.SendWillRenderCanvases","Canvas.BuildBatch");
            Try(8,ms,custom);
            Try(9,ms,"WaitForTargetFPS","Gfx.WaitForRenderThread");
            Try(12,count,"Draw Calls Count");
            Try(13,count,"Batches Count");
            Try(14,count,"SetPass Calls Count");
            Try(15,count,"Triangles Count");
            Try(16,count,"Vertices Count");
            Try(17,count,"Render Textures Changes Count","Render Target Changes Count");
            Try(18,count,"Shadow Casters Count");
            Try(19,count,"Dynamic Batches Count","Static Batches Count");
            Try(20,bytes,"Total Used Memory");
            Try(21,bytes,"Total Reserved Memory");
            Try(22,bytes,"GC Used Memory");
            Try(23,bytes,"Native Used Memory");
            Try(24,bytes,"GC Allocated In Frame");
            Try(26,bytes,"Gfx Used Memory");
            Try(27,ms,"Loading.UpdatePreloading","Loading.ReadObject","Loading.LoadScene","Loading.LoadFile");
            Try(28,ms,"Shader.CreateGPUProgram","Shader.Parse","Shader.Compile");
            Try(29,ms,"Gfx.WaitForPresentOnGfxThread");
        }

        void ReadSettings()
        {
            target=Application.targetFrameRate;
            sync=QualitySettings.vSyncCount;
            quality=QualitySettings.GetQualityLevel();
            width=Screen.width;
            height=Screen.height;
        }
        void Open(string folder,int seconds,string marker)
        {
            Discover(marker);
            ReadSettings();
            var pipe=GraphicsSettings.currentRenderPipeline;
            scene=Safe(SceneManager.GetActiveScene().name);
            var id=Guid.NewGuid().ToString("N");
            double hz=Screen.currentResolution.refreshRateRatio.value;
            try {timings=FrameTimingManager.IsFeatureEnabled();}catch(Exception){timings=false;}
            var device=new AtlasDocument.Nested("id",id,"cpu",Safe(SystemInfo.processorType),"gpu",Safe(SystemInfo.graphicsDeviceName),
                "system",Safe(SystemInfo.operatingSystem),"api",SystemInfo.graphicsDeviceType.ToString(),
                "pipeline",pipe?Safe(pipe.GetType().Name):"Built-in","quality",Safe(QualitySettings.names.ElementAtOrDefault(quality)),
                "width",width,"height",height,"ramMiB",Positive(SystemInfo.systemMemorySize),"gpuMiB",Positive(SystemInfo.graphicsMemorySize),
                "refreshHz",hz>0 && hz<10000?(object)hz:null,"vsync",sync,"target",target,
                "scene",scene,"customMarker",marker,"timing",timings?"Latest":"Unavailable","counters",names);
            string header=AtlasDocument.Object("kind","header","schema","atlas.performance","version",1,"utc",DateTime.UtcNow.Ticks,
                "origin",Application.isEditor?"Editor":"DevelopmentPlayer","unity",Application.unityVersion,
                "label",Safe(Application.productName),"platform",Application.platform.ToString(),
                "configuration",Application.isEditor?"Play Mode":"Development","buildId",Application.buildGUID,"device",device);
            stream=new AtlasFrameStream(Path.GetFullPath(folder),id,header);
            startedFrame=Time.frameCount;
            end=Time.realtimeSinceStartupAsDouble+seconds;
            SceneManager.activeSceneChanged+=Changed;
            SceneManager.sceneLoaded+=Loaded;
            SceneManager.sceneUnloaded+=Unloaded;
            if(!string.IsNullOrEmpty(scene))stream.Mark("Scene",scene,scene,Asset(SceneManager.GetActiveScene().path));
        }
        static object Positive(int v)=>v>0?(object)v:null;
        static string Asset(string path)
        {
            if(string.IsNullOrEmpty(path) || !(path.StartsWith("Assets/",StringComparison.Ordinal) ||
                path.StartsWith("Packages/",StringComparison.Ordinal)) || path.Contains("..") ||
                path.Contains(":") || path.Contains("\\") || path.Any(char.IsControl))return "";
            return path;
        }
        void Changed(Scene _,Scene next)
        {
            scene=Safe(next.name);
            stream?.Mark("Scene",scene.Length>0?scene:"(untitled)",scene,Asset(next.path));
        }
        void Loaded(Scene next,LoadSceneMode mode)=>stream?.Mark("Loading",Safe(next.name)+" "+mode,scene,Asset(next.path));
        void Unloaded(Scene prior)=>stream?.Mark("Unload",Safe(prior.name)+" -",scene,Asset(prior.path));

        internal static void Observe(string key,UnityEngine.Object obj,string type,string label="")
        {
            if(!Running || Finishing)return;
            string path=Asset(key),guid="";
            long? id=null;
#if UNITY_EDITOR
            if(obj)
            {
                string actual=Asset(UnityEditor.AssetDatabase.GetAssetPath(obj));
                if(actual!="")path=actual;
                if(UnityEditor.AssetDatabase.TryGetGUIDAndLocalFileIdentifier(obj,out string g,out long local))
                {guid=g;id=local;}
            }
#endif
            string detail=Safe(label!=""?label:key!=""?key:obj?obj.name:type);
            if(string.IsNullOrWhiteSpace(detail))detail=type;
            current.stream.Mark(type,detail,current.scene,path,guid,id);
        }

        public static void Inventory()
        {
            if(!Running || Finishing)return;
            // Explicit action only. This enumeration can itself produce a spike.
            AtlasUsage.Event("Inventory");
            void Record<T>() where T:UnityEngine.Object
            {
                foreach(var o in Resources.FindObjectsOfTypeAll<T>())
                    if(o)Observe("",o,"Resident",o.GetType().Name+" · "+o.name);
            }
            Record<Mesh>(); Record<Texture>(); Record<Material>(); Record<Shader>(); Record<ScriptableObject>();
#if ATLAS_AUDIO
            Record<AudioClip>();
#endif
#if ATLAS_ANIMATION
            Record<AnimationClip>();
#endif
        }

        static long Duration(double ms)=>ms>0 && ms<3600000?Math.Max(1L,(long)Math.Round(ms*1000)):-1;
        void Frame()
        {
            long start=Watch.GetTimestamp();
            for(int i=0;i<row.Length;i++)row[i]=-1;
            row[0]=Time.frameCount-1;
            row[1]=Duration(Time.unscaledDeltaTime*1000d);
            if(row[1]<0)return;
            for(int i=0;i<counters.Count;i++)
            {
                var c=counters[i];
                var r=c.Recorder;
                if(!r.Valid || r.Count==0)continue;
                long v=r.LastValue;
                if(v>=0)row[c.Index]=c.Time?v/1000:v;
                // Capacity one, WrapAroundWhenCapacityReached and SumAllSamplesInFrame.
                // Reset() stops sampling. Leave recorders active until the session is closed.
            }
            // Profiler accessors return zero when profiling information is unavailable.
            if(row[20]<0){var v=Profiler.GetTotalAllocatedMemoryLong();if(v>0)row[20]=v;}
            if(row[21]<0){var v=Profiler.GetTotalReservedMemoryLong();if(v>0)row[21]=v;}
            if(row[22]<0){var v=Profiler.GetMonoUsedSizeLong();if(v>0)row[22]=v;}
            row[25]=GC.CollectionCount(0);
            if(timings)
            {
                FrameTimingManager.CaptureFrameTimings();
                if(FrameTimingManager.GetLatestTimings(1,timing)>0)
                {
                    var t=timing[0];
                    // Timing manager samples arrive late. Never repeat stale data in subsequent frames.
                    if(t.frameStartTimestamp>timeStamp)
                    {
                        timeStamp=t.frameStartTimestamp;
                        row[10]=Duration(t.cpuFrameTime);
                        row[11]=Duration(t.gpuFrameTime);
                        if(row[2]<0)row[2]=Duration(t.cpuMainThreadFrameTime);
                        if(row[3]<0)row[3]=Duration(t.cpuRenderThreadFrameTime);
                        if(row[29]<0 && t.cpuMainThreadFrameTime>0 && t.cpuMainThreadPresentWaitTime>=0)
                            row[29]=(long)(t.cpuMainThreadPresentWaitTime*1000d);
                    }
                }
            }
            if(target!=Application.targetFrameRate || sync!=QualitySettings.vSyncCount || quality!=QualitySettings.GetQualityLevel() ||
                width!=Screen.width || height!=Screen.height)
            {
                ReadSettings();
                stream.Mark("Quality",$"{width}x{height} · Q{quality} · VSync {sync} · FPS {target}",scene);
            }
            row[30]=(Watch.GetTimestamp()-start)*1000000/Watch.Frequency;
            stream.Push(row);
        }

        void Update()
        {
            if(finishing){CheckWriter();return;}
            if(stream==null || Time.frameCount<=startedFrame+1)return;
            try
            {
                using(SampleMarker.Auto()) Frame();
                if(stream.Failed || stream.Count>=AtlasFrameStream.Limit || Time.realtimeSinceStartupAsDouble>=end)StopCapture();
            }
            catch(Exception ex)
            {
                Debug.LogWarning("[Atlas] Frame sampling stopped. "+ex.GetType().Name);
                LastFailed=true;
                StopCapture();
            }
        }

        // A stop request ends sampling immediately. Keep Running true until the
        // writer closes and atomically publishes the file, or reports a failure.
        public static void StopCapture()
        {
            if(!current || current.finishing)return;
            var item=current;
            item.EndSampling();
            if(item.stream==null){item.CheckWriter();return;}
#if UNITY_EDITOR
            // Pausing Play Mode stops MonoBehaviour.Update but should not stall a save.
            UnityEditor.EditorApplication.update+=item.CheckWriter;
#endif
        }

        void CheckWriter()
        {
            if(current!=this || stream!=null && !stream.Stopped)return;
            Close();
            Destroy(gameObject);
        }

        void EndSampling()
        {
            if(finishing)return;
            finishing=true;
            stream?.Finish();
            SceneManager.activeSceneChanged-=Changed;
            SceneManager.sceneLoaded-=Loaded;
            SceneManager.sceneUnloaded-=Unloaded;
            foreach(var item in counters)if(item.Recorder.Valid)item.Recorder.Dispose();
            counters.Clear();
        }

        void OnDestroy(){Close();}
        void OnApplicationQuit(){Close();}
        void Close()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.update-=CheckWriter;
#endif
            if(current!=this)return;
            current=null;
            EndSampling();
            if(stream==null)return;
            stream.Dispose();
            if(!stream.Completed || stream.Failed)LastFailed=true;
            if(stream.Completed)LastFile=stream.Destination;
            stream=null;
            if(LastFailed)Debug.LogWarning("[Atlas] Check incomplete performance capture.");
            else Debug.Log("[Atlas] Performance saved. "+Path.GetFileName(LastFile));
        }
    }
}
#endif
