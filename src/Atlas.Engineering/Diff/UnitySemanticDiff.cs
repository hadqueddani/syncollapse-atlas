using System.Text.Json;
using System.Xml;
using Atlas.Core;

namespace Atlas.Engineering;

public enum PropertyKind { Object,GameObject,Component,Hierarchy,Position,Rotation,Scale,Reference,Material,Light,Camera,
    Prefab,Override,ScriptData,Importer,Package,Settings,Property,Order }
public enum PropertyEdit { Added,Removed,Changed,Reordered }
public sealed record PropertyChange(PropertyEdit Edit,PropertyKind Kind,long ObjectId,int ClassId,string Type,string Name,
    string Field,string? Before,string? After,int LineA,int LineB,string Owner="");
public sealed record SemanticReview(PropertyChange[] Properties,int ObjectsA,int ObjectsB,bool Partial,bool Available)
{
    public static SemanticReview Empty=>new([],0,0,false,false);
}

public static class UnitySemanticDiff
{
    public static SemanticReview Compare(string path,string before,string after,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        SemanticTree a,b;
        try{a=SemanticTree.Parse(path,before,ct);b=SemanticTree.Parse(path,after,ct);}
        catch(Exception ex) when(ex is XmlException or JsonException or EngineeringException or FormatException)
        {return new([],0,0,true,false);}
        if(a.Objects.Count+b.Objects.Count==0)return SemanticReview.Empty;
        var edits=new List<PropertyChange>();
        var ownerA=Owners(a);
        var ownerB=Owners(b);
        foreach(var key in a.Objects.Keys.Union(b.Objects.Keys))
        {
            ct.ThrowIfCancellationRequested();
            var prior=a.Objects.GetValueOrDefault(key);
            var item=b.Objects.GetValueOrDefault(key);
            var x=item??prior!;
            string owner=Owner(item,ownerB)??Owner(prior,ownerA)??"";
            if(prior==null || item==null)
            {
                var type=x.ClassId==1?PropertyKind.GameObject:x.Owner!=null && x.Owner!="{fileID: 0}"?
                    PropertyKind.Component:PropertyKind.Object;
                edits.Add(new(item==null?PropertyEdit.Removed:PropertyEdit.Added,type,x.Id,x.ClassId,x.Type,x.Display,"",
                    prior?.Display,item?.Display,prior?.Line??0,item?.Line??0,owner));
                continue;
            }
            var reordered=Reordered(prior,item,ct);
            foreach(var pathKey in prior.Fields.Keys.Union(item.Fields.Keys,StringComparer.Ordinal))
            {
                ct.ThrowIfCancellationRequested();
                var left=prior.Fields.GetValueOrDefault(pathKey);
                var right=item.Fields.GetValueOrDefault(pathKey);
                if(left?.Text==right?.Text)continue;
                if(reordered.Count>0 && ArrayKey(pathKey) is {} array && reordered.Contains(array))continue;
                var kind=Kind(x,path,pathKey,left?.Text??"",right?.Text??"");
                edits.Add(new(left==null?PropertyEdit.Added:right==null?PropertyEdit.Removed:PropertyEdit.Changed,
                    kind,x.Id,x.ClassId,x.Type,x.Display,pathKey,left?.Text,right?.Text,left?.Line??0,right?.Line??0,owner));
            }
            foreach(var array in reordered)
            {
                string label=array==""?"[]":array;
                var l=prior.Fields.First(p=>ArrayKey(p.Key)==array);
                var r=item.Fields.First(p=>ArrayKey(p.Key)==array);
                edits.Add(new(PropertyEdit.Reordered,PropertyKind.Order,x.Id,x.ClassId,x.Type,x.Display,label,l.Value.Text,
                    r.Value.Text,l.Value.Line,r.Value.Line,owner));
            }
        }
        var priorOrder=a.Objects.Keys.Where(b.Objects.ContainsKey);
        var nextOrder=b.Objects.Keys.Where(a.Objects.ContainsKey);
        if(!priorOrder.SequenceEqual(nextOrder))
            edits.Add(new(PropertyEdit.Reordered,PropertyKind.Order,0,0,"Unity","fileID","fileID",null,null,0,0));
        return new([..edits],a.Objects.Count,b.Objects.Count,a.Partial || b.Partial,true);
    }

