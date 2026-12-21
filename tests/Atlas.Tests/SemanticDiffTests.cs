using Atlas.Engineering;

namespace Atlas.Tests;

public sealed class SemanticDiffTests
{
    static CancellationToken Ct=>TestContext.Current.CancellationToken;
    [Fact]
    public void TextViewsRetainLineNumbersAndDoNotSplitGraphemes()
    {
        string a="class A\r\n{\r\n  string v = \"a\u0301 ⚓\";\r\n}\r\n";
        string b="class A\n{\n  string v = \"a\u0308 ⛵\";\n  int x;\n}\n";
        var review=TextComparison.Compare(a,b,false,Ct);
        Assert.Equal("CRLF",review.EndingsA);
        Assert.Equal("LF",review.EndingsB);
        Assert.Equal([2],review.Hunks);
        var row=review.Lines[2];
        Assert.Equal(3,row.Left!.Number);
        Assert.Contains(row.Left.Highlights,h=>row.Left.Text.Substring(h.Start,h.Length)=="a\u0301");
        Assert.Equal(4,review.Lines[3].Right!.Number);
        Assert.Null(review.Lines[3].Left);
        Assert.Equal(2,review.View(true).Count(r=>r.Kind==LineChange.Inserted));
        Assert.Single(review.View(true),r=>r.Kind==LineChange.Deleted);
        Assert.Empty(TextComparison.Compare("  int x = 1;","int x=1;",true,Ct).Hunks);
        Assert.Single(TextComparison.Compare("x","x\n",false,Ct).Hunks);
    }

    [Fact]
    public void LargeTextKeepsEveryLineWithBoundedFallbackAndCancellation()
    {
        string[] a=Enumerable.Range(0,8000).Select(i=>"line "+i).ToArray();
        string[] b=a.Where((_,i)=>i%133!=0).Select((v,i)=>i%47==0?"modified "+v:v).ToArray();
        var view=TextComparison.Compare(string.Join('\n',a),string.Join('\n',b),false,Ct);
        Assert.False(view.Coarse);
        Assert.Equal(a,view.Lines.Where(x=>x.Left!=null).Select(x=>x.Left!.Text));
        Assert.Equal(b,view.Lines.Where(x=>x.Right!=null).Select(x=>x.Right!.Text));
        var coarse=TextComparison.Compare(string.Join('\n',Enumerable.Repeat("a",2000)),
            string.Join('\n',Enumerable.Repeat("b",2000)),false,Ct);
        Assert.True(coarse.Coarse);
        Assert.Equal(2000,coarse.Lines.Length);
        Assert.ThrowsAny<OperationCanceledException>(()=>TextComparison.Compare("","",false,new(true)));
    }

    const string Scene="""
        %YAML 1.1
        --- !u!1 &90
        GameObject:
          m_Name: Watch
          m_Component:
          - component: {fileID: 94}
          - component: {fileID: 95}
        --- !u!4 &94
        Transform:
          m_GameObject: {fileID: 90}
          m_Father: {fileID: 96}
          m_LocalPosition: {x: 0, y: 0, z: 0}
          m_LocalScale: {x: 1, y: 1, z: 1}
          m_LocalRotation: {x: 0, y: 0, z: 0, w: 1}
        --- !u!20 &95
        Camera:
          m_GameObject: {fileID: 90}
          near clip plane: 0.1
        --- !u!108 &97
        Light:
          m_GameObject: {fileID: 90}
          m_Intensity: 4.2
        --- !u!1001 &98
        PrefabInstance:
          m_Modification:
            m_Modifications:
            - target: {fileID: 123, guid: 12574dd8696d41cbb96888c3bddc3741, type: 3}
              propertyPath: m_Name
              value: boat
            - target: {fileID: 124, guid: 12574dd8696d41cbb96888c3bddc3741, type: 3}
              propertyPath: m_Name
              value: sail
        """;

    [Theory]
    [InlineData("Assets/Map.unity")]
    [InlineData("Assets/Map.prefab")]
    public void UnityClassIdAndObjectIdTransformOwnershipAndPrefabOverrides(string key)
    {
        string target=Scene.Replace("fileID: 96","fileID: 42")
            .Replace("x: 0, y: 0, z: 0}","x: 1, y: 0, z: 0}")
            .Replace("m_LocalScale: {x: 1","m_LocalScale: {x: 4")
            .Replace("z: 0, w: 1","z: 1, w: 0").Replace("plane: 0.1","plane: 0.4")
            .Replace("value: boat","value: changed").Replace("4.2","1.8")
            +"\n--- !u!1 &500\nGameObject:\n  m_Name: Pier\n--- !u!23 &501\nMeshRenderer:\n  m_GameObject: {fileID: 500}";
        var review=UnitySemanticDiff.Compare(key,Scene,target,Ct);
        Assert.True(review.Available && !review.Partial);
        foreach(var kind in new[]{PropertyKind.Position,PropertyKind.Scale,PropertyKind.Rotation,PropertyKind.Hierarchy,
            PropertyKind.Camera,PropertyKind.Light,PropertyKind.Override})
            Assert.Contains(review.Properties,r=>r.Kind==kind && r.Edit==PropertyEdit.Changed);
        Assert.Contains(review.Properties,r=>r is {Kind:PropertyKind.Component,Owner:"Pier",Edit:PropertyEdit.Added});
        Assert.Contains(review.Properties,r=>r is {Kind:PropertyKind.GameObject,ObjectId:500,Edit:PropertyEdit.Added});
        var change=Assert.Single(review.Properties,r=>r.Kind==PropertyKind.Position);
        Assert.Equal(94,change.ObjectId);
        Assert.Equal("Watch",change.Owner);
        Assert.True(change.LineB>1);
        Assert.Contains(UnitySemanticDiff.Compare(key,target,Scene,Ct).Properties,r=>r is {Kind:PropertyKind.Component,Edit:PropertyEdit.Removed});
    }

    [Fact]
    public void WholeItemReorderingIsDistinctFromPropertyEdits()
    {
        var source=Scene;
        var a=source.IndexOf("    - target:",StringComparison.Ordinal);
        var b=source.IndexOf("    - target:",a+1,StringComparison.Ordinal);
        string reordered=source[..a]+source[b..]+"\n"+source[a..b];
        var review=UnitySemanticDiff.Compare("Ship.prefab",source,reordered,Ct);
        Assert.Equal(PropertyEdit.Reordered,Assert.Single(review.Properties).Edit);
        var exchanged=source.Replace("boat","temp").Replace("sail","boat").Replace("temp","sail");
        Assert.Equal(2,UnitySemanticDiff.Compare("Ship.prefab",source,exchanged,Ct).Properties.Count(p=>p.Edit==PropertyEdit.Changed));
        Assert.Empty(UnitySemanticDiff.Compare("config.json","""{"a":1,"b":2}""","""{"b":2,"a":1}""",Ct).Properties);
        var json=UnitySemanticDiff.Compare("Packages/manifest.json","""{"values":[1,2]}""","""{"values":[2,1]}""",Ct);
        Assert.Equal(PropertyEdit.Reordered,Assert.Single(json.Properties).Edit);
        var xml=UnitySemanticDiff.Compare("schema.xml","<root a='a'/>","<root a='b'/>",Ct);
        Assert.Equal("b",Assert.Single(xml.Properties).After);
        Assert.False(UnitySemanticDiff.Compare("test.asset","\u0001x","binary",Ct).Available);
        Assert.False(UnitySemanticDiff.Compare("schema.xml","<root/>","<!DOCTYPE test><root/>",Ct).Available);
    }
}
