using System.Numerics;
using System.Runtime.InteropServices;
using Atlas.Optimizer;
using Atlas.Optimizer.Geometry;
using SkiaSharp;

namespace Atlas.Tests;

public class MeshImportTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;

    internal const string Quad = """
        o Pier
        v -1 0 0
        v 1 0 0
        v 1 2 0
        v -1 2 0
        vt 0 0
        vt 1 0
        vt 1 1
        vt 0 1
        vn 0 0 1
        usemtl Tide
        f 1/1/1 2/2/1 3/3/1 4/4/1
        """;

    internal const string Fbx = """
        ; FBX 7.4.0 project file
        FBXHeaderExtension:  {
            FBXHeaderVersion: 1003
            FBXVersion: 7400
        }
        GlobalSettings:  {
            Version: 1000
            Properties70:  {
                P: "UpAxis", "int", "Integer", "",1
                P: "UpAxisSign", "int", "Integer", "",1
                P: "FrontAxis", "int", "Integer", "",2
                P: "FrontAxisSign", "int", "Integer", "",1
                P: "CoordAxis", "int", "Integer", "",0
                P: "CoordAxisSign", "int", "Integer", "",1
                P: "UnitScaleFactor", "double", "Number", "",1
            }
        }
        Objects:  {
            Geometry: 3001, "Geometry::Tide", "Mesh" {
                Vertices: *9 {
                    a: 0,0,0,100,0,0,0,100,0
                }
                PolygonVertexIndex: *3 {
                    a: 0,1,-3
                }
            }
            Model: 3002, "Model::Pier", "Mesh" {
                Properties70:  {
                    P: "Lcl Translation", "Lcl Translation", "", "A",200,0,0
                }
            }
        }
        Connections:  {
            C: "OO",3001,3002
            C: "OO",3002,0
        }
        """;

    internal static string WriteMaterial(Fixture f, string path = "Models/Pier.obj")
    {
        string folder = Path.GetDirectoryName(path) + "/";
        f.Put(folder + "materials/brick.mtl", "newmtl Tide\nKd 0.5 0.7 0.9\nmap_Kd tide.png\n");
        string image = f.Put(folder + "materials/tide.png", "");
        using var bitmap = new SKBitmap(32, 16);
        bitmap.Erase(SKColors.RoyalBlue);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(image, data.ToArray());
        return f.Put(path, "mtllib ./materials/brick.mtl\n" + Quad);
    }

    [Fact]
    public async Task ObjWithLibraryAndTextureUsesLocalRelativePathsAndIndependentIndices()
    {
        using var f = new Fixture();
        string path = WriteMaterial(f);
        var input = await new GeometryEngine().ImportAsync(path, Ct);
        Assert.Equal(3, input.Sources.Length);
        Assert.Equal(64, input.Sources[0].Hash.Length);
        var part = Assert.Single(input.Parts);
        Assert.Equal(2, part.Triangles);
        Assert.Equal(4, part.Vertices.Length);
        Assert.True(part.Has(MeshChannels.Normal));
        Assert.True(part.Has(MeshChannels.Uv0));
        Assert.All(part.Vertices, x => Assert.Equal(Vector3.UnitZ, x.Normal));
        Assert.Contains(part.Vertices, x => x.Position == new Vector3(-1,0,0) && x.Uv0 == Vector2.UnitY);
        Assert.Equal(0, part.Material);
        var material = Assert.Single(input.Materials);
        Assert.Equal("Tide", material.Name);
        Assert.Equal(.5f, material.Color.X, 3);
        Assert.Equal(0, material.Albedo?.Texture);
        Assert.Equal(32, Assert.Single(input.Textures).Image.Width);
        Assert.Null(input.ReadOnlyReason);
    }

    [Fact]
    public async Task FbxObjectTransformsConvertedFromCentimetresToWorldMetres()
    {
        using var f = new Fixture();
        var input = await new GeometryEngine().ImportAsync(f.Put("Tide.fbx", Fbx), Ct);
        Assert.Equal(1, input.TriangleCount);
        var part = Assert.Single(input.Parts);
        Assert.Equal("Pier", part.Name);
        Assert.Equal(3f, part.Vertices.Max(v => v.Position.X), 4);
        Assert.True(input.Features.Baked);
    }

    [Theory]
    [InlineData("damaged.fbx", "nonsense\n")]
    [InlineData("empty.obj", "v 1 2 3\n")]
    [InlineData("bad.obj", "v 0 0 0\nv 0 1 0\nv 1 0 0\nf 1 2 2500000\n")]
    [InlineData("escape.obj", "mtllib ../brick.mtl\n" + Quad)]
    [InlineData("external.obj", "mtllib https://example.org/a.mtl\n" + Quad)]
    public async Task BadInputsAreRejected(string name, string text)
    {
        using var f = new Fixture();
        var ex = await Assert.ThrowsAsync<MediaException>(() => new GeometryEngine().ImportAsync(f.Put(name, text), Ct));
        Assert.Contains(ex.Code, new[] { "mesh-invalid", "mesh-path", "mesh-empty", "mesh-index" });
    }

    [Fact]
    public async Task NeverExecuteAnUnverifiedWorkerAndReleaseFilesOnCancellation()
    {
        using var f = new Fixture();
        var exe = f.Put("MeshKit/Atlas.Mesh.exe", "broken");
        var ex = Assert.Throws<MediaException>(() => new MeshWorker(Ct, f.Project));
        Assert.Equal("mesh-engine", ex.Code);
        File.Delete(exe);
        using var cancel = new CancellationTokenSource();
        using var worker = new MeshWorker(cancel.Token);
        cancel.Cancel();
        Assert.Throws<OperationCanceledException>(() => worker.Codec(true, 0, 4, 1, 0, new byte[4]));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new GeometryEngine().ImportAsync(f.Put("cancel.obj", Quad), cancel.Token));
    }

    [Fact]
    public void WorkerReusesItsPipesAcrossCodecsAndRejectsOutOfRangeIndices()
    {
        using var worker = new MeshWorker(Ct);
        var vertices = Enumerable.Range(0, 3072).Select(i => (float)i).ToArray();
        var data = MemoryMarshal.AsBytes(vertices.AsSpan()).ToArray();
        var packed = worker.Codec(true, 0, 12, 1024, 0, data);
        Assert.True(packed.Length < data.Length);
        Assert.Equal(data, worker.Codec(false, 0, 12, 1024, 0, packed));
        var invalid = new MeshPart("Invalid", -1, MeshChannels.None, new MeshVertex[3], [0, 1, 3]);
        var ex = Assert.Throws<MediaException>(() => worker.ProcessPart(invalid, 1, 0, MeshOps.Fetch, [0,0,0]));
        Assert.Equal("mesh-index", ex.Code);
    }
}
