using Atlas.Core;

namespace Atlas.Engineering;

public sealed partial class AssetIntelligence
{
    sealed partial class Resolver
    {
        void Enter(UsageNode item)
        {
            var f=item.File;string path=f.Path;
            item.Ignore=Matches(path,options.Exclude);
            if(item.Ignore)item.Note(new(UsageSignal.Excluded,path,Confidence.Confirmed));
            if(item.External){Mark(item,UsageSignal.External,path);return;}
            if(path.Contains("/Editor/",StringComparison.OrdinalIgnoreCase) ||
                path.Contains("/Editor Default Resources/",StringComparison.OrdinalIgnoreCase))
            {
                item.Editor=true;
                item.Note(new(UsageSignal.Editor,"Editor",Confidence.Confirmed));
            }
            if(f.Kind==AssetKind.Script)
            {
                var folder=f.Folder;
                while(folder!="")
                {
                    if(!assemblies.TryGetValue(folder,out var found)){folder=RelativePath.Parent(folder);continue;}
                    var (owner,asm)=found;
                    if(!asm.Definition)
                    {
                        var defs=asm.Name.StartsWith("GUID:",StringComparison.OrdinalIgnoreCase)?
                            byGuid.GetValueOrDefault(asm.Name[5..]):Aliased(LoaderKind.Assembly,asm.Name);
                        if(defs is {Count:1} && manifests.TryGetValue(defs[0],out var def) && def.Assembly!=null)
                            (owner,asm)=(defs[0],def.Assembly);
                        else item.Conditional=true;
                    }
                    item.Assembly=asm.Name;
                    if(asm.EditorOnly)item.Editor=true;
                    if(!asm.Active(options))
                    {
                        item.Conditional=true;
                        item.Note(new(UsageSignal.Inactive,asm.Name,Confidence.Inferred,Constraint:
                            string.Join(", ",asm.Include.Concat(asm.Exclude.Select(x=>"!"+x)).Concat(asm.Symbols))));
                    }
                    if(owner!=item)Connect(item,owner,new(UsageSignal.Assembly,asm.Name),!item.Conditional);
                    break;
                }
                Mark(item,UsageSignal.Code,item.Assembly!=""?item.Assembly:item.Editor?"Assembly-CSharp-Editor":"Assembly-CSharp");
            }
            if(path.StartsWith("ProjectSettings/",StringComparison.Ordinal))Mark(item,UsageSignal.Settings,f.Name,enable:!ContentReferences.IsSettings(path));
            else if(path is "Packages/manifest.json" or "Packages/packages-lock.json" || f.Name=="package.json")
                Mark(item,UsageSignal.Package,f.Name);
            if(f.Kind==AssetKind.Plugin || path.Contains("/Plugins/",StringComparison.OrdinalIgnoreCase))Mark(item,UsageSignal.Plugin,"Plugins");
            if(f.Kind==AssetKind.Scene)
            {
                Alias(LoaderKind.Scene,Path.GetFileNameWithoutExtension(path),item);
                Alias(LoaderKind.Scene,path[..^f.Extension.Length],item);
                if(path.StartsWith("Assets/",StringComparison.Ordinal))Alias(LoaderKind.Scene,path[7..^f.Extension.Length],item);
            }
            if(path.IndexOf("/Resources/",StringComparison.OrdinalIgnoreCase) is int at && at>=0)
            {
                string key=path[(at+11)..^f.Extension.Length];
                Alias(LoaderKind.Resources,key,item);
                Mark(item,UsageSignal.Resources,key,Confidence.Confirmed);
            }
            if(path.StartsWith("Assets/StreamingAssets/",StringComparison.OrdinalIgnoreCase))
            {
                Alias(LoaderKind.Streaming,path[23..],item);
                Mark(item,UsageSignal.Streaming,"StreamingAssets",Confidence.Confirmed);
            }
            if(path.Contains("/Localization/",StringComparison.OrdinalIgnoreCase) || path.Contains("/Locales/",StringComparison.OrdinalIgnoreCase))
                Mark(item,UsageSignal.Localization,"Localization");
            if(path.Contains("/AddressableAssetsData/",StringComparison.OrdinalIgnoreCase))Mark(item,UsageSignal.Address,"Addressables");
            if(manifests.TryGetValue(item,out var manifest) && manifest.Bundle!="")
            {
                Mark(item,UsageSignal.Bundle,manifest.Bundle);
                Alias(LoaderKind.Bundle,f.Name,item);
                Alias(LoaderKind.Bundle,Path.GetFileNameWithoutExtension(f.Name),item);
                Alias(LoaderKind.Bundle,path,item);
            }
            if(Matches(path,options.Roots))Mark(item,UsageSignal.Custom,path,Confidence.Confirmed);
        }

