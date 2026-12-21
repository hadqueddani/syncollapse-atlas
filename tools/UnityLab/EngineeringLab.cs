using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Syncollapse.Atlas;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// This generator is never shipped as part of the sample. It only accepts isolated Atlas lab copies.
public static class EngineeringLab
{
    const string Base = "Assets/Harbor/Station";
    const string Harbor = "Assets/Harbor/Scenes/Signal Harbor.unity";
    const string Station = "Assets/Harbor/Scenes/Tidal Station.unity";
    static void Check()
    {
        string root=Directory.GetParent(Application.dataPath).FullName;
        if(!Application.isBatchMode || !File.Exists(Path.Combine(root,".atlas-lab-only")) ||
           !root.Replace('\\','/').Contains("/artifacts/UnityLab/") || !File.Exists(Harbor) || Application.unityVersion!="6000.3.8f1")
            throw new InvalidOperationException("A fresh Signal Harbor lab copy is required.");
    }

    // Test the same code called by the review window, without adding any unattended entry point to the package.
    public static void Review()
    {
        Check();
        string root=Directory.GetParent(Application.dataPath).FullName;
        string folder=Path.Combine(Directory.GetParent(root).FullName,"Review120");
        string[] selected=File.ReadAllLines(Path.Combine(folder,"active.txt"));
        if(selected.Length!=2 || selected[0]!=Path.GetFileName(selected[0]) || !Guid.TryParseExact(selected[1],"N",out _) ||
            !selected[0].EndsWith("-"+selected[1]+".json",StringComparison.Ordinal))
            throw new InvalidDataException("Unexpected test request.");
        string file=Path.Combine(folder,selected[0]);
        string text=File.ReadAllText(file);
        if(!text.Contains("Assets/Harbor/Station/"))throw new InvalidOperationException();
        var change=typeof(AtlasInventory).Assembly.GetType("Syncollapse.Atlas.AtlasChanges",true);
        var flags=System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic;
        var review=change.GetMethod("Read",flags).Invoke(null,new object[]{file});
        change.GetMethod("Run",flags).Invoke(null,new[]{review,selected[1]});
        Debug.Log("[AtlasLab] Verified request "+selected[1]);
        AtlasInventory.ExportBatch();
    }

    public static void BuildBundles()
    {
        Check();
        var directory=Path.Combine(Directory.GetParent(Application.dataPath).Parent.FullName,
            "Bundles-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss"));
        if(Directory.Exists(directory))throw new IOException("Output already exists.");
        Directory.CreateDirectory(directory);
        var map=new[]{
            new AssetBundleBuild {assetBundleName="harbor-textures.bundle",assetNames=new[]{Base+"/Tidal chart.png",Base+"/Sounding marks.png"}},
            new AssetBundleBuild {assetBundleName="harbor-models.bundle",assetNames=new[]{Base+"/Sounding grid.mat",Base+"/Sounding grid.obj"}},
            new AssetBundleBuild {assetBundleName="harbor-audio.bundle",assetNames=new[]{Base+"/Depth bell.wav",Base+"/Coastal music.wav"}}
        };
        var target=BuildTarget.StandaloneWindows64;
        var manifest=BuildPipeline.BuildAssetBundles(directory,map,BuildAssetBundleOptions.ChunkBasedCompression,target);
        var path=AtlasBundles.Export(manifest,directory,target,map);
        Debug.Log("[AtlasLab] Built AssetBundles "+Path.GetFileName(path));

