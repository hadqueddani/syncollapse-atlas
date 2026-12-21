using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Rendering;
using SignalHarbor;

// Only copied into an isolated UnityLab project by Test-AdvancedUnity.ps1.
public static partial class AdvancedLab
{
    const string RunScene = "Assets/Harbor/Scenes/Marker Run.unity";
    const string Marker = "Assets/Harbor/Resources/Signal/Marker.prefab";

    public static void Expand()
    {
        Check();
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
        if (File.Exists(Marker) && File.Exists(RunScene)) { VerifyRoute(); return; }
        if (File.Exists(Marker) || File.Exists(RunScene)) throw new IOException("Partial route assets detected.");
        var root = new GameObject("Marker");
        var group = root.AddComponent<LODGroup>();
        LOD Level(string name,float fraction)
        {
            var source = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Harbor/Markers/"+name+".obj");
            var model = (GameObject)PrefabUtility.InstantiatePrefab(source);
            model.transform.SetParent(root.transform,false);
            var renderers = model.GetComponentsInChildren<MeshRenderer>(true);
            var bounds = renderers[0].bounds;
            foreach (var part in renderers)
            {
                bounds.Encapsulate(part.bounds);
                if (part.sharedMaterials.Any(m=>!m)) throw new InvalidOperationException("Missing material.");
            }
            Debug.Log($"[Atlas voyage] {name} bounds {bounds} with {renderers.Length} renderers.");
            if (bounds.size.y<4 || bounds.size.y>4.5f)throw new InvalidOperationException("Unexpected vertical axis.");
            return new LOD(fraction,renderers);
        }
        group.SetLODs(new[] {Level("Breakwater",.28f),Level("Nearshore",.022f)});
        group.RecalculateBounds();
        PrefabUtility.SaveAsPrefabAsset(root,Marker,out bool saved);
        if (!saved) throw new IOException("Could not serialize marker.");
        UnityEngine.Object.DestroyImmediate(root);

        var fog = new Color(.72f,.81f,.91f);
        RenderSettings.ambientMode=AmbientMode.Flat;
        RenderSettings.ambientLight=new Color(.49f,.55f,.69f);
        RenderSettings.fog=true;
        RenderSettings.fogColor=fog;
        RenderSettings.fogMode=FogMode.ExponentialSquared;
        RenderSettings.fogDensity=.017f;
        var sun = new GameObject("West light").AddComponent<Light>();
        sun.type=LightType.Directional;
        sun.color=new Color(1f,.875f,.72f);
        sun.intensity=1.35f;
        sun.shadows=LightShadows.Soft;
        sun.transform.rotation=Quaternion.Euler(34,32,0);
        RenderSettings.sun=sun;

        var camera = new GameObject("Pilot").AddComponent<Camera>();
        camera.gameObject.tag="MainCamera";
        camera.clearFlags=CameraClearFlags.SolidColor;
        camera.backgroundColor=fog;
        camera.transform.position=new Vector3(-.85f,2.17f,-6f);
        camera.transform.rotation=Quaternion.Euler(6,-13,0);
        camera.fieldOfView=52;
        camera.farClipPlane=250;
        camera.gameObject.AddComponent<AudioListener>();
        camera.gameObject.AddComponent<MarkerRun>();

        void Block(string name,string finish,Vector3 at,Vector3 scale)
        {
            var box=GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name=name;
            UnityEngine.Object.DestroyImmediate(box.GetComponent<Collider>());
            box.transform.position=at;
            box.transform.localScale=scale;
            var surface=AssetDatabase.LoadAssetAtPath<Material>("Assets/Harbor/Materials/"+finish+".mat");
            if (!surface)throw new InvalidDataException(finish);
            box.GetComponent<MeshRenderer>().sharedMaterial=surface;
        }
        Block("Channel","Marine",new Vector3(0,-.5f,48),new Vector3(360,1,320));
        for(int i=0;i<12;i++)
        {
            float height=4+Mathf.Sin(i*2)*2;
            float x=(i%2==0?-1:1)*(31+Mathf.Cos(i)*5);
            Block("Cliffs","Slate",new Vector3(x,0,8+10*i),new Vector3(22,height,28));
            Block("Cape","Chalk",new Vector3(x+2,height*.5f-.25f,8+10*i),new Vector3(13,.75f,24));
        }
        for(int i=0;i<8;i++)
            Block("Dike","Chalk",new Vector3((i-4)*10,0,76+4*Mathf.Sin(i)),new Vector3(14,6+5*Mathf.Cos(i*2),15));
        if(!EditorSceneManager.SaveScene(scene,RunScene)) throw new IOException("Could not save scene.");
        EditorBuildSettings.scenes = new[]{Primary,Secondary,RunScene}.Select(x=>new EditorBuildSettingsScene(x,true)).ToArray();
        AssetDatabase.SaveAssets();
        VerifyRoute();
    }

