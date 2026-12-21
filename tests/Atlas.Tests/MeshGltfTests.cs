using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Atlas.Optimizer;
using Atlas.Optimizer.Geometry;

namespace Atlas.Tests;

public class MeshGltfTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;
    internal static JsonObject Triangle(Fixture f)
    {
        using (var writer = new BinaryWriter(File.Create(f.Put("Models/harbor pier.bin", ""))))
        {
            writer.Write(0f); writer.Write(0f); writer.Write(0f); writer.Write(0x12345678);
            writer.Write(1f); writer.Write(0f); writer.Write(0f); writer.Write(0x12345678);
            writer.Write(0f); writer.Write(1f); writer.Write(0f); writer.Write(0x12345678);
            writer.Write(new byte[] { 0, 1, 2, 0, 0, 1, 2, 0 });
            writer.Write(new byte[] { 0, 0, 255, 0, 0, 255 });
        }
        return JsonNode.Parse("""
            {
              "asset":{"version":"2.0"},
              "buffers":[{"byteLength":62,"uri":"harbor%20pier.bin"}],
              "bufferViews":[
                {"buffer":0,"byteOffset":0,"byteLength":48,"byteStride":16},
                {"buffer":0,"byteOffset":48,"byteLength":3},
                {"buffer":0,"byteOffset":52,"byteLength":3},
                {"buffer":0,"byteOffset":56,"byteLength":6}],
              "accessors":[
                {"bufferView":0,"componentType":5126,"type":"VEC3","count":3,"min":[0,0,0],"max":[1,1,0]},
                {"bufferView":1,"componentType":5121,"type":"SCALAR","count":3},
                {"componentType":5121,"normalized":true,"type":"VEC2","count":3,
                 "sparse":{"count":3,"indices":{"bufferView":2,"componentType":5121},"values":{"bufferView":3}}}],
              "materials":[{"name":"Tide","pbrMetallicRoughness":{"metallicFactor":0.2,"baseColorFactor":[1,0.1,0.1,1]}}],
              "meshes":[{"primitives":[{"attributes":{"POSITION":0,"TEXCOORD_0":2},"indices":1,"material":0}]}],
              "nodes":[{"translation":[2,0,0],"children":[1]},{"mesh":0,"name":"Pier","scale":[-1,1,1]}],
              "scenes":[{"nodes":[0]}],"scene":0
            }
            """)!.AsObject();
    }

    [Fact]
    public async Task InterleavedWithSparseUVsAndMirroredChildUsesCorrectWinding()
    {
        using var f = new Fixture();
        var model = await new GeometryEngine().ImportAsync(f.Put("Models/demo.gltf", Triangle(f).ToJsonString()), Ct);
        Assert.Equal(2, model.Sources.Length);
        var part = Assert.Single(model.Parts);
        Assert.Equal(TransformState.Reflected, part.Transform);
        Assert.Equal("Pier", part.Name);
        Assert.Equal(8, part.SourceIndexBits);
        Assert.Equal(new[] { 0, 2, 1 }, part.Indices);
        Assert.Equal(Vector3.UnitX, part.Vertices[1].Position);
        Assert.Equal(Vector2.UnitX, part.Vertices[1].Uv0);
        Assert.Equal(Vector2.UnitY, part.Vertices[2].Uv0);
        Assert.Equal(.2f, Assert.Single(model.Materials).Metal);
    }

    [Fact]
    public async Task SkinBoneMorphOrAnimationPreventsDestructiveFlattening()
    {
        using var f = new Fixture();
        var root = Triangle(f);
        root["skins"] = JsonNode.Parse("""[{"joints":[0]}]""");
        root["nodes"]![1]!["skin"] = 0;
        root["meshes"]![0]!["primitives"]![0]!["targets"] = JsonNode.Parse("""[{"POSITION":0}]""");
        var model = await new GeometryEngine().ImportAsync(f.Put("Models/demo.gltf", root.ToJsonString()), Ct);
        Assert.Equal(1, model.Features.Bones);
        Assert.Equal(1, model.Features.Skins);
        Assert.Equal(1, model.Features.Shapes);
        Assert.Equal("mesh-animated", model.ReadOnlyReason);
    }

    [Theory]
    [InlineData("path", "mesh-path")]
    [InlineData("out", "mesh-index")]
    [InlineData("large", "mesh-limit")]
    [InlineData("draco", "mesh-extension")]
    [InlineData("loop", "mesh-invalid")]
    [InlineData("badstride", "mesh-invalid")]
    [InlineData("sparse", "mesh-index")]
    public async Task RejectsCorruptOrUnsupportedScenes(string change, string expected)
    {
        using var f = new Fixture();
        var root = Triangle(f);
        switch (change)
        {
            case "path": root["buffers"]![0]!["uri"] = "%2E%2E%2Fsecret.bin"; break;
            case "out": root["accessors"]![1]!["byteOffset"] = 4; break;
            case "large": root["accessors"]![0]!["count"] = int.MaxValue; break;
            case "draco": root["extensionsRequired"] = new JsonArray("KHR_draco_mesh_compression"); break;
            case "loop": root["nodes"]![1]!["children"] = new JsonArray(0); break;
            case "badstride": root["bufferViews"]![0]!["byteStride"] = 3; break;
            case "sparse":
                var binary = Path.Combine(f.Project,"Models","harbor pier.bin");
                using (var file = File.OpenWrite(binary)) { file.Position = 53; file.WriteByte(0); }
                break;
        }
        var ex = await Assert.ThrowsAsync<MediaException>(() =>
            new GeometryEngine().ImportAsync(f.Put("Models/test.gltf", root.ToJsonString()), Ct));
        Assert.Equal(expected, ex.Code);
    }
}
