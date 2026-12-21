using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Syncollapse.Atlas
{
    // Opt-in, per project. The callback never imports assets and the files stay outside Assets.
    public sealed class AtlasImports : AssetPostprocessor
    {
        const string TogglePath=AtlasPaths.Menu+"Automation/Report asset imports";
        const int Limit=4096;
        const int MaxChars=100000;
        static string Setting=>"Syncollapse.Atlas.Imports."+AtlasPaths.ProjectKey;
        static bool scheduled,overflow;
        static readonly HashSet<string> Pending=new HashSet<string>(StringComparer.Ordinal);
        static int chars;

        [MenuItem(TogglePath,true)]
        static bool Validate(){Menu.SetChecked(TogglePath,Enabled);return true;}
        [MenuItem(TogglePath)]
        static void Toggle(){Enabled=!Enabled;Menu.SetChecked(TogglePath,Enabled);}

        public static bool Enabled
        {
            get=>EditorPrefs.GetBool(Setting,false);
            set=>EditorPrefs.SetBool(Setting,value);
        }

        [Serializable] sealed class Batch
        {
            public string schema="atlas.imports";
            public int version=1;
            public string project;
            public string unity;
            public long utc;
            public string[] paths;
            public bool overflow;
        }

        static void OnPostprocessAllAssets(string[] importedAssets,string[] deletedAssets,
            string[] movedAssets,string[] movedFromAssetPaths)
        {
            try
            {
                if(!Enabled || BuildPipeline.isBuildingPlayer)return;
                foreach(string path in importedAssets)
                {
                    if(!path.StartsWith("Assets/",StringComparison.Ordinal) || path!=AtlasPaths.Key(path))continue;
                    if(Pending.Count>=Limit || chars+path.Length>MaxChars){overflow=true;break;}
                    if(Pending.Add(path))chars+=path.Length;
                }
                if(Pending.Count==0 || scheduled)return;
                if(Application.isBatchMode)Flush();
                else { scheduled=true;EditorApplication.delayCall+=Flush; }
            }
            catch(Exception ex){Debug.LogWarning("[Atlas] Import event skipped. "+ex.GetType().Name);}
        }

        static void Flush()
        {
            scheduled=false;
            try
            {
                if(!Enabled || Pending.Count==0)return;
                var now=DateTime.UtcNow;
                var record=new Batch {project=AtlasPaths.Project,unity=Application.unityVersion,utc=now.Ticks,
                    overflow=overflow,paths=new List<string>(Pending).ToArray()};
                string directory=Path.Combine(AtlasPaths.Folder,"imports");
                AtlasDocument.Local(directory);
                Directory.CreateDirectory(directory);
                AtlasDocument.Local(directory);
                int slot=SessionState.GetInt(Setting+".slot",0)&15;
                SessionState.SetInt(Setting+".slot",(slot+1)&15);
                string final=Path.Combine(directory,"batch-"+slot.ToString("D2")+".json");
                AtlasDocument.Local(final);
                // Replace only files from our own ring, never an unrelated file in the cache.
                if(File.Exists(final))
                {
                    if(new FileInfo(final).Length>1024*1024)throw new InvalidDataException();
                    var old=JsonUtility.FromJson<Batch>(File.ReadAllText(final));
                    if(old==null || old.schema!="atlas.imports" || old.version!=1 || old.paths==null)
                        throw new InvalidDataException();
                }
                string staging=final+"."+Guid.NewGuid().ToString("N")+".pending";
                using(var stream=new FileStream(staging,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                using(var writer=new StreamWriter(stream,new UTF8Encoding(false)))
                    writer.Write(JsonUtility.ToJson(record));
                try
                {
                    if(File.Exists(final))File.Replace(staging,final,null);
                    else File.Move(staging,final);
                }
                finally{if(File.Exists(staging))File.Delete(staging);}
            }
            catch(Exception ex){Debug.LogWarning("[Atlas] Import event skipped. "+ex.GetType().Name);}
            finally{Pending.Clear();chars=0;overflow=false;}
        }
    }
}
