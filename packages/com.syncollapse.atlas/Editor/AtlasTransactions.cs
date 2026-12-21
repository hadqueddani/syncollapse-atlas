using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;

namespace Syncollapse.Atlas
{
    internal static partial class AtlasChanges
    {
        internal static string Transactions=>Path.Combine(AtlasPaths.Folder,"transactions");
        static string Folder(Request q)=>Safe(Transactions,q.plan,q.kind=="apply"?"apply":"undo-"+q.id);
        static string Applied(Request q,string file)=>Safe(Transactions,q.plan,"apply",file);
        static string Response(Request q)=>Safe(AtlasPaths.Folder,"receipts",q.id+".json");
        static string Safe(params string[] parts)
        {
            string full=Path.GetFullPath(Path.Combine(parts));
            AtlasDocument.Local(full);
            return full;
        }
        static void WriteText(string file,string json)
        {
            byte[] data=Encoding.UTF8.GetBytes(json);
            Require(data.Length<=32*1024*1024);
            string temp=Safe(Path.GetDirectoryName(file),Guid.NewGuid().ToString("N")+".tmp");
            using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                stream.Write(data,0,data.Length);
                stream.Flush(true);
            }
            File.Move(temp,file);
        }
        static string ReadText(string file,long limit=33554432)
        {
            AtlasDocument.Local(file);
            using(var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read))
            {
                Require(stream.Length>0 && stream.Length<=limit);
                using(var reader=new StreamReader(stream,new UTF8Encoding(false,true)))return reader.ReadToEnd();
            }
        }
        static void Copy(string from,string dest,string hash)
        {
            AtlasDocument.Local(from);
            AtlasDocument.Local(dest);
            using(var input=new FileStream(from,FileMode.Open,FileAccess.Read,FileShare.Read))
            using(var output=new FileStream(dest,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                input.CopyTo(output);
                output.Flush(true);
            }
            Require(AtlasPaths.Hash(dest)==hash);
        }

        static Row Before(Request q,Item item)
        {
            var original=JsonUtility.FromJson<Row>(ReadText(Applied(q,item.guid+".done")));
            Require(original!=null && original.sameReferences && original.guid==item.guid &&
                original.path==item.path && original.metaHash==item.metaHash && original.sourceHash==item.sourceHash &&
                original.beforeHash==item.restoreHash && AtlasPaths.Hash(Applied(q,item.guid+".meta.bin"))==item.restoreHash);
            return original;
        }

        static void Backup(Request q,Row[] rows)
        {
            string home=Folder(q);
            Require(!Directory.Exists(home));
            long bytes=0,largest=0;
            foreach(var item in q.files)
            {
                var meta=new FileInfo(AtlasPaths.Asset(item.path+".meta"));
                bytes=checked(bytes+meta.Length+new FileInfo(AtlasPaths.Asset(item.path)).Length);
                largest=Math.Max(largest,meta.Length);
            }
            Require(new DriveInfo(Path.GetPathRoot(home)).AvailableFreeSpace>=checked(bytes+largest+16*1024*1024));
            Directory.CreateDirectory(home);
            WriteText(Safe(home,"request.json"),JsonUtility.ToJson(q));
            for(int i=0;i<q.files.Length;i++)
            {
                var item=q.files[i];
                Progress(item.path,i,q.files.Length,0);
                var source=Validate(item,item.metaHash);
                Require(rows[i].before==Settings(source,q.target) && rows[i].references.SequenceEqual(AtlasPaths.Direct(item.path)));
                Copy(AtlasPaths.Asset(item.path),Safe(home,item.guid+".source.bin"),item.sourceHash);
                Copy(AtlasPaths.Asset(item.path+".meta"),Safe(home,item.guid+".meta.bin"),item.metaHash);
                WriteText(Safe(home,item.guid+".before"),JsonUtility.ToJson(rows[i]));
            }
            WriteText(Safe(home,"ready"),q.id);
        }

        static void Restore(Item item,string current,string original,string file)
        {
            Require(Hex(current) && Hex(original) && AtlasPaths.Hash(file)==original);
            // Unity writes the asset GUID at the top level, separate from nested object references.
            var keys=File.ReadLines(file).Where(line=>line.StartsWith("guid:",StringComparison.Ordinal)).Take(2).ToArray();
            Require(keys.Length==1 && keys[0].Substring(5).Trim()==item.guid);
            var meta=AtlasPaths.Asset(item.path+".meta");
            var tmp=Safe(Path.GetDirectoryName(file),Guid.NewGuid().ToString("N")+".restore");
            Copy(file,tmp,original);
            Require(AtlasPaths.Hash(AtlasPaths.Asset(item.path))==item.sourceHash &&
                AssetDatabase.AssetPathToGUID(item.path)==item.guid && AtlasPaths.Hash(meta)==current);
            File.Replace(tmp,meta,null);
            AssetDatabase.ImportAsset(item.path,ImportAssetOptions.ForceSynchronousImport|ImportAssetOptions.ForceUpdate);
            Validate(item,original);
        }

        static int Errors(string path)
        {
#if UNITY_6000_0_OR_NEWER
            var log=AssetImporter.GetImportLog(path);
            if(log!=null && log.logEntries!=null)
                return log.logEntries.Count(e=>(e.flags & UnityEditor.AssetImporters.ImportLogFlags.Error)!=0);
#endif
            return 0;
        }

        static void Progress(string path,int i,int n,int phase)
        {
            if(!Application.isBatchMode && EditorUtility.DisplayCancelableProgressBar("SYNCOLLAPSE Atlas",
                (phase==0?L("Verifying backup","Verificando respaldo"):L("Reimporting","Reimportando"))+" · "+(i+1)+"/"+n+" · "+path,
                (phase+(float)i/n)*0.5f))throw new OperationCanceledException();
        }

        static void Finish(Request q,Row[] rows,string result)
        {
            var response=new Receipt { id=q.id,plan=q.plan,projectKey=q.projectKey,result=result,success=result=="ok",files=rows };
            string json=JsonUtility.ToJson(response);
            Directory.CreateDirectory(Path.GetDirectoryName(Response(q)));
            WriteText(Response(q),json);
        }

        internal static void Run(Review review,string confirmation)
        {
            var q=review.request;
            Envelope(q);
            Require(q.id==confirmation && !File.Exists(Response(q)) && !Directory.Exists(Folder(q)));
            var home=Folder(q);
            var rows=review.preview;
            var observed=new Dictionary<string,string>();
            int errors=0;
            void Monitor(string message,string stack,LogType type)
            {
                if(type==LogType.Error || type==LogType.Exception || type==LogType.Assert)errors++;
            }
            try
            {
                Backup(q,rows);
                for(int i=0;i<q.files.Length;i++)
                {
                    var item=q.files[i];
                    Progress(item.path,i,q.files.Length,1);
                    var row=rows[i];
                    var importer=Validate(item,item.metaHash);
                    Require(Settings(importer,q.target)==row.before && AtlasPaths.Direct(item.path).SequenceEqual(row.references));
                    bool apply=q.kind=="apply";
                    string preview=apply?Edit(importer,item,q.target,false):Before(q,item).before;
                    Require(preview==row.after && q.expires>DateTime.UtcNow.Ticks);
                    row.nativeBefore=Native(item.path);
                    WriteText(Safe(home,item.guid+".pending"),item.metaHash);
                    errors=0;
                    Application.logMessageReceived+=Monitor;
                    try
                    {
                        if(apply)Edit(importer,item,q.target,true);
                        else Restore(item,item.metaHash,item.restoreHash,Applied(q,item.guid+".meta.bin"));
                    }
                    finally
                    {
                        Application.logMessageReceived-=Monitor;
                        observed[item.guid]=AtlasPaths.Hash(AtlasPaths.Asset(item.path+".meta"));
                    }
                    row.metaHash=observed[item.guid];
                    Require(row.metaHash!=item.metaHash && (apply || row.metaHash==item.restoreHash));
                    importer=Validate(item,row.metaHash);
                    if(apply)Edit(importer,item,q.target,false,true);
                    row.after=Settings(importer,q.target);
                    row.importErrors=errors+Errors(item.path);
                    row.sameReferences=AtlasPaths.Direct(item.path).SequenceEqual(row.references);
                    row.nativeAfter=Native(item.path);
                    Require(row.importErrors==0 && row.sameReferences && row.after!=row.before);
                    WriteText(Safe(home,item.guid+".done"),JsonUtility.ToJson(row));
                }
                // A later reimport can trigger post-processors that affect earlier files.
                for(int i=0;i<q.files.Length;i++)
                {
                    Validate(q.files[i],rows[i].metaHash);
                    Require(AtlasPaths.Direct(rows[i].path).SequenceEqual(rows[i].references));
                }
                Finish(q,rows,"ok");
            }
            catch
            {
                bool reverted=RollBack(q,observed);
                if(!File.Exists(Response(q)))Finish(q,Array.Empty<Row>(),reverted?"rolledBack":"interrupted");
                throw;
            }
            finally
            {
                if(!Application.isBatchMode)EditorUtility.ClearProgressBar();
            }
        }

        static bool RollBack(Request q,Dictionary<string,string> observed)
        {
            string home=Folder(q);
            bool safe=true;
            foreach(var item in q.files.Reverse())
            {
                try
                {
                    if(!File.Exists(Safe(home,item.guid+".pending")))continue;
                    var row=JsonUtility.FromJson<Row>(ReadText(Safe(home,item.guid+".before")));
                    var current=AtlasPaths.Hash(AtlasPaths.Asset(item.path+".meta"));
                    if(current!=item.metaHash)
                    {
                        string expected;
                        if(!observed.TryGetValue(item.guid,out expected))
                            expected=JsonUtility.FromJson<Row>(ReadText(Safe(home,item.guid+".done"))).metaHash;
                        Require(expected==current);
                        Restore(item,current,item.metaHash,Safe(home,item.guid+".meta.bin"));
                    }
                    else AssetDatabase.ImportAsset(item.path,ImportAssetOptions.ForceUpdate|ImportAssetOptions.ForceSynchronousImport);
                    Validate(item,item.metaHash);
                    Require(row.beforeHash==item.metaHash && row.guid==item.guid && Errors(item.path)==0 &&
                        AtlasPaths.Direct(item.path).SequenceEqual(row.references));
                }
                catch { safe=false; }
            }
            return safe;
        }

        internal static void Recover(string file)
        {
            string full=Path.GetFullPath(file);
            Require(full.StartsWith(Transactions+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase));
            var q=JsonUtility.FromJson<Request>(ReadText(full,4194304));
            Envelope(q,true);
            Require(full==Safe(Folder(q),"request.json") && !File.Exists(Response(q)) &&
                ReadText(Safe(Folder(q),"ready"))==q.id);
            var list=q.files.Where(item=>File.Exists(Safe(Folder(q),item.guid+".pending"))).Select(item=>item.path).ToArray();
            if(!EditorUtility.DisplayDialog("SYNCOLLAPSE Atlas",
                L("An interrupted request was found. Restore only verified metadata with known current hashes?",
                    "Se encontró una solicitud interrumpida. ¿Restaurar solo metadatos verificados con un hash actual conocido?")+
                "\n"+q.id+"\n"+string.Join("\n",list),L("Restore","Restaurar"),L("Cancel","Cancelar")))return;
            bool ok=RollBack(q,new Dictionary<string,string>());
            Finish(q,Array.Empty<Row>(),ok?"rolledBack":"interrupted");
            Require(ok);
        }
    }
}
