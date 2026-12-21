using System;
using System.IO;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEditor;
using static Syncollapse.Atlas.AtlasDocument;

namespace Syncollapse.Atlas
{
    public enum AtlasDelivery { Unknown, Local, Remote }

    public static class AtlasBundles
    {
        const string Layout=AtlasPaths.Menu+"Build/Export Addressables layout...";
        // Manifest, explicit mapping and delivery information come from the calling build script.
        // A file on the build host is not proof that it ships with the player.
        public static string Export(AssetBundleManifest manifest,string output,BuildTarget platform,
            AssetBundleBuild[] mapping=null,IDictionary<string,AtlasDelivery> delivery=null)
        {
            if(!manifest)throw new ArgumentNullException(nameof(manifest));
            string root=Path.GetFullPath(output);
            Local(root);
            if(!Directory.Exists(root))throw new DirectoryNotFoundException();
            var index=mapping?.ToDictionary(b=>b.assetBundleName+(string.IsNullOrEmpty(b.assetBundleVariant)?"":"."+b.assetBundleVariant),
                b=>b.assetNames,StringComparer.OrdinalIgnoreCase);
            string header=Object("kind","header","schema","atlas.build","version",1,"utc",DateTime.UtcNow.Ticks,
                "platform",platform.ToString(),"origin","Bundles","unity",Application.unityVersion,"project",AtlasPaths.Project,
                "label",new DirectoryInfo(root).Name,"configuration","AssetBundleManifest");
            using(var doc=new AtlasDocument(AtlasPaths.Folder,"bundles",header))
            {
                foreach(var original in manifest.GetAllAssetBundles())
                {
                    var key=AtlasPaths.Key(original);
                    if(key==""){doc.Issues++; continue;}
                    var file=Path.GetFullPath(Path.Combine(root,key));
                    Local(file);
                    if(!File.Exists(file)){doc.Issues++;continue;}
                    var position=AtlasDelivery.Unknown;
                    if(delivery!=null)delivery.TryGetValue(original,out position);
                    var info=new FileInfo(file);
                    long size=info.Length,stamp=info.LastWriteTimeUtc.Ticks;
                    var fingerprint=AtlasPaths.Hash(file);
                    info.Refresh();
                    if(info.Length!=size || info.LastWriteTimeUtc.Ticks!=stamp)throw new IOException("AssetBundle changed during export.");
                    doc.Add(Object("kind","bundle","path",key,"bytes",size,"role","AssetBundle","location",position.ToString(),
                        "fingerprint",fingerprint));
                    string[] members;
                    if(index==null || !index.TryGetValue(original,out members))
                        members=AssetDatabase.GetAssetPathsFromAssetBundle(original);
                    foreach(var path in (members??Array.Empty<string>()).Distinct())Member(doc,key,path);
                    foreach(var dependency in manifest.GetDirectDependencies(original))Link(doc,key,dependency);
                }
                doc.Complete();
                return doc.Destination;
            }
        }

        static void Member(AtlasDocument doc,string key,string value)
        {
            string path=AtlasPaths.Key(value);
            if(!(path.StartsWith("Assets/",StringComparison.Ordinal) || path.StartsWith("Packages/",StringComparison.Ordinal)))
                doc.Issues++;
            else doc.Add(Object("kind","member","path",path,"container",key));
        }
        static void Link(AtlasDocument doc,string key,string value)
        {
            string other=AtlasPaths.Key(value);
            if(other=="")doc.Issues++;
            else doc.Add(Object("kind","requires","path",key,"target",other));
        }

        static Type AddressablesType()=>AppDomain.CurrentDomain.GetAssemblies()
            .Where(a=>a.GetName().Name=="Unity.Addressables.Editor")
            .Select(a=>a.GetType("UnityEditor.AddressableAssets.Build.Layout.BuildLayout",false)).FirstOrDefault(t=>t!=null);
        [MenuItem(Layout,true)]static bool Available()=>AtlasPaths.Ready && AddressablesType()!=null;
        [MenuItem(Layout)] static void SelectLayout()
        {
            string file=EditorUtility.OpenFilePanel("Addressables · Build Layout",Path.Combine(AtlasPaths.Root,"Library"),"");
            if(string.IsNullOrEmpty(file))return;
            try
            {
                var report=Addressables(file);
                EditorUtility.RevealInFinder(report);
            }
            catch(Exception e){Debug.LogWarning("[Atlas] Addressables layout not supported. "+e.GetType().Name);}
        }
        // Bind only the official package's public BuildLayout API. No assembly or package loading.
        public static string Addressables(string path)
        {
            path=Path.GetFullPath(path);
            Local(path);
            string extension=Path.GetExtension(path).ToLowerInvariant();
            if((extension!=".json" && extension!=".txt") || new FileInfo(path).Length>256L*1024*1024)
                throw new InvalidDataException("Unsupported layout size or format.");
            var t=AddressablesType()??throw new NotSupportedException("Addressables is not loaded.");
            var open=t.GetMethod("Open",BindingFlags.Public|BindingFlags.Static,null,new[]{typeof(string),typeof(bool),typeof(bool)},null);
            var close=t.GetMethod("Close",Type.EmptyTypes);
            if(open==null || close==null)throw new NotSupportedException();
            var input=open.Invoke(null,new object[]{path,true,true});
            if(input==null)throw new InvalidDataException();
            try {return WriteLayout(input,File.GetLastWriteTimeUtc(path).Ticks,false);}
            finally {close.Invoke(input,null);}
        }