        // DTO contract test only. Does not emulate loading the optional package.
        var textures=new {Name="shore.bundle",FileSize=900UL,LoadPath="https://example.invalid/bundles/?discard=true",
            Files=new[]{new { Assets=new[]{new { AssetPath=Base+"/Tidal chart.png"} } } } };
        var models=new {Name="grid.bundle",FileSize=1300UL,LoadPath="{UnityEngine.AddressableAssets.Addressables.RuntimePath}/grid.bundle",
            Dependencies=new[]{textures},Files=new[]{new {OtherAssets=new[]{new {AssetPath=Base+"/Tidal chart.png"}}}}};
        var layout=new { BuildTarget="StandaloneWindows64",PackageVersion="fixture",Groups=new[]{new { Name="Synthetic",Bundles=new object[]{textures,models}}} };
        var write=typeof(AtlasBundles).GetMethod("WriteLayout",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic);
        var sample=(string)write.Invoke(null,new object[]{layout,DateTime.UtcNow.Ticks,true});
        if(File.ReadAllText(sample).Contains("discard"))throw new InvalidDataException("A remote URL leaked.");
        Debug.Log("[AtlasLab] Synthetic layout "+Path.GetFileName(sample));
    }

    public static void Generate()
    {
        Check();
        if(Directory.Exists(Base) || File.Exists(Station)) throw new InvalidOperationException("Use a fresh project.");
        Directory.CreateDirectory(Base);
        MakeTexture("Tidal chart",4096,512);
        MakeTexture("Sounding marks",512,256);
        Sound("Coastal music",32,22050);
        Sound("Depth bell",0.7,48000);
        Model("Channel grid",10);
        Model("Sounding grid",64);
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        var map=ConfigureTexture("Tidal chart",4096,true);
        var marks=ConfigureTexture("Sounding marks",512,false);
        var music=ConfigureAudio("Coastal music",AudioClipLoadType.DecompressOnLoad);
        var bell=ConfigureAudio("Depth bell",AudioClipLoadType.Streaming);
        if(!AssetDatabase.CopyAsset(Harbor,Station))throw new IOException("Scene copy failed.");
        Scene scene=EditorSceneManager.OpenScene(Station,OpenSceneMode.Single);
        var camera=UnityEngine.Object.FindFirstObjectByType<Camera>();
        if(camera)
        {
            camera.transform.position=new Vector3(9f,7.5f,-11f);
            camera.transform.LookAt(new Vector3(0,2.5f,0));
        }
        var terminal=new GameObject("Tide station");
        var audio=terminal.AddComponent<AudioSource>();
        audio.clip=music;
        audio.loop=true;
        audio.volume=0.09f;
        var alert=new GameObject("Buoy bell");
        alert.AddComponent<AudioSource>().clip=bell;
        var shader=Shader.Find("Unlit/Texture");
        for(int i=0;i<2;i++)
        {
            string key=i==0?"Channel grid":"Sounding grid";
            string path=Base+"/"+key+".obj";
            var importer=(ModelImporter)AssetImporter.GetAtPath(path);
            importer.isReadable=i==1;
            importer.meshCompression=ModelImporterMeshCompression.Off;
            importer.SaveAndReimport();
            var material=new Material(shader);
            material.mainTexture=i==0?marks:map;
            AssetDatabase.CreateAsset(material,Base+"/"+key+".mat");
            var temp=PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(path)) as GameObject;
            temp.transform.position=new Vector3(i==0?-3:3,1.6f,-1.8f);
            temp.transform.localScale=Vector3.one*1.1f;
            foreach(var mesh in temp.GetComponentsInChildren<MeshRenderer>()) mesh.sharedMaterial=material;
        }
        var monitor=new RenderTexture(640,360,24,RenderTextureFormat.ARGB32){antiAliasing=4,name="Watch monitor"};
        AssetDatabase.CreateAsset(monitor,Base+"/Watch monitor.renderTexture");
        var preview=new GameObject("Station monitor");
        var observer=preview.AddComponent<Camera>();
        observer.enabled=false;
        observer.targetTexture=monitor;
        preview.transform.position=new Vector3(5,3,-4);
        preview.transform.LookAt(new Vector3(0,3,0));
        if(!EditorSceneManager.SaveScene(scene,Station)) throw new IOException("Save failed.");
        EditorBuildSettings.scenes=new[]{new EditorBuildSettingsScene(Harbor,true),new EditorBuildSettingsScene(Station,true)};
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[AtlasLab] Station ready.");
        AtlasInventory.ExportBatch();
        AtlasExport.ExportBatch();
    }

    static void MakeTexture(string name,int width,int height)
    {
        var image=new Texture2D(width,height,TextureFormat.RGBA32,false);
        var pixels=new Color32[width*height];
        for(int x=0;x<width;x++)
        for(int y=0;y<height;y++)
        {
            float a=x*2*Mathf.PI/width, b=y/(float)height;
            float tide=0.5f+0.19f*Mathf.Sin(a*4)+0.081f*Mathf.Sin(a*7+1.1f)+0.04f*Mathf.Cos(a*11);
            bool scale=y%(height/8)==0 || x%(width/24)==0 || y<16 && x%16==0;
            pixels[x+width*y]=Mathf.Abs(b-tide)<0.007f?new Color32(242,196,112,255):
                scale?new Color32(97,139,154,255):b<tide?new Color32(24,85,99,255):new Color32(10,32,45,255);
        }
        image.SetPixels32(pixels);
        image.Apply();
        File.WriteAllBytes(Base+"/"+name+".png",image.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(image);
    }

    static Texture2D ConfigureTexture(string name,int size,bool raw)
    {
        string path=Base+"/"+name+".png";
        var texture=(TextureImporter)AssetImporter.GetAtPath(path);
        texture.maxTextureSize=size;
        texture.npotScale=TextureImporterNPOTScale.None;
        texture.isReadable=raw;
        texture.mipmapEnabled=true;
        texture.textureCompression=raw?TextureImporterCompression.Uncompressed:TextureImporterCompression.Compressed;
        var settings=texture.GetPlatformTextureSettings("Standalone");
        settings.name="Standalone";
        settings.overridden=true;
        settings.maxTextureSize=size;
        settings.format=raw?TextureImporterFormat.RGBA32:TextureImporterFormat.DXT1;
        texture.SetPlatformTextureSettings(settings);
        texture.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    static void Sound(string name,double length,int rate)
    {
        int frames=(int)(length*rate);
        using(var output=new BinaryWriter(File.Open(Base+"/"+name+".wav",FileMode.CreateNew)))
        {
            output.Write(Encoding.ASCII.GetBytes("RIFF"));output.Write(36+frames*2);
            output.Write(Encoding.ASCII.GetBytes("WAVEfmt "));output.Write(16);output.Write((short)1);
            output.Write((short)1);output.Write(rate);output.Write(rate*2);output.Write((short)2);output.Write((short)16);
            output.Write(Encoding.ASCII.GetBytes("data"));output.Write(frames*2);
            double[] notes={146.83,220.0,277.18,329.63,246.94,220,185,164.81};
            for(int i=0;i<frames;i++)
            {
                double t=i/(double)rate,f=length<1?880:notes[(int)(t/2)%8],phase=2*Math.PI*f*t;
                double level=length<1?Math.Sin(Math.PI*t/length)*Math.Exp(-6*t):Math.Pow(Math.Sin(Math.PI*t/2),2);
                output.Write((short)(level*5500*(Math.Sin(phase)+0.32*Math.Sin(phase*2)+0.1*Math.Cos(phase*3))));
            }
        }
    }

    static AudioClip ConfigureAudio(string name,AudioClipLoadType load)
    {
        string path=Base+"/"+name+".wav";
        var importer=(AudioImporter)AssetImporter.GetAtPath(path);
        var settings=importer.defaultSampleSettings;
        settings.loadType=load;settings.compressionFormat=AudioCompressionFormat.Vorbis;
        importer.defaultSampleSettings=settings;
        importer.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<AudioClip>(path);
    }

    static void Model(string name,int cells)
    {
        using(var w=new StreamWriter(Base+"/"+name+".obj",false,new UTF8Encoding(false)))
        {
            w.WriteLine("o Station");
            for(int y=0;y<=cells;y++)
            for(int x=0;x<=cells;x++)
            {
                double u=x/(double)cells,v=y/(double)cells,z=Math.Sin(u*13)*Math.Cos(v*8)*0.032;
                w.WriteLine(FormattableString.Invariant($"v {2*u-1:0.00000} {v:0.00000} {z:0.00000}"));
                w.WriteLine(FormattableString.Invariant($"vt {u:0.00000} {v:0.00000}"));
            }
            for(int y=0;y<cells;y++)
            for(int x=0;x<cells;x++)
            {
                int i=1+x+y*(cells+1),j=i+cells+1;
                w.WriteLine($"f {i}/{i} {j}/{j} {j+1}/{j+1} {i+1}/{i+1}");
            }
        }
    }

    public static void BuildBoth()
    {
        Check();
        PlayerSettings.companyName="SYNCOLLAPSE";
        PlayerSettings.productName="Signal Harbor Lab";
        PlayerSettings.runInBackground=true;
        PlayerSettings.fullScreenMode=FullScreenMode.Windowed;
        Build("Harbor",new[]{Harbor});
        Build("Station",new[]{Harbor,Station});
        AtlasExport.ExportBatch();
        AtlasInventory.ExportBatch();
    }

    static void Build(string label,string[] scenes)
    {
        var directory=Path.Combine(Directory.GetParent(Application.dataPath).Parent.FullName,
            "Players-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+label);
        if(Directory.Exists(directory))throw new IOException("Output already exists.");
        Directory.CreateDirectory(directory);
        var report=AtlasBuilds.Run(new BuildPlayerOptions
        {
            locationPathName=Path.Combine(directory,label+".exe"), scenes=scenes, target=BuildTarget.StandaloneWindows64,
            options=BuildOptions.Development|BuildOptions.DetailedBuildReport
        });
        var summary=report.summary;
        Debug.Log("[AtlasLab] "+label+" "+summary.result+" bytes="+summary.totalSize+" files="+report.GetFiles().Length+
            " containers="+report.packedAssets.Length+" time="+summary.totalTime);
        if(summary.result!=BuildResult.Succeeded)throw new InvalidOperationException("Build failed.");
    }
}
