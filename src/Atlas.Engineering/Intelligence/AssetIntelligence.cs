using System.IO.Enumeration;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using Atlas.Core;
using Atlas.Infrastructure;
using Atlas.Storage;

namespace Atlas.Engineering;

/// <summary>Combines the catalog, importer metadata, static keys and session evidence. Paths remain
/// logical keys throughout resolution. Neither custom resolvers nor external registrations perform I/O.</summary>
public sealed partial class AssetIntelligence(AtlasDatabase catalog,EngineeringStore store)
{
    public Task<UsageGraph> AnalyzeAsync(Project project,UsageOptions options,CancellationToken ct,
        IProgress<WorkProgress>? progress=null,bool force=false,long? includePerformance=null)=>Task.Run(()=>
    {
        ct.ThrowIfCancellationRequested();
        options.Check();
        Guard.Require(catalog.Get(project.Id) is {ScannedUtc:>0} current && current.Root==SafeFileSystem.Root(project.Root),"stale");
        var snapshot=catalog.Get(project.Id)!.ScannedUtc;
        var graph=new Resolver(catalog,store,project,options,ct,new ProgressGate(progress),includePerformance).Build(force);
        Guard.Require(catalog.Get(project.Id)?.ScannedUtc==snapshot,"stale");
        return graph;
    },ct);