    public static void Paint()
    {
        Check();
        VerifyRoute();
        const string folder="Assets/Harbor/Markers/";
        foreach(var name in new[]{"Breakwater","Nearshore"})
        {
            var key=folder+name+".obj";
            var importer=(ModelImporter)AssetImporter.GetAtPath(key);
            importer.materialImportMode=ModelImporterMaterialImportMode.ImportStandard;
            importer.SaveAndReimport();
            var mesh=AssetDatabase.LoadAssetAtPath<GameObject>(key);
            foreach(var m in mesh.GetComponentInChildren<MeshRenderer>().sharedMaterials)
            {
                string materialPath=folder+m.name+".mat";
                var surface=AssetDatabase.LoadAssetAtPath<Material>(materialPath);
                if(!surface)
                {
                    surface=new Material(Shader.Find("Standard")){name=m.name,color=m.color};
                    surface.SetFloat("_Glossiness",m.name=="Solar"?.63f:.29f);
                    if(m.name=="Cobalt")
                        surface.mainTexture=AssetDatabase.LoadAssetAtPath<Texture2D>(folder+"Waterline.png");
                    AssetDatabase.CreateAsset(surface,materialPath);
                }
                importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material),m.name),surface);
            }
            importer.SaveAndReimport();
            foreach(var m in AssetDatabase.LoadAssetAtPath<GameObject>(key).GetComponentInChildren<MeshRenderer>().sharedMaterials)
            {
                Debug.Log("[Atlas paint] "+m.name+" "+m.color+" · "+(m.mainTexture?m.mainTexture.name:"plain"));
                if(!AssetDatabase.GetAssetPath(m).EndsWith(".mat") || (m.name=="Cobalt")!=(m.mainTexture!=null))
                    throw new InvalidDataException("Incomplete model remap.");
            }
        }
        EditorSceneManager.OpenScene(RunScene);
        var channel=GameObject.Find("Channel").GetComponent<MeshRenderer>();
        var shader=AssetDatabase.LoadAssetAtPath<Shader>(folder+"Channel.shader");
        if(!shader || !shader.isSupported || ShaderUtil.ShaderHasError(shader))throw new InvalidDataException("Invalid wave shader.");
        var paint=AssetDatabase.LoadAssetAtPath<Material>(folder+"Channel.mat");
        if(!paint)
        {
            paint=new Material(shader){name="Channel"};
            AssetDatabase.CreateAsset(paint,folder+"Channel.mat");
        }
        channel.sharedMaterial=paint;
        RenderSettings.sun.intensity=.97f;
        RenderSettings.ambientLight=new Color(.34f,.41f,.5f);
        RenderSettings.fogDensity=.024f;
        EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
        EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
        AssetDatabase.SaveAssets();
        Preview();
    }

    public static void VerifyRoute()
    {
        Check();
        EditorSceneManager.OpenScene(RunScene);
        var asset=AssetDatabase.LoadAssetAtPath<GameObject>(Marker);
        var lods=asset.GetComponent<LODGroup>().GetLODs();
        if (lods.Length!=2 || lods.Any(x=>x.renderers.Length==0 || x.renderers.Any(r=>!r)))
            throw new InvalidDataException("Incomplete nested marker.");
        var entries=EditorBuildSettings.scenes.Where(s=>s.enabled).Select(s=>s.path);
        if (!entries.SequenceEqual(new[]{Primary,Secondary,RunScene}))throw new InvalidDataException("Scene ordering.");
        var target=Camera.main.GetComponent<MarkerRun>();
        if(!target || target.route!=0)throw new InvalidDataException("Route");
        var dependencies=AssetDatabase.GetDependencies(Marker);
        if(!dependencies.Any(d=>d.EndsWith("/Breakwater.obj")) || !dependencies.Any(d=>d.EndsWith("/Nearshore.obj")))
            throw new InvalidDataException("Missing marker dependency.");
        Debug.Log("[Atlas voyage] Nested model references: "+string.Join(" · ",dependencies));
        File.WriteAllText(".expanded",string.Join("\n",dependencies));
    }
}
