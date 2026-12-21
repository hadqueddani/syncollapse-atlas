using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Syncollapse.Atlas
{
    /// <summary>Manual rendezvous. No background polling until a developer consents.
    /// The companion never executes a received filesystem command.</summary>
    public sealed class AtlasEditWindow : EditorWindow
    {
        const string Menu=AtlasPaths.Menu+"Optimization/Coordinate asset quarantine...";
        [Serializable]
        sealed class Request
        {
            public int version=0;
            public string id="",root="",task="";
            public long expires=0;
            public string[] paths=Array.Empty<string>();
        }
        static bool Es=>EditorPrefs.GetBool("Syncollapse.Atlas.Es",false);
        static string L(string en,string es)=>Es?es:en;
        static string Folder=>Path.Combine(AtlasPaths.Folder,"Edits");
        static FileStream lease;
        static string source,answer;
        static double deadline;
        Request pending;
        string file,proof;
        Vector2 scroll;

        [MenuItem(Menu,true)]static bool Enabled()=>AtlasPaths.Ready && lease==null;
        [MenuItem(Menu)]static void ShowReview()
        {
            var view=GetWindow<AtlasEditWindow>(false,"Atlas · Assets");
            view.minSize=new Vector2(375,330);
            view.ReadCurrent();
        }

        static bool Live(string path)
        {
            if(!File.Exists(path))return false;
            AtlasDocument.Local(path);
            try{using(File.Open(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None))return false;}
            catch(IOException){return true;}
        }

        static Request Inspect(string path,out string digest)
        {
            digest="";
            AtlasDocument.Local(path);
            if(!Live(path))throw new IOException();
            byte[] data;
            using(var stream=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite))
            {
                if(stream.Length<1 || stream.Length>256*1024)throw new InvalidDataException();
                using(var input=new BinaryReader(stream))data=input.ReadBytes((int)stream.Length);
            }
            var r=JsonUtility.FromJson<Request>(Encoding.UTF8.GetString(data));
            if(r==null || r.version!=1 || !Guid.TryParseExact(r.id,"N",out _) || Path.GetFileName(path)!=r.id+".request" ||
                r.root!=AtlasPaths.ProjectKey || r.expires<=DateTime.UtcNow.Ticks || r.expires>DateTime.UtcNow.AddMinutes(3).Ticks ||
                (r.task!="restore" && r.task!="quarantine") || r.paths==null ||
                r.paths.Length<2 || r.paths.Length>200 || r.paths.Length%2!=0)throw new InvalidDataException();
            for(int i=0;i<r.paths.Length;i+=2)
            {
                string key=r.paths[i];
                if(string.IsNullOrEmpty(key) || key.EndsWith(".meta",StringComparison.OrdinalIgnoreCase) ||
                    r.paths[i+1]!=key+".meta" || key.IndexOfAny(new[]{'\n','\r','\t'})>=0)throw new InvalidDataException();
                AtlasPaths.Asset(key);
                AtlasPaths.Asset(r.paths[i+1]);
            }
            digest=AtlasPaths.Hash(data);
            return r;
        }

        void ReadCurrent()
        {
            pending=null;
            AtlasDocument.Local(Folder);
            if(!Directory.Exists(Folder))return;
            int n=0;
            foreach(var path in Directory.EnumerateFiles(Folder,"*.request"))
            {
                if(++n>200)return;
                try
                {
                    pending=Inspect(path,out proof);
                    file=path;
                    return;
                }
                catch(Exception){ /* An inactive, invalid or expired request is never approved. */ }
            }
        }

        void OnGUI()
        {
            if(lease!=null)
            {
                EditorGUILayout.HelpBox(L("Atlas is editing. Leave the project idle. Automatic refresh will resume when the operation ends.",
                    "Atlas está trabajando. Deja el proyecto en reposo. La actualización automática volverá al terminar."),MessageType.Info);
                Repaint();return;
            }
            if(pending==null)
            {
                EditorGUILayout.HelpBox(L("Confirm a quarantine or restoration in Atlas first. Only a live request in this project is valid.",
                    "Confirma primero una cuarentena o una restauración en Atlas. Solo se acepta una solicitud activa para este proyecto."),MessageType.Info);
                if(GUILayout.Button(L("Check again","Volver a comprobar")))ReadCurrent();
                return;
            }
            EditorGUILayout.LabelField((pending.task=="restore"?L("Restore","Restaurar"):L("Quarantine","Cuarentena"))+
                "  ·  "+pending.id.Substring(0,8),EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(L("Match this code with Atlas. Allow a short pause of automatic imports. Do not edit or refresh the project during this operation.",
                "Compara este código con Atlas. Se pausará brevemente la importación automática. No edites ni actualices el proyecto durante la operación."),MessageType.Warning);
            scroll=EditorGUILayout.BeginScrollView(scroll);
            foreach(var path in pending.paths)EditorGUILayout.LabelField(path,EditorStyles.wordWrappedLabel);
            EditorGUILayout.EndScrollView();
            using(new EditorGUI.DisabledScope(!Enabled()))
            {
                if(GUILayout.Button(L("Approve this operation","Aprobar esta operación")))
                {
                    try{Begin(file,proof);}
                    catch(Exception){EditorUtility.DisplayDialog("Atlas",L("Request changed or expired. Retry in Atlas.",
                        "La solicitud cambió o caducó. Reintenta en Atlas."),"OK");}
                    pending=null;
                }
            }
        }

        static void Begin(string request,string expected)
        {
            if(!Enabled())throw new IOException();
            var data=Inspect(request,out string digest);
            if(digest!=expected)throw new IOException();
            source=request;
            answer=Path.Combine(Folder,data.id+".ready");
            AtlasDocument.Local(answer);
            EditorApplication.LockReloadAssemblies();
            try{AssetDatabase.DisallowAutoRefresh();}
            catch{EditorApplication.UnlockReloadAssemblies();throw;}
            try
            {
                deadline=EditorApplication.timeSinceStartup+120;
                lease=new FileStream(answer,FileMode.CreateNew,FileAccess.Write,FileShare.Read);
                var bytes=Encoding.ASCII.GetBytes(digest);
                lease.Write(bytes,0,bytes.Length);
                lease.Flush(true);
                EditorApplication.update+=Poll;
                EditorApplication.quitting+=End;
                AssemblyReloadEvents.beforeAssemblyReload+=End;
            }
            catch{Release();throw;}
        }

        static void Poll()
        {
            try{if(AtlasPaths.Ready && EditorApplication.timeSinceStartup<deadline && Live(source))return;}
            catch(Exception){ /* Always resume on loss of the desktop peer. */ }
            End();
        }
        static void End()
        {
            if(lease==null)return;
            Release();
            EditorApplication.delayCall+=()=>{if(AtlasPaths.Ready)AssetDatabase.Refresh();};
        }
        static void Release()
        {
            EditorApplication.update-=Poll;
            EditorApplication.quitting-=End;
            AssemblyReloadEvents.beforeAssemblyReload-=End;
            bool owned=lease!=null;
            try
            {
                lease?.Dispose();
                lease=null;
                if(owned && File.Exists(answer)){AtlasDocument.Local(answer);File.Delete(answer);}
            }
            finally
            {
                try{AssetDatabase.AllowAutoRefresh();}
                finally{EditorApplication.UnlockReloadAssemblies();}
            }
        }
    }
}
