using System.Numerics;
using Atlas.Optimizer;
using Atlas.Optimizer.Geometry;

namespace Atlas.Tests;

public class GeometryTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;
    internal static MeshPart Grid(int segments, float height = 0, string name = "Jetty")
    {
        var edge = segments + 1;
        var points = new MeshVertex[edge*edge];
        var indices = new int[segments*segments*6];
        int start = 0;
        for (int y = 0; y < edge; y++)
        for (int x = 0; x < edge; x++)
        {
            int n = y*edge+x;
            float u = x/(float)segments, v = y/(float)segments;
            points[n] = new()
            {
                Position = new(u,v,height * MathF.Sin(6*u) * MathF.Sin(6*v)),
                Normal = Vector3.UnitZ, Uv0 = new(u, 1-v), Color = new(u,v,.5f,1)
            };
            if (x == segments || y == segments) continue;
            indices[start++] = n; indices[start++] = n+1; indices[start++] = n+edge;
            indices[start++] = n+edge; indices[start++] = n+1; indices[start++] = n+edge+1;
        }
        return new(name, 0, MeshChannels.Normal | MeshChannels.Uv0 | MeshChannels.Color, points, indices);
    }

    internal static MeshAsset Model(params MeshPart[] parts)
        => new("", [], parts, [new("Limestone", Vector4.One)], [], new());

    [Fact]
    public async Task PlanarGridReachesTargetPreservesAttributesAndLockedLocations()
    {
        var source = Grid(64);
        var engine = new GeometryEngine();
        var inspection = await engine.AnalyzeAsync(Model(source), Ct);
        Assert.Equal(1, inspection.Topology[0].SurfaceArea, 6);
        Assert.Equal(256, inspection.Topology[0].OpenEdges);
        Assert.Empty(inspection.Findings);
        var recipe = new MeshRecipe { TargetTriangles = 1800, Regions = [new(-1,.5f,.5f,0,.1f)] };
        var preview = await engine.SimplifyAsync(inspection, recipe, -1, Ct);
        Assert.Equal(8192, source.Triangles);
        Assert.InRange(preview.Model.TriangleCount, 1780, 1800);
        Assert.True(preview.RelativeError <= recipe.Error);
        Assert.Equal(source.Channels, preview.Model.Channels);
        var part = Assert.Single(preview.Model.Parts);
        Assert.Equal(0, part.Material);
        Assert.All(part.Indices, i => Assert.InRange(i, 0, part.Vertices.Length - 1));
        Assert.All(part.Vertices, v =>
        {
            Assert.Equal(Vector3.UnitZ, v.Normal);
            Assert.Equal(new Vector2(v.Position.X, 1-v.Position.Y), v.Uv0);
            Assert.Equal(new Vector4(v.Position.X,v.Position.Y,.5f,1), v.Color);
        });
        var actual = part.Vertices.ToHashSet();
        foreach (var v in source.Vertices)
            if (v.Position.X is 0 or 1 || v.Position.Y is 0 or 1 || Vector3.Distance(v.Position, new(.5f,.5f,0)) <= .1f)
                Assert.Contains(v, actual);
        Assert.Equal(0, preview.Model.TotalBytes);
    }

    [Fact]
    public async Task CoincidentPositionsWithDifferentUvNormalTangentOrColorStaySeparate()
    {
        var simple = Grid(1);
        var a = simple.Vertices[0];
        var b = simple.Vertices[1];
        var c = simple.Vertices[2];
        a.Tangent = new Vector4(1,0,0,1);
        var positions = new[] { a, b, c, a, a, a, a, a };
        positions[3].Uv0 = new(.3f,.2f);
        positions[4].Color = Vector4.One;
        positions[5].Normal = -Vector3.UnitZ;
        positions[6].Tangent.W = -1;
        var part = simple with
        {
            Vertices = positions, Indices = [0,1,2, 3,1,2, 4,1,2, 5,1,2, 6,1,2, 7,1,2],
            Channels = simple.Channels | MeshChannels.Tangent
        };
        var engine = new GeometryEngine();
        var result = await engine.AnalyzeAsync(Model(part), Ct);
        Assert.Contains(result.Findings, x => x.Issue == GeometryIssue.UvSeams && x.Count == 1);
        Assert.Contains(result.Findings, x => x.Issue == GeometryIssue.RepeatedVertices && x.Count == 1);
        Assert.Contains(result.Findings, x => x.Issue == GeometryIssue.RepeatedFaces && x.Count == 5);
        Assert.Contains(result.Findings, x => x.Issue == GeometryIssue.NonManifold);
        var updated = await engine.SimplifyAsync(result, MeshRecipe.For(GeometryPreset.GeometryCleanup), -1, Ct);
        Assert.Equal(7, updated.Model.VertexCount);
        var vertices = updated.Model.Parts[0].Vertices;
        Assert.All(positions, v => Assert.Contains(v, vertices));
    }

    [Fact]
    public async Task ProtectedSubmeshesStayIntactAndExactDegeneratesCanBeRemoved()
    {
        var a = Grid(2);
        var b = Grid(3);
        b = b with { Indices = [..b.Indices, 0, 0, 1] };
        var engine = new GeometryEngine();
        var source = await engine.AnalyzeAsync(Model(a,b,a), Ct);
        Assert.Contains(source.Findings, i => i.Issue == GeometryIssue.DegenerateFaces);
        Assert.Contains(source.Findings, i => i.Issue == GeometryIssue.RepeatedPart && i.RelatedPart == 0);
        Assert.True(source.Topology[0].Marks.All(v => v.HasFlag(VertexMark.Shared)));
        var recipe = MeshRecipe.For(GeometryPreset.GeometryCleanup) with { Regions = [new(0)] };
        var reduced = await engine.SimplifyAsync(source, recipe, -1, Ct);
        Assert.Same(a, reduced.Model.Parts[0]);
        Assert.Equal(18, reduced.Model.Parts[1].Triangles);
        Assert.Equal(19, b.Triangles);
    }

    [Fact]
    public async Task LodStepsUseOriginalMeshRelativeBudgetsAndRealTransitionHeights()
    {
        var engine = new GeometryEngine();
        var source = await engine.AnalyzeAsync(Model(Grid(48)), Ct);
        var recipe = MeshRecipe.For(GeometryPreset.LodGeneration);
        recipe.Validate();
        int prior = int.MaxValue;
        for (int n = 0; n < recipe.Levels.Length; n++)
        {
            var updated = await engine.SimplifyAsync(source, recipe, n, Ct);
            Assert.True(updated.Model.TriangleCount < prior);
            Assert.InRange(updated.Model.TriangleCount, updated.Target - 8, updated.Target);
            prior = updated.Model.TriangleCount;
            Assert.Equal(n, recipe.SelectLod(recipe.Levels[n].Transition));
        }
        Assert.Equal(-1, recipe.SelectLod(.01f));
        Assert.Equal(0, recipe.SelectLod(.33f, 2));
        var invalid = recipe with { Levels = [new(100,.3f,0,1), new(50,.4f,.1f,2)] };
        Assert.Throws<MediaException>(() => invalid.Validate());
    }

    [Fact]
    public async Task BidirectionalSurfaceSamplesMeasureKnownTranslationAndLeaveUnsampledFacesUncolored()
    {
        var a = Grid(5);
        var b = Grid(8);
        for (int i = 0; i < b.Vertices.Length; i++) b.Vertices[i].Position.Z = .125f;
        var engine = new GeometryEngine();
        var result = await engine.MeasureAsync(Model(a), Model(b), Ct, 35);
        Assert.Equal(.125, result.Peak, 5);
        Assert.Equal(.125, result.Rms, 5);
        Assert.Equal(.125, result.Normalized!.Value, 5);
        Assert.True(result.Original.Partial);
        Assert.Equal(280, result.Samples);
        Assert.Equal(15, result.Original.FaceError[0].Count(x => x == -1));
        var equal = await engine.MeasureAsync(Model(a), Model(Grid(9)), Ct);
        Assert.InRange(equal.Peak, 0, .000001);
        Assert.False(equal.Candidate.Partial);
    }

    [Fact]
    public async Task AnimatedAndUnexpectedAttributesNeverEnterSimplifier()
    {
        var engine = new GeometryEngine();
        foreach (var f in new MeshFeatures[] { new(Bones:1), new(Shapes:1), new(Animations:1), new(Weights:2), new(ExtraChannels:1) })
        {
            var source = await engine.AnalyzeAsync(Model(Grid(3)) with { Features = f }, Ct);
            var ex = await Assert.ThrowsAsync<MediaException>(() => engine.SimplifyAsync(source, new(), -1, Ct));
            Assert.Equal(source.Asset.ReadOnlyReason, ex.Code);
        }
        Assert.All(Enum.GetValues<GeometryPreset>(), p => MeshRecipe.For(p).Validate());
    }
}
