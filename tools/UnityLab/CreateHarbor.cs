using System;
using System.IO;
using SignalHarbor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Syncollapse.Validation
{
    public static class CreateHarbor
    {
        const string Base = "Assets/Harbor/";
        static Material sea, ink, sand, white, blue, brass, light, stone;
        static float y;

        public static void Create()
        {
            if (!Application.isBatchMode || !File.Exists(".atlas-lab")) throw new InvalidOperationException("Dedicated Atlas test fixture required.");
            if (File.Exists(Base + "Scenes/Signal Harbor.unity")) throw new IOException("Use a fresh workspace.");
            foreach (var dir in new[] { "Scenes","Materials","Textures","Prefabs","Audio","Reference" })
                Directory.CreateDirectory(Base + dir);
            MakeTexture();
            MakeAudio();
            File.WriteAllText(Base + "Reference/Beacon notes.txt",
                "Signal Harbor\n\nScene → North Light → HarborBeacon → Signal pair\n\nUse the Dependencies view to follow the signal path. The two tide charts are intentionally identical to exercise duplicate detection. Keep distinct GUIDs.\n");
            AssetDatabase.Refresh();
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            sea = Surface("Sound",0x245B75);
            sea.mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(Base + "Textures/Tide.png");
            sea.mainTextureScale = new Vector2(3,3);
            ink = Surface("Graphite",0x203044);
            sand = Surface("Weathered oak",0xAF7954);
            white = Surface("Chalk",0xE8E1D4);
            blue = Surface("Marine",0x2B65A4);
            brass = Surface("Copper",0xDC784D);
            light = Surface("Lantern",0xFFE7A4);
            light.EnableKeyword("_EMISSION"); light.SetColor("_EmissionColor", new Color(1.1f,.75f,.26f));
            stone = Surface("Slate",0x68778B);
            var harbor = new GameObject("Signal Harbor").transform;
            Shape("Tide",PrimitiveType.Cube,harbor,new Vector3(0,-.35f,0),new Vector3(45,.5f,45),sea);
            Shape("Breakwater",PrimitiveType.Cylinder,harbor,new Vector3(-1,-.35f,0),new Vector3(8,.55f,8),stone);
            var tower = new GameObject("North Light");
            y = 0;
            Drum(tower,"Foot",2.85f,.5f,ink);
            Drum(tower,"Foundation",2.48f,.52f,white);
            for (int i=0;i<6;i++) Drum(tower,"Tower course " + i,2.16f - i*.118f,.78f,i%2==0?white:brass);
            Drum(tower,"Walkway",2.55f,.17f,ink);
            for (int i=0;i<12;i++)
            {
                float a = i*Mathf.PI/6;
                Shape("Rail",PrimitiveType.Cylinder,tower.transform,new Vector3(Mathf.Cos(a)*1.15f,y+.22f,Mathf.Sin(a)*1.15f),
                    new Vector3(.038f,.24f,.038f),ink);
            }
            Drum(tower,"Lamp housing",1.48f,.15f,blue);
            Drum(tower,"Glass",1.28f,1,light);
            Drum(tower,"Cap",1.6f,.18f,ink);
            Drum(tower,"Crown",1.1f,.2f,brass);
            Drum(tower,"Finial",.18f,.55f,ink);
            Shape("Door",PrimitiveType.Cube,tower.transform,new Vector3(0,1.32f,-1.05f),new Vector3(.6f,1.25f,.14f),blue);
            var pivot = new GameObject("Rotating prism").transform;
            pivot.SetParent(tower.transform);
            pivot.localPosition = Vector3.up * (y-1.46f);
            var beam = new GameObject("Beacon").AddComponent<Light>();
            beam.transform.SetParent(pivot,false);
            beam.transform.localPosition=Vector3.forward*.72f;
            beam.type=LightType.Spot;
            beam.spotAngle=34;
            beam.range=18;
            beam.color=new Color(1,.8f,.5f);
            beam.intensity=4;
            var beacon = tower.AddComponent<HarborBeacon>();
            beacon.lantern = pivot;
            beacon.beam = beam;
            beacon.signal = AssetDatabase.LoadAssetAtPath<AudioClip>(Base + "Audio/Signal pair.wav");
            Save(tower,"North Light",harbor,new Vector3(-1,.2f,0));
            var buoy = new GameObject("Channel buoy");
            y=0;
            Drum(buoy,"Float",.76f,.25f,brass);
            Drum(buoy,"Band",.47f,.38f,white);
            Drum(buoy,"Top",.36f,.28f,brass);
            Drum(buoy,"Signal",.12f,.2f,light);
            Save(buoy,"Channel buoy",harbor,new Vector3(4,-.12f,3));
            var buoyPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(Base + "Prefabs/Channel buoy.prefab");
            for(int i=0;i<3;i++)
            {
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(buoyPrefab,harbor);
                instance.transform.localPosition=new Vector3(5+i*.6f,-.13f,.5f-i*2.6f);
                PrefabUtility.RecordPrefabInstancePropertyModifications(instance.transform);
            }
            for(int i=0;i<22;i++)
            {
                float a=i*2*Mathf.PI/22;
                var rock=Shape("Boulder",PrimitiveType.Cube,harbor,new Vector3(-1+3.8f*Mathf.Cos(a),.03f,3.8f*Mathf.Sin(a)),
                    new Vector3(.9f,.56f+(i%5)*.13f,1.32f),i%4==0?ink:stone);
                rock.localRotation=Quaternion.Euler(i%3*8f,-a*Mathf.Rad2Deg,12);
            }
            for(int i=0;i<16;i++)
            {
                Shape("Pier plank",PrimitiveType.Cube,harbor,new Vector3(1.6f+i*.31f,.74f,-1.1f),new Vector3(.288f,.16f,1.32f),sand);
                if (i%5==0)
                    for(int s=-1;s<=1;s+=2) Shape("Pile",PrimitiveType.Cylinder,harbor,new Vector3(1.6f+i*.31f,.22f,-1.1f+s*.53f),new Vector3(.16f,.83f,.16f),ink);
            }
            var sun=new GameObject("Dusk sun").AddComponent<Light>();
            sun.type=LightType.Directional;
            sun.transform.rotation=Quaternion.Euler(46, -34, 0);
            sun.color=new Color(1f,.90f,.82f);
            sun.intensity=1.2f; sun.shadows=LightShadows.Soft;
            RenderSettings.ambientMode=UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight=new Color(.46f,.55f,.68f);
            var camera=new GameObject("Harbor view").AddComponent<Camera>();
            camera.tag="MainCamera";
            camera.transform.position=new Vector3(12,10,-17);
            camera.transform.LookAt(new Vector3(.8f,2.8f,0));
            camera.orthographic=true; camera.orthographicSize=6.6f;
            camera.clearFlags=CameraClearFlags.SolidColor;
            camera.backgroundColor=new Color(.1f,.22f,.35f);
            camera.gameObject.AddComponent<AudioListener>();
            AssetDatabase.SaveAssets();
            var scenePath=Base + "Scenes/Signal Harbor.unity";
            if(!EditorSceneManager.SaveScene(scene,scenePath)) throw new IOException("Scene save failed.");
            EditorBuildSettings.scenes=new[]{new EditorBuildSettingsScene(scenePath,true)};
            AssetDatabase.SaveAssets();
            Debug.Log("[Atlas] Created Signal Harbor with " + AssetDatabase.GetDependencies(scenePath, true).Length + " referenced paths.");
        }

        static void Save(GameObject original, string name, Transform parent, Vector3 position)
        {
            var prefab=PrefabUtility.SaveAsPrefabAsset(original,Base+"Prefabs/"+name+".prefab");
            UnityEngine.Object.DestroyImmediate(original);
            var instance=(GameObject)PrefabUtility.InstantiatePrefab(prefab,parent);
            instance.transform.localPosition=position;
            PrefabUtility.RecordPrefabInstancePropertyModifications(instance.transform);
        }
        static Material Surface(string name,int rgb)
        {
            var shader=Shader.Find("Standard");
            if (shader==null) throw new InvalidOperationException("The sample requires the built-in render pipeline.");
            var mat=new Material(shader){name=name,color=new Color32((byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb,255)};
            mat.SetFloat("_Glossiness",.2f);
            AssetDatabase.CreateAsset(mat,Base+"Materials/"+name+".mat");
            return mat;
        }
        static Transform Shape(string label,PrimitiveType type,Transform parent,Vector3 position,Vector3 size,Material mat)
        {
            var item=GameObject.CreatePrimitive(type); item.name=label;
            item.transform.SetParent(parent,false); item.transform.localPosition=position; item.transform.localScale=size;
            item.GetComponent<Renderer>().sharedMaterial=mat;
            return item.transform;
        }
        static void Drum(GameObject parent,string label,float diameter,float height,Material mat)
        {
            Shape(label,PrimitiveType.Cylinder,parent.transform,Vector3.up*(y+height*.5f),new Vector3(diameter,height*.5f,diameter),mat);
            y+=height;
        }
        static void MakeTexture()
        {
            const int n=512;
            var image=new Texture2D(n,n,TextureFormat.RGBA32,false);
            var pixels=new Color32[n*n];
            for(int j=0;j<n;j++) for(int i=0;i<n;i++)
            {
                double x=i*2*Math.PI/n, z=j*2*Math.PI/n;
                var wave=Math.Sin(z*12+1.2*Math.Sin(x*3))+.65*Math.Cos(x*5+Math.Sin(z*4))+.4*Math.Cos(z*19+x*7);
                byte level=(byte)(134+Math.Floor((wave+2.1)*4)*6);
                pixels[j*n+i]=new Color32(level,(byte)(level+14),(byte)(level+19),255);
            }
            image.SetPixels32(pixels); image.Apply();
            var bytes=image.EncodeToPNG();
            File.WriteAllBytes(Base+"Textures/Tide.png",bytes);
            File.WriteAllBytes(Base+"Reference/Tide reference.png",bytes);
            UnityEngine.Object.DestroyImmediate(image);
        }
        static void MakeAudio()
        {
            const int rate=44100, count=rate*2;
            using(var writer=new BinaryWriter(File.Create(Base+"Audio/Signal pair.wav")))
            {
                writer.Write("RIFF".ToCharArray()); writer.Write(36+count*2); writer.Write("WAVEfmt ".ToCharArray());
                writer.Write(16); writer.Write((short)1); writer.Write((short)1); writer.Write(rate);
                writer.Write(rate*2); writer.Write((short)2); writer.Write((short)16); writer.Write("data".ToCharArray()); writer.Write(count*2);
                for(int i=0;i<count;i++)
                {
                    double t=(double)i/rate, s=t%1.0, f=t<1?349.23:523.25;
                    double envelope=Math.Min(1,s*65)*Math.Exp(-s*5.5);
                    double tone=Math.Sin(2*Math.PI*f*s)+.24*Math.Sin(2*Math.PI*f*2.005*s);
                    writer.Write((short)(8500*envelope*tone));
                }
            }
        }
    }
}
