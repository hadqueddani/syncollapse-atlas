using Atlas.Optimizer;
using Atlas.Optimizer.Geometry;

namespace Atlas.Engineering;

/// <summary>Common source-domain facts. Imported Unity meshes and measured GPU allocations are separate evidence.</summary>
public sealed partial class GeometryEvidence(GeometryEngine engine)
{
    public async Task<ModelFacts> InspectAsync(string path, CancellationToken ct)
    {
        var model = await engine.ImportAsync(path,ct).ConfigureAwait(false);
        return new(model.TriangleCount, model.BufferBytes);
    }

    // Four canonical depth views make the descriptor independent of index order, material and uniform scale.
    // It is a similarity hint. Only file hashes establish byte equality.
    public async Task<Fingerprint> ShapeAsync(string path, CancellationToken ct)
    {
        var model = await engine.ImportAsync(path,ct).ConfigureAwait(false);
        var bounds = model.Parts.Select(p => MeshBounds.From(p.Vertices)).Aggregate((a,b) => a.With(b));
        if (bounds.Extent <= 1e-12f) throw new MediaException("mesh-empty");
        const int size = 16;
        var renderer = new MeshRenderer();
        var samples = new byte[4*size*size];
        int at = 0, active = 0;
        foreach (var direction in new[] { CameraView.Front, CameraView.Side, CameraView.Top, CameraView.Home })
        {
            var camera = new MeshCamera(bounds.Center, bounds.Extent * (direction == CameraView.Home ? 1.7f : 1.045f),0,0,true).Look(direction);
            var view = new MeshView(model,bounds,camera,Mode:MeshMode.Backfaces,Grid:false,Textures:false,Moving:true);
            using var frame = await renderer.RenderAsync(view,size,size,ct).ConfigureAwait(false);
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                if (frame.DepthAt(x,y) is float depth)
                {
                    var normalized = (camera.Distance - depth) / bounds.Extent;
                    samples[at] = (byte)Math.Clamp(MathF.Round(151 + normalized * 120), 1, 255);
                    active++;
                }
                at++;
            }
        }
        if (active < 5) throw new MediaException("mesh-empty");
        return new(SimilarityKind.Shape,size,size*4,0,samples,$"{model.TriangleCount:N0} △ · {model.VertexCount:N0} v",
            model.Sources.Skip(1).Where(x=>x.Relative.EndsWith(".bin",StringComparison.OrdinalIgnoreCase)).ToArray());
    }
}