    static Dictionary<long,string> Owners(SemanticTree tree)=>tree.Objects.Values.Where(x=>x.ClassId==1).ToDictionary(x=>x.Id,x=>x.Display);
    static string? Owner(SemanticObject? obj,Dictionary<long,string> owners)
    {
        if(obj?.Owner is not {} field || !field.StartsWith("{fileID:",StringComparison.Ordinal))return null;
        return long.TryParse(field.AsSpan(8).TrimEnd('}'),out long id)?owners.GetValueOrDefault(id):null;
    }
    static string? ArrayKey(string key)
    {
        int bracket=key.IndexOf('[');
        if(bracket<0)return null;
        int end=key.IndexOf(']',bracket);
        return end>bracket && int.TryParse(key.AsSpan(bracket+1,end-bracket-1),out _)?key[..bracket]:null;
    }

    // Sort complete array items, not individual scalar values, so exchanging two values between
    // otherwise distinct records never disappears as a spurious reorder.
    static HashSet<string> Reordered(SemanticObject a,SemanticObject b,CancellationToken ct)
    {
        Dictionary<string,List<string>> Arrays(SemanticObject item)
        {
            Dictionary<(string Parent,string Index),List<(string Field,string Value)>> groups=[];
            foreach(var (key,entry) in item.Fields)
            {
                ct.ThrowIfCancellationRequested();
                if(ArrayKey(key) is not {} root)continue;
                int end=key.IndexOf(']');
                var id=(root,key[(root.Length+1)..end]);
                if(!groups.TryGetValue(id,out var pairs))groups.Add(id,pairs=[]);
                pairs.Add((key[(end+1)..],entry.Text));
            }
            Dictionary<string,List<string>> result=[];
            foreach(var ((parent,_),values) in groups)
            {
                if(!result.TryGetValue(parent,out var group))result.Add(parent,group=[]);
                var itemKey=values.Count==1 && values[0].Field==""?values[0].Value:
                    string.Concat(values.OrderBy(x=>x.Field,StringComparer.Ordinal).Select(x=>$"{x.Field.Length}:{x.Field}{x.Value.Length}:{x.Value}"));
                group.Add(itemKey);
            }
            return result;
        }

        HashSet<string> result=[];
        if(!a.Fields.Keys.Any(x=>x.Contains('[')))return result;
        var prior=Arrays(a);var current=Arrays(b);
        foreach(var (key,list) in prior)
        {
            ct.ThrowIfCancellationRequested();
            if(list.Count<2 || !current.TryGetValue(key,out var after) ||
                list.Count!=after.Count || list.SequenceEqual(after))continue;
            if(list.Order(StringComparer.Ordinal).SequenceEqual(after.Order(StringComparer.Ordinal)))result.Add(key);
        }
        return result;
    }

    static PropertyKind Kind(SemanticObject item,string path,string field,string a,string b)
    {
        bool Has(string s)=>field.Contains(s,StringComparison.Ordinal);
        if(path.EndsWith(".meta",StringComparison.OrdinalIgnoreCase))return PropertyKind.Importer;
        if(path=="Packages/manifest.json" || path=="Packages/packages-lock.json")return PropertyKind.Package;
        if(Has("m_Modifications") || Has("m_RemovedComponents") || Has("m_AddedComponents") || Has("m_AddedGameObjects"))return PropertyKind.Override;
        if(Has("m_Prefab") || Has("m_SourcePrefab") || item.Type=="PrefabInstance")return PropertyKind.Prefab;
        if(Has("m_Father") || Has("m_Children") || Has("m_RootOrder") || Has("m_TransformParent"))return PropertyKind.Hierarchy;
        if(Has("m_LocalPosition") || Has("m_AnchoredPosition"))return PropertyKind.Position;
        if(Has("m_LocalRotation") || Has("m_LocalEulerAnglesHint"))return PropertyKind.Rotation;
        if(Has("m_LocalScale"))return PropertyKind.Scale;
        if(Has("m_Component"))return PropertyKind.Component;
        if(Has("m_Materials") || item.Type=="Material")return PropertyKind.Material;
        if(item.Type=="Light")return PropertyKind.Light;
        if(item.Type=="Camera")return PropertyKind.Camera;
        if(a.Contains("fileID:",StringComparison.Ordinal) || b.Contains("fileID:",StringComparison.Ordinal) ||
            a.Contains("guid:",StringComparison.Ordinal) || b.Contains("guid:",StringComparison.Ordinal))return PropertyKind.Reference;
        if(path.StartsWith("ProjectSettings/",StringComparison.Ordinal))return PropertyKind.Settings;
        if(item.Type=="MonoBehaviour")return PropertyKind.ScriptData;
        return PropertyKind.Property;
    }
}