    sealed partial class Resolver(AtlasDatabase db,EngineeringStore store,Project project,UsageOptions options,
        CancellationToken ct,ProgressGate gate,long? includePerformance)
    {
        const int NodeLimit=1_000_000,EdgeLimit=3_000_000,ObservationLimit=500_000;
        readonly List<UsageNode> nodes=[];
        readonly List<UsageObservation> observations=[];
        readonly Dictionary<string,UsageNode> paths=new(StringComparer.Ordinal);
        readonly Dictionary<string,UsageNode> insensitive=new(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string,List<UsageNode>> byGuid=new(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<(LoaderKind Kind,string Key),List<UsageNode>> aliases=[];
        readonly Dictionary<string,(UsageNode Node,AssemblyRules Rules)> assemblies=new(StringComparer.Ordinal);
        readonly Dictionary<UsageNode,ContentHints> manifests=[];
        readonly HashSet<(int Id,string Guid)> parsed=[];
        int edges,unresolved,gaps,reused;
        public UsageGraph Build(bool force)
        {
            gate.Report("usage",0,force:true);
            gaps=db.IncompleteSources(project.Id);
            foreach(var asset in db.Sources(project.Id,ct))
            {
                string path=asset.File.Path;
                if(!AssetRules.IsAsset(path) && !path.StartsWith("Packages/",StringComparison.Ordinal)
                    && !path.StartsWith("ProjectSettings/",StringComparison.Ordinal))continue;
                Insert(asset,false);
            }
            foreach(string external in options.External??[])
            {
                var key=Guard.Path(external);
                if(!paths.ContainsKey(key))Insert(new(new(key,0,0,AssetRules.Classify(key),Origin.Source),"",0,0),true);
            }
            ReadHints(force);
            foreach(var item in nodes)
            {
                ct.ThrowIfCancellationRequested();
                Enter(item);
            }
            Addresses();
            foreach(var item in nodes)
            {
                ct.ThrowIfCancellationRequested();
                if(!manifests.TryGetValue(item,out var manifest))continue;
                foreach(var hint in manifest.Hints)Resolve(item,hint);
            }
            foreach(var link in db.SourceLinks(project.Id,ct))
            {
                if(!paths.TryGetValue(link.Owner,out var item))continue;
                if(link.Editor)
                {
                    if(paths.TryGetValue(link.Value,out var target))
                        Connect(item,target,new(UsageSignal.AssetDatabase,"AssetDatabase",link.Stale?Confidence.Uncertain:Confidence.Confirmed),!link.Stale);
                    else if(link.Value.StartsWith("Assets/",StringComparison.Ordinal))Missing(item,link.Value,"AssetDatabase",0,null,!link.Stale);
                }
                else if(!ContentReferences.IsSettings(item.Path) && !parsed.Contains((item.Id,link.Value)))
                    Resolve(item,new(LoaderKind.Guid,"GUID",link.Value,0));
            }
            Sessions();
            gate.Report("usage",nodes.Count,nodes.Count,force:true);
            return new(project,options,nodes,paths,observations,edges,unresolved,gaps,reused,ct);
        }

        void Insert(SourceAsset source,bool external)
        {
            Guard.Require(nodes.Count<NodeLimit,"largeGraph");
            var item=new UsageNode(nodes.Count,source,external);
            nodes.Add(item);paths.Add(item.Path,item);
            if(!insensitive.TryAdd(item.Path,item))
            {
                Ambiguous(item,item.Path);Ambiguous(insensitive[item.Path],item.Path);
            }
            if(item.Guid!="")
            {
                if(!byGuid.TryGetValue(item.Guid,out var list))byGuid.Add(item.Guid,list=[]);
                if(list.Count>0)
                {
                    if(list.Count==1)Ambiguous(list[0],item.Guid);
                    Ambiguous(item,item.Guid);
                }
                list.Add(item);
            }
            if(source.File.ReadIssue!=null)
            {
                item.Gap=true;
                item.Note(new(UsageSignal.ReadGap,source.File.ReadIssue,Confidence.Uncertain));
                if(source.File.ReadIssue is not ("unsupported" or "binary"))gaps++;
            }
        }
        static void Ambiguous(UsageNode item,string reason)
        {
            if(!item.Ambiguous)item.Note(new(UsageSignal.Ambiguous,reason,Confidence.Uncertain));
            item.Ambiguous=true;
        }
        void Gap(UsageNode item,string reason)
        {
            if(!item.Gap)gaps++;
            item.Gap=true;item.Note(new(UsageSignal.ReadGap,reason,Confidence.Uncertain));
        }
        static bool Expected(Exception e)=>SafeFileSystem.Recoverable(e) || e is JsonException or XmlException or RegexMatchTimeoutException;
        void ReadHints(bool force)
        {
            Dictionary<string,string> shared=new(StringComparer.Ordinal);
            HashSet<string> collisions=[];
            using(var constants=new DerivedCache(store,project.Id,"literals-v1",force))
            {
                foreach(var item in nodes)
                {
                    ct.ThrowIfCancellationRequested();
                    if(item.External || item.File.Extension!=".cs")continue;
                    var f=item.File;
                    string stamp=$"{f.Bytes}/{f.ModifiedUtc}";
                    try
                    {
                        if(!constants.Get<KeyValuePair<string,string>[]>(item.Path,stamp,out var keys))
                        {
                            var code=ContentReferences.Script(project.Root,f);
                            keys=ScriptReferences.PublicLiterals(code,ct).Select(x=>KeyValuePair.Create(x.Name,x.Value)).Take(8193).ToArray();
                            Guard.Require(keys.Length<=8192,"largeGraph");
                            constants.Put(item.Path,stamp,keys);
                        }
                        foreach(var pair in keys)
                        {
                            if(!shared.TryAdd(pair.Key,pair.Value))collisions.Add(pair.Key);
                            Guard.Require(shared.Count<150_000,"largeGraph");
                        }
                    }
                    catch(Exception e) when(Expected(e)){Gap(item,"C#");}
                }
                constants.Complete();
            }
            foreach(var name in collisions)shared.Remove(name);
            string scriptTag=DerivedCache.Fingerprint(new { options.Symbols,options.Loaders,shared });
            using var cache=new DerivedCache(store,project.Id,"usage-v1",force);
            long work=0;
            foreach(var item in nodes)
            {
                ct.ThrowIfCancellationRequested();
                var a=item.Source;var f=item.File;
                gate.Report("usage",item.Id,nodes.Count,item.Path);
                if(item.External || !ContentReferences.Readable(f) && a.MetaModified==0)continue;
                var stamp=$"{f.Bytes}/{f.ModifiedUtc}/{a.MetaBytes}/{a.MetaModified}"+(f.Extension==".cs"?scriptTag:"");
                ContentHints manifest;
                if(!cache.Get(item.Path,stamp,out manifest))
                {
                    try{manifest=ContentReferences.Read(project.Root,a,options,shared,ct);}
                    catch(Exception e) when(Expected(e)){Gap(item,"Parser");continue;}
                    cache.Put(item.Path,stamp,manifest);
                }
                if(manifest.Partial)Gap(item,"Limit");
                work+=manifest.Hints.Length;
                Guard.Require(work<=EdgeLimit,"largeGraph");
                if(manifest.Hints.Length>0 || manifest.Assembly!=null || manifest.Bundle!="")manifests[item]=manifest;
                if(manifest.Assembly is {} asm)
                {
                    if(asm.Definition)Alias(LoaderKind.Assembly,asm.Name,item);
                    if(!assemblies.TryAdd(f.Folder,(item,asm)))Ambiguous(item,f.Folder);
                }
            }
            cache.Complete();
            reused=cache.Reused;
        }

        static bool Matches(string path,string[]? patterns)=>patterns!=null && patterns.Any(p=>
            FileSystemName.MatchesSimpleExpression(p,path,true));
        static string Key(LoaderKind kind,string name)=>kind is LoaderKind.Scene or LoaderKind.Resources or LoaderKind.Bundle?
            name.ToUpperInvariant():name;
        void Alias(LoaderKind kind,string key,UsageNode item)
        {
            if(key.Length==0)return;
            var k=(kind,Key(kind,key));
            if(!aliases.TryGetValue(k,out var list))aliases.Add(k,list=[]);
            if(list.Count==0 || list[^1]!=item)list.Add(item);
        }
        List<UsageNode>? Aliased(LoaderKind kind,string key)=>aliases.GetValueOrDefault((kind,Key(kind,key)));
        static void Mark(UsageNode item,UsageSignal signal,string detail,Confidence confidence=Confidence.Inferred,bool enable=true)
        {
            item.Note(new(signal,detail,confidence));
            if(enable && !item.Editor && !item.Conditional)item.EntryPoint=true;
        }
        void Connect(UsageNode from,UsageNode to,UsageProof proof,bool enabled)
        {
            Guard.Require(++edges<=EdgeLimit,"largeGraph");
            var edge=new UsageLink(from,to,proof,enabled);
            (from.Outputs??=[]).Add(edge);
            (to.Inputs??=[]).Add(edge);
            if(edge.Dynamic && enabled && !from.Editor && !from.Conditional)to.HasDynamic=true;
        }
        void Missing(UsageNode item,string key,string api,int line,long? fileId,bool active)
        {
            if(active)item.Missing=true;
            item.Note(new(active?UsageSignal.Missing:UsageSignal.Inactive,api+" · "+key,Confidence.Uncertain,line,fileId));
        }
    }
}