        void Addresses()
        {
            int sceneIndex=0;
            foreach(var (owner,manifest) in manifests)
            {
                ct.ThrowIfCancellationRequested();
                foreach(var h in manifest.Hints)
                {
                    if(h is {Method:"m_Address",Key:not null} && byGuid.TryGetValue(h.Scope,out var targets))
                    {
                        if(targets.Count>256){Gap(owner,"Addressables");continue;}
                        foreach(var target in targets)
                        {
                            Alias(LoaderKind.Address,h.Key,target);
                            Alias(LoaderKind.Address,h.Scope,target);
                            Mark(target,UsageSignal.Address,h.Key,targets.Count==1?Confidence.Inferred:Confidence.Uncertain);
                        }
                    }
                    if(h is {Method:"BuildSettings",Key:not null,Active:true})
                    {
                        var id=(sceneIndex++).ToString(System.Globalization.CultureInfo.InvariantCulture);
                        if(paths.TryGetValue(h.Key,out var node) && node.File.Kind==AssetKind.Scene)
                        {
                            Alias(LoaderKind.Scene,id,node);Mark(node,UsageSignal.Scene,id,Confidence.Confirmed);
                        }
                    }
                }
            }
        }

        void Resolve(UsageNode source,LoadHint hint)
        {
            ct.ThrowIfCancellationRequested();
            if(hint.Method=="m_Address")return;
            bool active=hint.Active && !source.Conditional;
            bool code=source.File.Extension==".cs";
            string method=hint.Method;
            if(hint.Key is not {} key)
            {
                unresolved++;
                source.Note(new(UsageSignal.Dynamic,method,Confidence.Uncertain,hint.Line,Constraint:hint.Condition));
                return;
            }
            List<UsageNode>? found=null;
            bool guid=hint.Kind==LoaderKind.Guid;
            if(guid)
            {
                parsed.Add((source.Id,key));
                found=byGuid.GetValueOrDefault(key);
                if(found==null && AssetRules.IsBuiltIn(key))return;
            }
            else if(hint.Kind is not (LoaderKind.Resources or LoaderKind.Assembly) && paths.TryGetValue(key,out var direct))found=[direct];
            else if(hint.Kind==LoaderKind.Configuration)
            {
                var relative=source.File.Folder+"/"+key;
                if(paths.TryGetValue(relative,out var local))found=[local];
                else found=Aliased(LoaderKind.Resources,key)??Aliased(LoaderKind.Address,key)
                    ??Aliased(LoaderKind.Streaming,key)??Aliased(LoaderKind.Scene,key);
            }
            else found=Aliased(hint.Kind,key);
            if(found==null && method=="Resources.LoadAll")
            {
                var folder=key.TrimEnd('/');
                var prefix=folder.Length==0?"":folder+"/";
                found=aliases.Where(p=>p.Key.Kind==LoaderKind.Resources && p.Key.Key.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))
                    .SelectMany(x=>x.Value).Take(8193).ToList();
            }
            if(found==null || found.Count==0)
            {
                if(hint.Kind==LoaderKind.Configuration && !key.StartsWith("Assets/",StringComparison.Ordinal) && !key.StartsWith("Packages/",StringComparison.Ordinal))return;
                if(hint.Kind is LoaderKind.Assembly or LoaderKind.Address or LoaderKind.Bundle or LoaderKind.Custom or LoaderKind.File ||
                    method=="asmdef" || (guid && source.Path.Contains("/AddressableAssetsData/",StringComparison.OrdinalIgnoreCase)))
                {
                    // An unresolved loader can access unmounted content. Never log an absolute host path.
                    unresolved++;
                    string detail=method+" · "+(key.Contains(':') || key.StartsWith('/') || key.Contains("..",StringComparison.Ordinal)?"…":key);
                    source.Note(new(UsageSignal.Dynamic,detail,Confidence.Uncertain,hint.Line,Constraint:hint.Condition));
                    return;
                }
                Missing(source,key,method,hint.Line,hint.FileId,active);
                return;
            }
            if(found.Count>8192){Gap(source,method);return;}
            bool multiple=found.Count>1 && method!="Resources.LoadAll";
            if(multiple)source.Note(new(UsageSignal.Ambiguous,method+" · "+key,Confidence.Uncertain,hint.Line,hint.FileId));
            var signal=guid?UsageSignal.Serialized:hint.Method=="BuildSettings"?UsageSignal.Scene:
                hint.Kind==LoaderKind.Assembly?UsageSignal.Assembly:code?UsageSignal.Load:UsageSignal.Config;
            var confidence=multiple || !active?Confidence.Uncertain:Confidence.Inferred;
            foreach(var target in found)
            {
                if(source==target && !guid)continue;
                var proof=new UsageProof(signal,method+" · "+key,confidence,hint.Line,hint.FileId,Constraint:hint.Condition);
                Connect(source,target,proof,active && !multiple);
                if(active && hint.FileId.HasValue && hint.FileId!=0)
                    target.Note(new(UsageSignal.SubAsset,source.Path,confidence,hint.Line,hint.FileId));
            }
        }
    }
}
