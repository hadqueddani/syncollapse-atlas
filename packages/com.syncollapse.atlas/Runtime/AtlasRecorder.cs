#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.IO;
using System.Linq;
using System.Globalization;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Profiling;
using Unity.Profiling;
using static Syncollapse.Atlas.AtlasDocument;

namespace Syncollapse.Atlas
{
    // No Player recording without both a development build and the explicit launch argument.
    public sealed class AtlasRecorder : MonoBehaviour
    {
        static AtlasRecorder active;
        AtlasDocument file;
        ProfilerRecorder frameAlloc,graphics;
        double started,next,finish;
        int index;
        bool objects;
        public static bool Running => active!=null;

#if !UNITY_EDITOR && DEVELOPMENT_BUILD
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Requested()
        {
            var args=Environment.GetCommandLineArgs();
            int start=Array.IndexOf(args,"-atlas-record-seconds");
            if(start<0 || start+1>=args.Length || !int.TryParse(args[start+1],out int seconds) || seconds<1 || seconds>3600 ||
               !Debug.isDebugBuild || string.IsNullOrEmpty(Application.persistentDataPath)) return;
            Begin(Path.Combine(Application.persistentDataPath,"SyncollapseAtlas"),seconds,args.Contains("-atlas-inventory"));
        }
#endif
        public static void Begin(string folder,int seconds,bool includeObjects)
        {
            if (!Application.isPlaying || Running || seconds<1 || seconds>3600) return;
            try
            {
                active=new GameObject("Atlas local capture").AddComponent<AtlasRecorder>();
                DontDestroyOnLoad(active.gameObject);
                active.Open(folder,seconds,includeObjects);
            }
            catch (Exception ex) { Fail(ex); }
        }

        static ProfilerRecorder Counter(string name)
        {
            try { return ProfilerRecorder.StartNew(ProfilerCategory.Memory,name); }
            catch (Exception) { return default; }
        }

        void Open(string folder,int seconds,bool includeObjects)
        {
            objects=includeObjects;
            frameAlloc=Counter("GC Allocated In Frame");
            graphics=Counter("Gfx Used Memory");
            started=Time.realtimeSinceStartupAsDouble;
            finish=started+seconds;
            next=started+1d;
            file=new AtlasDocument(folder,"session",Object("kind","header","schema","atlas.session","version",1,
                "utc",DateTime.UtcNow.Ticks,"platform",Application.platform.ToString(),"origin",Application.isEditor?"Editor":"DevelopmentPlayer",
                "label",Application.productName,"configuration",Application.isEditor?"Play Mode":"Development",
                "unity",Application.unityVersion,"options",objects?"1 Hz + object inventory":"1 Hz","buildId",Application.buildGUID));
            Sample(objects);
        }

        static object Read(ProfilerRecorder recorder) => recorder.Valid && recorder.Count>0 && recorder.LastValue>=0 ? (object)recorder.LastValue:null;
        static object Positive(long bytes) => bytes>0?(object)bytes:null;
        static string Clean(string value) => new string((value??"").Where(c=>!char.IsControl(c) && !(c>=0x202a && c<=0x202e)
            && !(c>=0x2066 && c<=0x2069)).Take(480).ToArray());

        void Sample(bool snapshot)
        {
            long millis=(long)((Time.realtimeSinceStartupAsDouble-started)*1000);
            file.Add(Object("kind","sample","index",index,"elapsedMs",millis,"frame",Time.frameCount,
                "scene",Clean(SceneManager.GetActiveScene().name),
                "usedBytes",Positive(Profiler.GetTotalAllocatedMemoryLong()),
                "reservedBytes",Positive(Profiler.GetTotalReservedMemoryLong()),
                "managedBytes",Positive(Profiler.GetMonoUsedSizeLong()),"graphicsBytes",Read(graphics),
                "gcFrameBytes",Read(frameAlloc),"collections",GC.CollectionCount(0),"inventory",snapshot));
            if(snapshot)
            {
                Record<Texture>(); Record<Mesh>();
#if ATLAS_AUDIO
                Record<AudioClip>();
#endif
#if ATLAS_ANIMATION
                Record<AnimationClip>();
#endif
            }
            ++index;
        }

        void Record<T>() where T:UnityEngine.Object
        {
            foreach (var o in Resources.FindObjectsOfTypeAll<T>())
            {
                if (!o) continue;
                long bytes=Profiler.GetRuntimeMemorySizeLong(o);
                if (bytes<=0) continue;
                string path="";
#if UNITY_EDITOR
                path=UnityEditor.AssetDatabase.GetAssetPath(o);
                if (path==null || !(path.StartsWith("Assets/",StringComparison.Ordinal) ||
                        path.StartsWith("Packages/",StringComparison.Ordinal))) path="";
#endif
                file.Add(Object("kind","object","index",index,"id",o.GetInstanceID().ToString(CultureInfo.InvariantCulture),
                    "type",o.GetType().Name,"name",Clean(o.name),"path",path,"nativeBytes",bytes));
            }
        }

        void Update()
        {
            if(file==null)return;
            try
            {
                double now=Time.realtimeSinceStartupAsDouble;
                if(now>=finish) StopCapture();
                else if(now>=next)
                {
                    Sample(false);
                    next=now+1;
                }
            }
            catch(Exception ex) { Fail(ex); }
        }

        void OnApplicationQuit() { if(active==this) StopCapture(); }

        public static void Snapshot()
        {
            try { if(Running && active.file!=null) active.Sample(true); }
            catch(Exception ex){ Fail(ex); }
        }

        public static void StopCapture()
        {
            var recorder=active;
            if (!recorder || recorder.file==null)return;
            try
            {
                recorder.Sample(recorder.objects);
                recorder.file.Complete();
                Debug.Log("[Atlas] Memory session saved. "+Path.GetFileName(recorder.file.Destination));
            }
            catch(Exception ex){ Debug.LogWarning("[Atlas] Session unavailable. "+ex.GetType().Name); }
            finally { recorder.Close(); Destroy(recorder.gameObject); }
        }

        static void Fail(Exception error)
        {
            if (active!=null)
            {
                var recorder=active;
                recorder.Close();
                Destroy(recorder.gameObject);
            }
            Debug.LogWarning("[Atlas] Capture interrupted. "+error.GetType().Name);
        }

        void OnDestroy(){ Close(); }
        void Close()
        {
            if(active==this)active=null;
            frameAlloc.Dispose();
            graphics.Dispose();
            if(file!=null){ file.Dispose(); file=null; }
        }
    }
}
#endif
