using System.Numerics;
using System.Security.Cryptography;
using Atlas.Optimizer.Geometry;
using static Atlas.Tests.GeometryTests;

namespace Atlas.Tests;

public class MeshRendererTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;
    static string Digest(MeshPicture picture) => Convert.ToHexString(SHA256.HashData(
        picture.Frame.Bgra.AsSpan(0, picture.Width*picture.Height*4)));

    [Fact]
    public async Task NineViewsShowDistinctDataAndPickTheVisibleTriangle()
    {
        var inspection = await new GeometryEngine().AnalyzeAsync(Model(Grid(6)), Ct);
        var camera = MeshCamera.Fit(inspection.Bounds).Look(CameraView.Front);
        var renderer = new MeshRenderer();
        var view = new MeshView(inspection.Asset,inspection.Bounds,camera,Grid:false);
        var signatures = new HashSet<string>();
        foreach (var mode in Enum.GetValues<MeshMode>())
        {
            using var result = await renderer.RenderAsync(view with { Mode = mode }, 210,210,Ct);
            var hit = result.Pick(105,105);
            Assert.NotNull(hit);
            Assert.Equal(0, hit.Part);
            Assert.False(hit.Candidate);
            Assert.InRange(hit.Triangle,0,71);
            Assert.InRange(Vector3.Distance(hit.Point,new(.5f,.5f,0)),0,.01f);
            Assert.Null(result.Pick(1,1));
            Assert.True(signatures.Add(Digest(result)), mode.ToString());
        }
    }

    [Fact]
    public async Task TwoCameraPanelsUseSameCoordinatesAndSilhouettesDistinguishUncoveredPixels()
    {
        var a = Model(Grid(3));
        var b = Model(Grid(3));
        for (int i = 0; i < b.Parts[0].Vertices.Length; i++) b.Parts[0].Vertices[i].Position.X += .25f;
        var bounds = new MeshBounds(Vector3.Zero,new(1.25f,1,0));
        var camera = MeshCamera.Fit(bounds).Look(CameraView.Front) with { Orthographic = true };
        var renderer = new MeshRenderer();
        var view = new MeshView(a,bounds,camera,b,Compare:MeshCompare.SideBySide,Grid:false);
        using var images = await renderer.RenderAsync(view,480,240,Ct);
        var left = images.Pick(120,120);
        var right = images.Pick(360,120);
        Assert.NotNull(left);
        Assert.NotNull(right);
        Assert.False(left.Candidate);
        Assert.True(right.Candidate);
        Assert.Equal(left.Point, right.Point);
        var distinct = new HashSet<string>();
        foreach (var mode in Enum.GetValues<MeshCompare>())
        {
            using var result = await renderer.RenderAsync(view with { Compare = mode },240,240,Ct);
            Assert.True(distinct.Add(Digest(result)), mode.ToString());
            if (mode != MeshCompare.Silhouettes) continue;
            Assert.True(result.Colors.Contains(0xff3695ffu));
            Assert.True(result.Colors.Contains(0xff4c5d71u));
            Assert.True(result.Colors.Contains(0xffe8edf1u));
        }
    }

    [Fact]
    public async Task NearPlaneClippingAndDepthWorkWithoutDrawingBehindTheCamera()
    {
        var back = Grid(2);
        var front = Grid(2);
        foreach (ref var v in front.Vertices.AsSpan()) v.Position.Z += .2f;
        var model = Model(front,back);
        var bounds = new MeshBounds(Vector3.Zero,new(1,1,.2f));
        var renderer = new MeshRenderer();
        var view = new MeshView(model,bounds,MeshCamera.Fit(bounds).Look(CameraView.Front),Grid:false);
        using var image = await renderer.RenderAsync(view,320,220,Ct);
        Assert.Equal(0, image.Pick(160,110)!.Part);
        var camera = view.Camera.AtDistance(.05f);
        using var close = await renderer.RenderAsync(view with { Camera = camera },320,220,Ct);
        Assert.Equal(1, close.Pick(160,110)!.Part);
        using var clipped = await renderer.RenderAsync(view with { Camera = camera.Orbit(.5f,0) },320,220,Ct);
        Assert.Contains(clipped.Id.Take(320*220),x => x != 0);
        using var isolated = await renderer.RenderAsync(view with { Part = 1, Isolate = true },320,220,Ct);
        Assert.Equal(1,isolated.Pick(160,110)!.Part);
    }

    [Fact]
    public async Task ProceduralMarkerLoadsSharedTextureAndSupportsInteractiveCancellation()
    {
        string path = Path.Combine(SampleTests.Sample, "Assets/Harbor/Markers/Breakwater.obj");
        var engine = new GeometryEngine();
        var marker = await engine.InspectAsync(path, Ct);
        Assert.Equal(36248,marker.Asset.TriangleCount);
        Assert.Equal(17,marker.Asset.Parts.Length);
        Assert.True(Assert.Single(marker.Asset.Textures).Image.Present);
        var camera = MeshCamera.Fit(marker.Bounds);
        var renderer = new MeshRenderer();
        var view = new MeshView(marker.Asset,marker.Bounds,camera);
        using var image = await renderer.RenderAsync(view,420,370,Ct);
        using var solid = await renderer.RenderAsync(view with { Textures = false },420,370,Ct);
        Assert.NotEqual(Digest(image), Digest(solid));
        using var token = new CancellationTokenSource();
        token.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => renderer.RenderAsync(view,400,400,token.Token));
    }
}
