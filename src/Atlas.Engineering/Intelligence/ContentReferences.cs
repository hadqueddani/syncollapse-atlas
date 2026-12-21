using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using Atlas.Core;
using Atlas.Infrastructure;
using Atlas.Storage;

namespace Atlas.Engineering;

internal sealed record AssemblyRules(string Name,string[] Include,string[] Exclude,string[] Symbols,bool Definition)
{
    public bool EditorOnly=>Include.Length>0 && Include.All(x=>x=="Editor");
    public bool Active(UsageOptions options)
    {
        var platform=options.Platform;
        bool Matches(string p)=>p==platform || p=="Standalone" && platform.StartsWith("WindowsStandalone",StringComparison.Ordinal);
        if(Include.Length>0 && !Include.Any(Matches) || Exclude.Any(Matches))return false;
        var symbols=options.Symbols??[];
        bool Defined(string symbol)=>symbol.StartsWith('!')?!symbols.Contains(symbol[1..]):symbols.Contains(symbol);
        return Symbols.All(s=>s.Split("||",StringSplitOptions.TrimEntries).Any(Defined));
    }
}

internal sealed record ContentHints(LoadHint[] Hints,AssemblyRules? Assembly=null,string Bundle="",bool Partial=false)
{
    internal static readonly ContentHints Empty=new([]);
}

/// <summary>Only scalar values are read. Never construct YAML types, traverse external XML or evaluate content.</summary>
internal static partial class ContentReferences
{
    const int MaxHints=32768,MaxText=8*1024*1024;
    [GeneratedRegex(@"(?i)(?:^|[\s,{])(guid|m_guid|m_assetguid|fileid):[ \t]{0,16}([0-9a-f]{32}|-?\d{1,20})\b",RegexOptions.CultureInvariant,100)]
    private static partial Regex Tokens();
    [GeneratedRegex(@"(?:Assets/|Packages/)[^<>{}""'|?*:\r\n,]{1,768}\.[A-Za-z0-9_]{1,16}(?=[\s""'\],}]|$)",RegexOptions.CultureInvariant,100)]
    private static partial Regex Paths();
    [GeneratedRegex(@"^[ \t]*assetBundleName:[ \t]*([^\r\n]{0,512})\r?$",RegexOptions.Multiline|RegexOptions.CultureInvariant,100)]
    private static partial Regex Bundles();
    public static bool IsSettings(string path)=>path=="ProjectSettings/EditorBuildSettings.asset";
    public static bool Config(string ext)=>ext is ".json" or ".xml" or ".yaml" or ".yml" or ".config" or ".ini" or ".csv" or ".txt" or ".bytes";
    public static bool Readable(IndexEntry file)=>Config(file.Extension) || file.Extension is ".asmdef" or ".asmref" or ".cs"
        || AssetRules.CanSerialize(file.Path) || file.Kind==AssetKind.Shader || file.Extension is ".mtl" or ".obj" or ".gltf";

    static string Text(string root,string key,long bytes,long modified,int limit)
    {
        var text=Streams.Text(SafeFileSystem.Child(root,key),Math.Min(limit,checked((int)Math.Min(bytes+1,int.MaxValue))),true);
        SafeFileSystem.RequireUnchanged(root,new(key,bytes,modified));
        return text;
    }

    internal static string Script(string root,IndexEntry file)=>Text(root,file.Path,file.Bytes,file.ModifiedUtc,1024*1024);

