using System.Globalization;
using System.Text.Json;
using System.Xml;
using Atlas.Core;

namespace Atlas.Engineering;

internal sealed record ScalarValue(string Text,int Line);
internal sealed record SemanticObject(long Id,int ClassId,string Type,int Line)
{
    public Dictionary<string,ScalarValue> Fields {get;}=new(StringComparer.Ordinal);
    public string Name=>Fields.GetValueOrDefault("m_Name")?.Text??"";
    public string? Owner=>Fields.GetValueOrDefault("m_GameObject")?.Text;
    public string Display=>Name!=""?Name:Type;
}

internal sealed class SemanticTree
{
    internal readonly Dictionary<(int Class,long Id),SemanticObject> Objects=[];
    bool partial;
    int count;
    long chars;
    public bool Partial=>partial;
    SemanticObject Create(long id,int kind,string type,int line)
    {
        Guard.Require(Objects.Count<80_000,"largeText");
        var result=new SemanticObject(id,kind,type,line);
        Guard.Require(Objects.TryAdd((kind,id),result),"ambiguousObject");
        return result;
    }
    void Property(SemanticObject item,string path,string value,int line)
    {
        chars+=path.Length+value.Length;
        Guard.Require(++count<=240_000 && chars<=28*1024*1024 && path.Length<=4096,"largeText");
        if(!item.Fields.TryAdd(path,new(value,line)))partial=true;
    }

    internal static SemanticTree Parse(string key,string text,CancellationToken ct)
    {
        var tree=new SemanticTree();
        if(text=="")return tree;
        Guard.Require(text.Length<=ProjectVersions.MaxText,"largeText");
        switch(Path.GetExtension(key).ToLowerInvariant())
        {
            case ".asmdef":case ".asmref":case ".json":case ".inputactions":case ".shadergraph":
                using(var doc=JsonDocument.Parse(text,new(){AllowTrailingCommas=true,CommentHandling=JsonCommentHandling.Skip,MaxDepth=48}))
                    tree.Json(doc.RootElement,"",tree.Create(0,0,"JSON",1),ct);
                break;
            case ".xml":case ".uxml":case ".config":
                tree.Xml(text,ct);break;
            default:
                if(text.StartsWith("%YAML",StringComparison.Ordinal) || text.StartsWith("--- !u!",StringComparison.Ordinal) ||
                    key.EndsWith(".meta",StringComparison.OrdinalIgnoreCase) || Path.GetExtension(key).ToLowerInvariant() is ".yaml" or ".yml")
                    tree.Yaml(text,ct);
                break;
        }
        return tree;
    }

    void Json(JsonElement element,string path,SemanticObject item,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Guard.Require(path.Length<=4096,"largeText");
        switch(element.ValueKind)
        {
            case JsonValueKind.Object:
                int count=0;
                foreach(var pair in element.EnumerateObject())
                {
                    string part=pair.Name.Replace("~","~0",StringComparison.Ordinal).Replace("/","~1",StringComparison.Ordinal);
                    Json(pair.Value,path+"/"+part,item,ct);count++;
                }
                if(count==0)Property(item,path,"{}",0);
                break;
            case JsonValueKind.Array:
                int i=0;
                foreach(var child in element.EnumerateArray())Json(child,path+"["+(i++)+"]",item,ct);
                if(i==0)Property(item,path,"[]",0);
                break;
            default:Property(item,path,element.GetRawText(),0);break;
        }
    }

