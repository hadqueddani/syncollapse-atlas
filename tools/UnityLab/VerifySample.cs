using System;
using System.IO;
using System.Linq;
using SignalHarbor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
namespace Syncollapse.Validation
{
    public static class VerifySample
    {
        public static void Run()
        {
            if (!Application.isBatchMode || !File.Exists(".atlas-sample-validation")) throw new InvalidOperationException();
            if (UnityEditor.PackageManager.PackageInfo.GetAllRegisteredPackages().Any(p => p.name == "com.syncollapse.atlas"))
                throw new InvalidOperationException("Companion must be absent in the clean demo.");
            VerifyScene("Signal Harbor","Harbor.png");
            VerifyScene("Tidal Station","Station.png");
        }

        static void VerifyScene(string name,string file)
        {
            var scene = EditorSceneManager.OpenScene("Assets/Harbor/Scenes/"+name+".unity");
            var beacon = UnityEngine.Object.FindFirstObjectByType<HarborBeacon>();
            var camera = Camera.main;
            if (!scene.IsValid() || beacon == null || beacon.lantern == null || beacon.beam == null ||
                beacon.signal == null || camera == null) throw new InvalidOperationException("Scene links were not restored.");
            var renderers = UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None);
            if (renderers.Length < 60 || renderers.Any(r => r.sharedMaterial == null || r.sharedMaterial.shader == null))
                throw new InvalidOperationException("Missing surface or geometry.");
            int broken=0;
            foreach (var root in scene.GetRootGameObjects())
                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                    broken += GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject);
            if (broken > 0) throw new InvalidOperationException("Missing scripts");
            if(name=="Tidal Station")
            {
                var station=AssetDatabase.GetDependencies(scene.path,true);
                if(!station.Contains("Assets/Harbor/Station/Tidal chart.png") ||
                    !station.Contains("Assets/Harbor/Station/Depth bell.wav") ||
                    !station.Contains("Assets/Harbor/Station/Sounding grid.obj") ||
                    !station.Contains("Assets/Harbor/Station/Watch monitor.renderTexture"))
                    throw new InvalidOperationException("Station dependencies incomplete.");
            }
            Debug.Log("[Atlas] Sample verified without companion. "+name+" renderers " + renderers.Length + ", missing scripts " + broken);
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) return;
            var output = new RenderTexture(1600,1000,24,RenderTextureFormat.ARGB32);
            output.antiAliasing=4;
            var bitmap = new Texture2D(output.width,output.height,TextureFormat.RGB24,false);
            var previous = RenderTexture.active;
            try
            {
                camera.targetTexture=output;
                camera.Render();
                RenderTexture.active=output;
                bitmap.ReadPixels(new Rect(0,0,output.width,output.height),0,0);
                bitmap.Apply();
                File.WriteAllBytes(file,bitmap.EncodeToPNG());
            }
            finally
            {
                camera.targetTexture=null;
                RenderTexture.active=previous;
                UnityEngine.Object.DestroyImmediate(bitmap);
                UnityEngine.Object.DestroyImmediate(output);
            }
        }
    }
}