    public static ContentHints Read(string root,SourceAsset asset,UsageOptions options,
        IReadOnlyDictionary<string,string> shared,CancellationToken ct)
    {
        var f=asset.File;
        var hints=new List<LoadHint>();
        string bundle="";
        bool partial=false;
        AssemblyRules? assembly=null;
        if(asset.MetaModified>0 && asset.MetaBytes>0 && asset.MetaBytes<=MaxText)
        {
            var meta=Text(root,f.Path+".meta",asset.MetaBytes,asset.MetaModified,MaxText);
            if(meta.Contains("assetBundleName:",StringComparison.Ordinal))
                bundle=Bundles().Match(meta).Groups[1].Value.Trim().Trim('"','\'');
            if(meta.Contains("guid:",StringComparison.OrdinalIgnoreCase))Yaml(meta,true);
        }
        else if(asset.MetaBytes>MaxText)partial=true;
        if(Readable(f))
        {
            if(f.Extension==".cs")
                hints.AddRange(ScriptReferences.Analyze(Script(root,f),options,ct,shared));
            else if(f.Bytes>MaxText)partial=true;
            else if(f.ReadIssue!="binary")
            {
                var text=Text(root,f.Path,f.Bytes,f.ModifiedUtc,MaxText);
                switch(f.Extension)
                {
                    case ".asmdef":case ".asmref":
                        assembly=Assembly(text,f.Extension==".asmdef",hints);
                        break;
                    case ".json":case ".gltf":
                    {
                        using var doc=JsonDocument.Parse(text,new(){MaxDepth=48,AllowTrailingCommas=true,CommentHandling=JsonCommentHandling.Skip});
                        Json(doc.RootElement,"");break;
                    }
                    case ".xml":case ".config":
                    {
                        using var xml=XmlReader.Create(new StringReader(text),new(){XmlResolver=null,DtdProcessing=DtdProcessing.Prohibit,MaxCharactersInDocument=MaxText});
                        while(xml.Read())
                        {
                            ct.ThrowIfCancellationRequested();
                            int n=((IXmlLineInfo)xml).LineNumber;
                            if(xml.NodeType is XmlNodeType.Text or XmlNodeType.CDATA)Scalar(xml.Value,"XML",n);
                            if(xml.HasAttributes)while(xml.MoveToNextAttribute())Scalar(xml.Value,"XML",n);
                            if(xml.NodeType==XmlNodeType.Attribute)xml.MoveToElement();
                        }
                        break;
                    }
                    default:Yaml(text,false);break;
                }
            }
        }
        return hints.Count==0 && assembly==null && bundle=="" && !partial?ContentHints.Empty:new([..hints],assembly,bundle,partial);

        void Add(LoadHint hint)
        {
            if(hints.Count>=MaxHints)throw new EngineeringException("largeGraph");
            hints.Add(hint);
        }
        void Scalar(string raw,string method,int n)
        {
            if(raw.Length>2048)return;
            string k=raw.Trim().Trim('"','\'').Replace('\\','/');
            if(k.Length==0 || k.Any(char.IsControl))return;
            if(AssetRules.IsGuid(k))
            {
                k=k.ToLowerInvariant();
                if(!AssetRules.IsBuiltIn(k))Add(new(LoaderKind.Guid,method,k,n));
            }
            else if(k.StartsWith("Assets/",StringComparison.Ordinal) || k.StartsWith("Packages/",StringComparison.Ordinal))
                Add(new(LoaderKind.Configuration,method,k,n));
            else if(k.Length<=512 && (k.Contains('/') || k.Contains('.') || method is "address" or "key" or "scene" or "resource" or "asset" or "path" or "XML"))
            {
                if(!k.Contains(':') && !k.Contains('=') && !k.Contains("..",StringComparison.Ordinal))
                    Add(new(LoaderKind.Configuration,"Config",k,n));
            }
        }
        void Json(JsonElement item,string name)
        {
            ct.ThrowIfCancellationRequested();
            switch(item.ValueKind)
            {
                case JsonValueKind.Array:
                    foreach(var child in item.EnumerateArray())Json(child,name);
                    break;
                case JsonValueKind.Object:
                    foreach(var pair in item.EnumerateObject())
                    {
                        string field=pair.Name.Length<=48?pair.Name.ToLowerInvariant():"";
                        if(field.Contains("pass",StringComparison.Ordinal) || field.Contains("secret",StringComparison.Ordinal)
                            || field.Contains("token",StringComparison.Ordinal) || field.Contains("private",StringComparison.Ordinal))continue;
                        Json(pair.Value,field is "address" or "key" or "scene" or "resource" or "asset" or "path"?field:"JSON");
                    }
                    break;
                case JsonValueKind.String:Scalar(item.GetString()!,name,0);break;
            }
        }

        void Yaml(string text,bool meta)
        {
            bool settings=!meta && IsSettings(f.Path),inScenes=false,enabled=false;
            bool config=!meta && Config(f.Extension);
            int n=0;
            string? addressGuid=null;
            foreach(var line in text.AsSpan().EnumerateLines())
            {
                n++;
                if((n&255)==0)ct.ThrowIfCancellationRequested();
                if(line.Length==0)continue;
                if(line.Length>16384){partial=true;continue;}
                var span=line.Trim();
                if(span.Length==0 || span[0]=='#' && !span.StartsWith("#include"))continue;
                if(settings)
                {
                    if(span.StartsWith("m_Scenes:")){inScenes=true;continue;}
                    if(inScenes && span.StartsWith("m_"))inScenes=false;
                    if(inScenes)
                    {
                        if(span.StartsWith("- enabled:"))enabled=span[10..].Trim() is "1" or "true";
                        if(span.StartsWith("path:"))
                        {
                            string path=span[5..].Trim().ToString().Trim('"','\'');
                            if(path.Length>0)Add(new(LoaderKind.Scene,"BuildSettings",path,n,enabled?"":"disabled",enabled));
                        }
                        continue; // never treat disabled scene GUIDs as roots
                    }
                }
                if(span.Contains("guid:",StringComparison.OrdinalIgnoreCase) || span.Contains("m_AssetGUID:",StringComparison.OrdinalIgnoreCase))
                {
                    if(meta && span.StartsWith("guid:"))continue;
                    var row=span.ToString();
                    int start=0;
                    while(start<row.Length)
                    {
                        int end=row.IndexOf('}',start);
                        int length=end<0?row.Length-start:end-start;
                        var fields=Tokens().Matches(row.Substring(start,length));
                        long? id=null;
                        foreach(Match m in fields)
                            if(m.Groups[1].Value.Equals("fileid",StringComparison.OrdinalIgnoreCase) && long.TryParse(m.Groups[2].Value,out long local))id=local;
                        foreach(Match m in fields)
                        {
                            var guid=m.Groups[2].Value.ToLowerInvariant();
                            if(!AssetRules.IsGuid(guid) || AssetRules.IsBuiltIn(guid))continue;
                            if(m.Groups[1].Value.Equals("m_GUID",StringComparison.OrdinalIgnoreCase))addressGuid=guid;
                            Add(new(LoaderKind.Guid,meta?"Importer":"YAML",guid,n,FileId:id));
                        }
                        if(end<0)break;
                        start=end+1;
                    }
                }
                if(meta)continue;
                if(span.StartsWith("m_Address:") && addressGuid!=null)
                {
                    var key=span[10..].Trim().ToString().Trim('"','\'');
                    if(key.Length is >0 and <=1024)Add(new(LoaderKind.Address,"m_Address",key,n,Scope:addressGuid));
                    addressGuid=null;continue;
                }
                if(span.Contains("Assets/",StringComparison.Ordinal) || span.Contains("Packages/",StringComparison.Ordinal))
                {
                    foreach(Match m in Paths().Matches(span.ToString()))Add(new(LoaderKind.Configuration,"Path",m.Value,n));
                }
                else if(config || span.StartsWith("#include") || span.StartsWith("map_Kd ") || span.StartsWith("mtllib "))
                {
                    int separator=span.IndexOfAny(':','=',' ');
                    var value=separator>=0?span[(separator+1)..]:span;
                    if(value.Length<=1024)Scalar(value.ToString(),separator is >0 and <48?span[..separator].ToString().ToLowerInvariant():"Config",n);
                }
            }
        }
    }

