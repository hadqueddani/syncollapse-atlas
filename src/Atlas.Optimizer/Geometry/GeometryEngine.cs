using System.Text.Json;
using System.Xml;
using Atlas.Infrastructure;
using static Atlas.Optimizer.Geometry.MeshLimits;

namespace Atlas.Optimizer.Geometry;

/// <summary>Optional versioned source. The resolver receives only validated paths relative to the model.
/// No fallback to the current checkout is allowed for missing historic sidecars.</summary>
public interface IGeometryContent
{
    Task<GeometryPayload> ReadAsync(string relative, int limit, CancellationToken ct);
}
public sealed record GeometryPayload(byte[] Data, long Modified, string Sha256);

public sealed partial class GeometryEngine
{
    // Large models can allocate hundreds of MiB. A batch, observer and inspector
    // share this admission gate, but camera renders run independently of import.
    static readonly SemaphoreSlim Work = new(1, 1);

    internal static async Task<T> RunAsync<T>(Func<T> work, CancellationToken ct)
    {
        await Work.WaitAsync(ct).ConfigureAwait(false);
        try { return await Task.Run(work, ct).ConfigureAwait(false); }
        finally { Work.Release(); }
    }

    public static bool CanRead(string path) => Path.GetExtension(path).ToLowerInvariant() is ".obj" or ".fbx" or ".gltf" or ".glb" or ".ply" or ".stl" or ".dae";

    public Task<MeshAsset> ImportAsync(string file, CancellationToken ct)
        => RunAsync(() => Read(file, ct), ct);

    public Task<MeshInspection> InspectRevisionAsync(string name, IGeometryContent resolver, CancellationToken ct) =>
        RunAsync(() =>
        {
            var path = Atlas.Core.RelativePath.Validate(name);
            Require(CanRead(path), "mesh-format");
            return Analyze(Decode(path,new MeshInputs(path,ct,resolver)),ct);
        },ct);

    internal static MeshAsset Read(string file, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var path = SafeFileSystem.ExistingFile(file);
        Require(CanRead(path), "mesh-format");
        return Decode(path,new MeshInputs(path,ct));
    }

    static MeshAsset Decode(string path, MeshInputs inputs)
    {
        var data = inputs.Main();
        Require(data.Length > 0, "mesh-empty");
        try
        {
            return Path.GetExtension(path).ToLowerInvariant() switch
            {
                ".dae" => ColladaScene.Read(inputs, data),
                ".stl" => StlScene.Read(inputs, data),
                ".ply" => PlyScene.Read(inputs, data),
                ".gltf" => GltfScene.Read(inputs, data, false),
                ".glb" => GltfScene.Read(inputs, data, true),
                ".fbx" => NativeScenes.Read(inputs, data, true),
                ".obj" => NativeScenes.Read(inputs, data, false),
                _ => throw new MediaException("mesh-format")
            };
        }
        catch (Exception ex) when (ex is JsonException or XmlException or ArgumentException or InvalidOperationException
            or EndOfStreamException or OverflowException or FormatException or IndexOutOfRangeException or KeyNotFoundException)
        {
            throw new MediaException("mesh-invalid", "", ex);
        }
    }
}
