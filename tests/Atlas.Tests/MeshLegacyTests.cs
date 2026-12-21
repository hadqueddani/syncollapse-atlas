using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using Atlas.Optimizer;
using Atlas.Optimizer.Geometry;

namespace Atlas.Tests;

public class MeshLegacyTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;
    internal const string Stl = """
        solid Bow
          facet normal 0 0 1
            outer loop
              vertex 0 0 0
              vertex 1 0 0
              vertex 0 1 0
            endloop
          endfacet
        endsolid Bow
        """;
    static readonly Vector3[] Points = [Vector3.Zero, Vector3.UnitX, Vector3.UnitY];

    [Fact]
    public async Task TextAndBinaryStlIncludingMisleadingSolidHeaderImportTheSameCorners()
    {
        using var f = new Fixture();
        var path = f.Put("Bow.stl", "");
        using (var output = new BinaryWriter(File.Create(path)))
        {
            output.Write(Encoding.ASCII.GetBytes("solid".PadRight(80)));
            output.Write(1);
            output.Write(0f); output.Write(0f); output.Write(1f);
            foreach (var p in Points) { output.Write(p.X); output.Write(p.Y); output.Write(p.Z); }
            output.Write((ushort)0);
        }
        var engine = new GeometryEngine();
        var a = await engine.ImportAsync(f.Put("Bow-text.stl", Stl), Ct);
        var b = await engine.ImportAsync(path, Ct);
        Assert.Equal(a.Parts[0].Vertices, b.Parts[0].Vertices);
        Assert.Equal(Points, b.Parts[0].Vertices.Select(v => v.Position));
        Assert.Equal(1, b.TriangleCount);
        Assert.Null(b.ReadOnlyReason);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BinaryPlySupportsBothEndianOrders(bool bigEndian)
    {
        using var f = new Fixture();
        var path = f.Put("Sail.ply", "");
        using (var output = new BinaryWriter(File.Create(path)))
        {
            var mode = bigEndian ? "big" : "little";
            output.Write(Encoding.ASCII.GetBytes($"ply\nformat binary_{mode}_endian 1.0\nelement vertex 3\n" +
                "property float x\nproperty float y\nproperty float z\nelement face 1\nproperty list uchar uint vertex_indices\nend_header\n"));
            void Write(int n) => output.Write(bigEndian ? BinaryPrimitives.ReverseEndianness(n) : n);
            foreach (var p in Points) for (int i = 0; i < 3; i++) Write(BitConverter.SingleToInt32Bits(p[i]));
            output.Write((byte)3); Write(2); Write(1); Write(0);
        }
        var input = await new GeometryEngine().ImportAsync(path, Ct);
        var part = Assert.Single(input.Parts);
        Assert.Equal(Points, part.Vertices.Select(v => v.Position));
        Assert.Equal(new[] { 2, 1, 0 }, part.Indices);
        Assert.Equal(32, part.SourceIndexBits);
    }

    [Fact]
    public async Task ConcavePlyWithVertexColorsTriangulatesWithoutFillingNotch()
    {
        using var f = new Fixture();
        string path = f.Put("Concave.ply", """
            ply
            format ascii 1.0
            element vertex 5
            property float x
            property float y
            property float z
            property uchar red
            property uchar green
            property uchar blue
            element face 1
            property list uchar int vertex_indices
            end_header
            0 0 0 255 0 0
            2 0 0 255 255 255
            2 2 0 255 255 255
            1 0.5 0 255 255 255
            0 2 0 255 255 255
            5 0 1 2 3 4
            """);
        var input = await new GeometryEngine().ImportAsync(path, Ct);
        Assert.Equal(3, input.TriangleCount);
        var part = Assert.Single(input.Parts);
        Assert.Equal(new Vector4(1,0,0,1), part.Vertices[0].Color);
        float area = 0;
        for (int i = 0; i < part.Indices.Length; i += 3)
        {
            Vector3 V(int k) => part.Vertices[part.Indices[i+k]].Position;
            var cross = Vector3.Cross(V(1) - V(0), V(2) - V(0));
            Assert.True(cross.Z > 0);
            area += cross.Length() / 2;
        }
        Assert.Equal(2.5f, area, 5);
    }

    internal const string Dae = """
        <COLLADA xmlns="http://www.collada.org/2005/11/COLLADASchema" version="1.4.1">
          <asset><unit meter="0.01"/><up_axis>Z_UP</up_axis></asset>
          <library_geometries>
            <geometry id="buoy"><mesh>
              <source id="positions">
                <float_array id="raw" count="9">0 0 0  100 0 0  0 0 100</float_array>
                <technique_common><accessor source="#raw" count="3" stride="3"/></technique_common>
              </source>
              <vertices id="verts"><input semantic="POSITION" source="#positions"/></vertices>
              <polylist count="1">
                <input semantic="VERTEX" source="#verts" offset="0"/>
                <vcount>3</vcount><p>0 1 2</p>
              </polylist>
            </mesh></geometry>
          </library_geometries>
          <library_visual_scenes><visual_scene id="port">
            <node id="pier" name="Beacon">
              <matrix>1 0 0 200  0 1 0 0  0 0 1 0  0 0 0 1</matrix>
              <scale>2 1 1</scale>
              <instance_geometry url="#buoy"/>
            </node>
          </visual_scene></library_visual_scenes>
          <scene><instance_visual_scene url="#port"/></scene>
        </COLLADA>
        """;

    [Fact]
    public async Task ColladaRespectsUnitsUpAxisAndMatrixOrder()
    {
        using var f = new Fixture();
        var input = await new GeometryEngine().ImportAsync(f.Put("Harbor.dae", Dae), Ct);
        var part = Assert.Single(input.Parts);
        Assert.Equal("Beacon", part.Name);
        Assert.Equal(2f, part.Vertices[0].Position.X, 4);
        Assert.Equal(4f, part.Vertices[1].Position.X, 4);
        Assert.Equal(1f, part.Vertices[2].Position.Y, 4);
    }

    [Fact]
    public async Task ColladaRejectsDtdCyclesAndExternalObjects()
    {
        using var f = new Fixture();
        foreach (var invalid in new[]
        {
            "<!DOCTYPE COLLADA [<!ENTITY bad SYSTEM 'file:///invalid'>]>" + Dae,
            Dae.Replace("instance_geometry url=\"#buoy\"", "instance_node url=\"#pier\""),
            Dae.Replace("#buoy", "other.dae#buoy")
        })
        {
            var path = f.Put("Refused.dae", invalid);
            await Assert.ThrowsAsync<MediaException>(() => new GeometryEngine().ImportAsync(path, Ct));
        }
    }
}