    static AssemblyRules Assembly(string text,bool definition,List<LoadHint> hints)
    {
        using var doc=JsonDocument.Parse(text,new(){AllowTrailingCommas=true,MaxDepth=32});
        var root=doc.RootElement;
        Guard.Require(root.ValueKind==JsonValueKind.Object);
        string[] ArrayOf(string key)
        {
            if(!root.TryGetProperty(key,out var v))return [];
            Guard.Require(v.ValueKind==JsonValueKind.Array && v.GetArrayLength()<=4096);
            return v.EnumerateArray().Select(Read).ToArray();
        }
        string Read(JsonElement x)
        {
            Guard.Require(x.ValueKind==JsonValueKind.String);
            var value=x.GetString();
            Guard.Text(value,256,true);
            return value!;
        }
        Guard.Require(root.TryGetProperty(definition?"name":"reference",out var id));
        string name=Read(id);
        foreach(var key in definition?ArrayOf("references"):[name])
        {
            bool guid=key.StartsWith("GUID:",StringComparison.OrdinalIgnoreCase);
            hints.Add(new(guid?LoaderKind.Guid:LoaderKind.Assembly,"asmdef",guid?key[5..]:key,0));
        }
        return new(name,ArrayOf("includePlatforms"),ArrayOf("excludePlatforms"),ArrayOf("defineConstraints"),definition);
    }
}