        static object Field(object o,string name)
        {
            if(o==null)return null;
            const BindingFlags flags=BindingFlags.Public|BindingFlags.Instance;
            return o.GetType().GetField(name,flags)?.GetValue(o)??o.GetType().GetProperty(name,flags)?.GetValue(o);
        }
        static string Text(object o,string name)=>Field(o,name)?.ToString()??"";
        static IEnumerable<object> Rows(object o,string name)=>(Field(o,name) as IEnumerable)?.Cast<object>()??Enumerable.Empty<object>();

        internal static string WriteLayout(object input,long fallback,bool synthetic)
        {
            var started=Field(input,"BuildStart");
            bool dated=started is DateTime start && start.Kind!=DateTimeKind.Unspecified && start.Year>1970;
            string target=Text(input,"BuildTarget");
            string header=Object("kind","header","schema","atlas.build","version",1,"origin","Addressables",
                "utc",dated?((DateTime)started).ToUniversalTime().Ticks:fallback,
                "platform",target.Length==0?"Unknown":target,"unity",Text(input,"UnityVersion"),"project",AtlasPaths.Project,
                "label","Addressables · "+Text(input,"PackageVersion"),"configuration","BuildLayout",
                "options",dated?"BuildStart":"LayoutFileTime","synthetic",synthetic);
            using(var doc=new AtlasDocument(AtlasPaths.Folder,"addressables",header))
            {
                var seen=new HashSet<string>();
                foreach(var group in Rows(input,"Groups"))
                    foreach(var bundle in Rows(group,"Bundles"))WriteBundle(doc,bundle,Text(group,"Name"),seen);
                foreach(var bundle in Rows(input,"BuiltInBundles"))WriteBundle(doc,bundle,"Built-in",seen);
                if(seen.Count==0)throw new InvalidDataException();
                doc.Complete();
                return doc.Destination;
            }
        }

        static void WriteBundle(AtlasDocument doc,object bundle,string group,HashSet<string> seen)
        {
            string key=AtlasPaths.Key(Text(bundle,"Name"));
            var size=Field(bundle,"FileSize");
            if(key=="" || size==null || !seen.Add(key)){doc.Issues++;return;}
            string location="Unknown", url=Text(bundle,"LoadPath");
            if(Uri.TryCreate(url,UriKind.Absolute,out var uri) && (uri.Scheme=="http" || uri.Scheme=="https"))
                location="Remote";
            else if(url.StartsWith("{UnityEngine.AddressableAssets.Addressables.RuntimePath}",StringComparison.Ordinal)
                    || url.StartsWith("{UnityEngine.Application.streamingAssetsPath}",StringComparison.Ordinal))location="Local";
            // Never serialize endpoints, query strings, credentials or profile variables.
            string hash=Text(bundle,"Hash");
            if(hash.Length!=32 || hash.All(c=>c=='0') || !hash.All(Uri.IsHexDigit))hash="";
            if(group.Length>512 || group.Any(char.IsControl) || group.Contains("://")){doc.Issues++;group="";}
            var raw=Field(bundle,"UncompressedFileSize");
            doc.Add(Object("kind","bundle","path",key,"bytes",Convert.ToInt64(size),
                "rawBytes",raw!=null?(object)Convert.ToInt64(raw):null,"role","Addressables","group",group,
                "location",location,"fingerprint",hash));
            var added=new HashSet<string>();
            foreach(var file in Rows(bundle,"Files"))
                foreach(var member in Rows(file,"Assets").Concat(Rows(file,"OtherAssets")))
                {
                    string path=Text(member,"AssetPath");
                    if(added.Add(path))Member(doc,key,path);
                }
            foreach(var next in Rows(bundle,"Dependencies"))Link(doc,key,Text(next,"Name"));
        }
    }
}