    void Xml(string text,CancellationToken ct)
    {
        using var xml=XmlReader.Create(new StringReader(text),new XmlReaderSettings
        {
            DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=ProjectVersions.MaxText
        });
        var obj=Create(0,0,"XML",1);
        Dictionary<(string,string),int> indices=[];
        string[] levels=new string[65];
        levels[0]="";
        while(xml.Read())
        {
            ct.ThrowIfCancellationRequested();
            Guard.Require(xml.Depth<64,"largeText");
            int line=((IXmlLineInfo)xml).LineNumber;
            if(xml.NodeType==XmlNodeType.Element)
            {
                string parent=levels[xml.Depth];
                var key=(parent,xml.Name);
                int index=indices.GetValueOrDefault(key);
                indices[key]=index+1;
                string path=levels[xml.Depth+1]=parent+"/"+xml.Name+"["+index+"]";
                Property(obj,path,"<"+xml.Name+">",line);
                if(xml.HasAttributes)
                {
                    while(xml.MoveToNextAttribute())Property(obj,path+"/@"+xml.Name,xml.Value,line);
                    xml.MoveToElement();
                }
            }
            else if(xml.NodeType is XmlNodeType.Text or XmlNodeType.CDATA)Property(obj,levels[xml.Depth]+"/text()",xml.Value,line);
        }
    }

    sealed record Level(int Indent,string Key,bool ArrayItem);
    void Yaml(string text,CancellationToken ct)
    {
        var parents=new Stack<Level>();
        Dictionary<string,int> sequence=new(StringComparer.Ordinal);
        bool document=text.StartsWith("%YAML",StringComparison.Ordinal) || text.StartsWith("--- !u!",StringComparison.Ordinal);
        SemanticObject? current=document?null:Create(0,0,"YAML",1);
        int lineNo=0,header=0,kind=0;
        long id=0;
        foreach(var line in text.AsSpan().EnumerateLines())
        {
            lineNo++;
            if((lineNo&255)==0)ct.ThrowIfCancellationRequested();
            var value=line.TrimStart();
            if(value.IsEmpty || value[0] is '%' or '#')continue;
            if(value.StartsWith("--- !u!"))
            {
                var fields=value.ToString().Split(' ',StringSplitOptions.RemoveEmptyEntries);
                if(fields.Length<3 || !fields[2].StartsWith('&') ||
                    !int.TryParse(fields[1].AsSpan(3),NumberStyles.Integer,CultureInfo.InvariantCulture,out kind) ||
                    !long.TryParse(fields[2].AsSpan(1),NumberStyles.Integer,CultureInfo.InvariantCulture,out id))
                    throw new EngineeringException("ambiguousObject");
                current=null;header=lineNo;parents.Clear();sequence.Clear();
                continue;
            }
            int indent=line.Length-value.Length;
            if(document && current==null)
            {
                if(header==0 || indent!=0 || !value.TrimEnd().EndsWith(":") || value.Length>256){partial=true;continue;}
                current=Create(id,kind,value.TrimEnd()[..^1].ToString(),header);
                continue;
            }
            if(current==null || indent>192 || value.Length>64*1024){partial=true;continue;}
            bool array=value.StartsWith("- ") || value.SequenceEqual("-");
            while(parents.TryPeek(out var info) &&
                (info.Indent>indent || info.Indent==indent && (!array || info.ArrayItem)))parents.Pop();
            string parent=parents.TryPeek(out var top)?top.Key:"";
            if(array)
            {
                int index=sequence.GetValueOrDefault(parent);
                sequence[parent]=index+1;
                parent+="["+index+"]";
                parents.Push(new(indent,parent,true));
                value=value[1..].TrimStart();
                indent+=2;
                if(value.IsEmpty)continue;
            }
            int separator=value.IndexOf(':');
            if(separator<=0 || value[0] is '{' or '[')
            {
                if(array)Property(current,parent,value.ToString(),lineNo);
                else partial=true;
                continue;
            }
            if(separator>512){partial=true;continue;}
            string name=value[..separator].Trim().ToString();
            string key=parent==""?name:parent+"."+name;
            Guard.Require(key.Length<=4096 && parents.Count<=128,"largeText");
            var scalar=value[(separator+1)..].Trim();
            if(scalar.Length==0)parents.Push(new(indent,key,false));
            else if(scalar[0] is '|' or '>'){partial=true;}
            else Property(current,key,scalar.ToString(),lineNo);
        }
        if(document && (header==0 || current==null))partial=true;
    }
}
