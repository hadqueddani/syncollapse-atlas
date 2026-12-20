using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Syncollapse.Validation
{
    // Only for a disposable generator workspace. The shipped project already contains the authored scene.
    public static class RefineHarbor
    {
        const string Root="Assets/Harbor/";
        static Material ink, chalk, copper, marine, oak, glass;

        static Material Mat(string name)=>AssetDatabase.LoadAssetAtPath<Material>(Root+"Materials/"+name+".mat");
        static Transform Shape(Transform parent,string name,Vector3 position,Vector3 scale,Material material,
            PrimitiveType type=PrimitiveType.Cube)
        {
            var item=GameObject.CreatePrimitive(type);
            item.name=name;
            item.transform.SetParent(parent,false);
            item.transform.localPosition=position;
            item.transform.localScale=scale;
            item.GetComponent<Renderer>().sharedMaterial=material;
            var collider=item.GetComponent<Collider>();
            if(collider!=null) UnityEngine.Object.DestroyImmediate(collider);
            return item.transform;
        }

        static void Bar(Transform parent,string name,Vector3 a,Vector3 b,float radius,Material material)
        {
            var stick=Shape(parent,name,(a+b)/2,new Vector3(radius,(b-a).magnitude/2,radius),material,PrimitiveType.Cylinder);
            stick.localRotation=Quaternion.FromToRotation(Vector3.up,b-a);
        }

        static Vector3 Polar(float r,int i,int count,float y)
        {
            var a=i*Mathf.PI*2/count;
            return new Vector3(Mathf.Cos(a)*r,y,Mathf.Sin(a)*r);
        }

        public static void Apply()
        {
            if(!Application.isBatchMode || !File.Exists(".atlas-lab")) throw new InvalidOperationException();
            const string scenePath=Root+"Scenes/Signal Harbor.unity";
            const string towerPath=Root+"Prefabs/North Light.prefab";
            ink=Mat("Graphite"); chalk=Mat("Chalk"); marine=Mat("Marine"); copper=Mat("Copper"); oak=Mat("Weathered oak");
            glass=Mat("Lantern");
            var tower=PrefabUtility.LoadPrefabContents(towerPath);
            try
            {
                var t=tower.transform;
                if(t.Find("Gallery rail")!=null) throw new InvalidOperationException("Use the original generator output.");
                for(int i=0;i<12;i++)
                {
                    Bar(t,"Gallery rail",Polar(1.15f,i,12,6.3f),Polar(1.15f,i+1,12,6.3f),.047f,ink);
                    Bar(t,"Gallery rail",Polar(1.15f,i,12,6.09f),Polar(1.15f,i+1,12,6.09f),.027f,ink);
                }
                for(int i=0;i<8;i++)
                    Bar(t,"Lantern mullion",Polar(.64f,i,8,6.01f),Polar(.64f,i,8,7.04f),.049f,ink);
                for (int i=0;i<3;i++)
                {
                    var trim=new GameObject("Portlight "+(i+1)).transform;
                    trim.SetParent(t,false);
                    trim.localRotation=Quaternion.Euler(0,i==1 ? -71 : -13,0);
                    trim.localPosition=trim.localRotation*new Vector3(0,2.91f+i*.78f,-(.95f-i*.058f));
                    var frame=Shape(trim,"Iron surround",Vector3.zero,new Vector3(.325f,.05f,.325f),ink,PrimitiveType.Cylinder);
                    frame.localRotation=Quaternion.Euler(90,0,0);
                    var pane=Shape(trim,"Pane",new Vector3(0,0,-.05f),new Vector3(.218f,.015f,.218f),glass,PrimitiveType.Cylinder);
                    pane.localRotation=frame.localRotation;
                    Shape(trim,"Divider",new Vector3(0,0,-.07f),new Vector3(.035f,.24f,.02f),ink);
                }
                Shape(t,"Door frame",new Vector3(0,1.32f,-1.02f),new Vector3(.73f,1.38f,.16f),ink);
                Shape(t,"Threshold",new Vector3(0,1.98f,-1.13f),new Vector3(.84f,.07f,.22f),ink);
                Shape(t,"Door window",new Vector3(0,1.61f,-1.13f),new Vector3(.33f,.32f,.03f),glass);
                Shape(t,"Door handle",new Vector3(.2f,1.29f,-1.14f),Vector3.one*.09f,copper,PrimitiveType.Sphere);
                for(int i=0;i<6;i++)
                    Shape(t,"Stair",new Vector3(0,.06f+i*.12f,-2.39f+i*.208f),new Vector3(.88f,.12f+i*.12f,.25f),i==5?chalk:ink);
                for(int sign=-1;sign<=1;sign+=2)
                {
                    Bar(t,"Stair rail",new Vector3(sign*.44f,.56f,-2.42f),new Vector3(sign*.44f,1.22f,-1.34f),.05f,ink);
                    for(int i=0;i<=1;i++)
                        Bar(t,"Stair rail",new Vector3(sign*.44f,.1f,-2.42f+i*1.08f),new Vector3(sign*.44f,.56f+i*.66f,-2.42f+i*1.08f),.05f,ink);
                }
                var pivot=t.Find("Rotating prism");
                Shape(pivot,"Optic",new Vector3(0,0,.677f),new Vector3(.16f,.72f,.08f),chalk);
                PrefabUtility.SaveAsPrefabAsset(tower,towerPath);
            }
            finally { PrefabUtility.UnloadPrefabContents(tower); }

            var scene=EditorSceneManager.OpenScene(scenePath);
            var harbor=GameObject.Find("Signal Harbor").transform;
            harbor.Find("Tide").localScale=new Vector3(180,.5f,180);
            var water=Mat("Sound");
            water.mainTextureScale=new Vector2(12,12);
            water.color=new Color32(25,74,99,255);
            EditorUtility.SetDirty(water);
            var sun=GameObject.Find("Dusk sun").GetComponent<Light>();
            sun.transform.rotation=Quaternion.Euler(37,-57,0);
            sun.intensity=.84f;
            sun.color=new Color(1f,.86f,.68f);
            RenderSettings.ambientLight=new Color(.39f,.48f,.65f);
            var skiff=new GameObject("Pilot tender").transform;
            skiff.SetParent(harbor,false);
            skiff.localPosition=new Vector3(-2.9f,0,-5.2f);
            skiff.localRotation=Quaternion.Euler(0,-18,0);
            Shape(skiff,"Bow",new Vector3(0,.03f,0),new Vector3(2.8f,.65f,1.05f),marine,PrimitiveType.Sphere);
            Shape(skiff,"Gunwale",new Vector3(0,.22f,0),new Vector3(2.71f,.07f,1.02f),chalk,PrimitiveType.Cylinder);
            Shape(skiff,"Deck",new Vector3(0,.31f,0),new Vector3(2.41f,.036f,.86f),oak,PrimitiveType.Cylinder);
            Shape(skiff,"Cabin",new Vector3(.15f,.5f,0),new Vector3(.87f,.36f,.68f),chalk);
            Shape(skiff,"Windows",new Vector3(.15f,.79f,0),new Vector3(.85f,.27f,.66f),ink);
            Shape(skiff,"Canopy",new Vector3(.15f,.96f,0),new Vector3(1.08f,.12f,.81f),copper);
            for(int i=-1;i<=1;i++) Shape(skiff,"Window bars",new Vector3(.15f+i*.412f,.79f,0),new Vector3(.045f,.29f,.69f),chalk);
            Bar(skiff,"Antenna",new Vector3(-.22f,1,0),new Vector3(-.22f,1.62f,0),.045f,ink);
            Shape(skiff,"Pennant",new Vector3(-.42f,1.49f,0),new Vector3(.39f,.2f,.023f),copper);
            Shape(skiff,"Cabin light",new Vector3(.35f,1.09f,0),Vector3.one*.16f,glass,PrimitiveType.Sphere);
            for(int i=0;i<2;i++) Shape(skiff,"Fender",new Vector3(-.63f+i*1.25f,.12f,-.45f),new Vector3(.17f,.4f,.15f),ink,PrimitiveType.Sphere);
            for(int i=0;i<3;i++)
            {
                var crate=Shape(harbor,"Pier cargo",new Vector3(.63f+i*.52f,.46f,-1.14f),new Vector3(.49f,.48f,.48f),oak);
                crate.localRotation=Quaternion.Euler(0,i*8,0);
                for(int s=-1;s<=1;s+=2) Shape(crate,"Strap",new Vector3(.32f*s,0,0),new Vector3(.075f,1.014f,1.014f),ink);
            }
            for(int i=0;i<18;i++)
            {
                var a=i*.73f;
                var fleck=Shape(harbor,"Ripple",new Vector3(-1+Mathf.Cos(a)*(4.8f+i%3*.38f),-.088f,Mathf.Sin(a)*(4.9f+i%4*.42f)),new Vector3(.25f+(i%4)*.18f,.013f,.045f),chalk);
                fleck.localRotation=Quaternion.Euler(0,i%3*4,0);
            }
            Camera.main.transform.LookAt(new Vector3(.48f,2.64f,0));
            Camera.main.orthographicSize=6.84f;
            AssetDatabase.SaveAssets();
            if(!EditorSceneManager.SaveScene(scene,scenePath)) throw new IOException();
        }
    }
}
