using System.Numerics;
using System.Text.Json.Nodes;
using static Atlas.Optimizer.Geometry.MeshLimits;
using static Atlas.Optimizer.Geometry.GltfData;

namespace Atlas.Optimizer.Geometry;

internal sealed partial class GltfWriter
{
    void Materials(JsonObject root)
    {
        var images = new JsonArray();
        var samplers = new JsonArray();
        var textures = new JsonArray();
        var materialArray = new JsonArray();
        Dictionary<MeshImage,int> index = [];
        foreach (var texture in model.Textures)
        {
            ct.ThrowIfCancellationRequested();
            var image = texture.Image;
            Require(image.Present, "mesh-texture");
            if (!index.TryGetValue(image, out int source))
            {
                Require(image.Mime is "image/png" or "image/jpeg", "mesh-texture");
                views.Add(new JsonObject { ["buffer"] = 0, ["byteOffset"] = Append(image.Data), ["byteLength"] = image.Data.Length });
                index[image] = source = images.Count;
                images.Add(new JsonObject { ["name"] = image.Name, ["bufferView"] = views.Count - 1, ["mimeType"] = image.Mime });
            }
            var sampler = new JsonObject { ["wrapS"] = texture.WrapS, ["wrapT"] = texture.WrapT };
            if (texture.MinFilter > 0) sampler["minFilter"] = texture.MinFilter;
            if (texture.MagFilter > 0) sampler["magFilter"] = texture.MagFilter;
            textures.Add(new JsonObject { ["source"] = source, ["sampler"] = samplers.Count });
            samplers.Add(sampler);
        }
        if (images.Count > 0)
        {
            root["images"] = images;
            root["textures"] = textures;
            root["samplers"] = samplers;
        }

        static void Link(JsonObject destination, string key, MeshMap? map, string? property = null)
        {
            if (map == null) return;
            var info = new JsonObject { ["index"] = map.Texture, ["texCoord"] = map.Coordinates };
            if (property != null) info[property] = map.Strength;
            destination[key] = info;
        }
        foreach (var material in model.Materials)
        {
            ct.ThrowIfCancellationRequested();
            var color = material.Color;
            Require(Vector4.Clamp(color, Vector4.Zero, Vector4.One) == color, "mesh-color");
            var pbr = new JsonObject
            {
                ["baseColorFactor"] = new JsonArray(color.X,color.Y,color.Z,color.W),
                ["metallicFactor"] = material.Metal, ["roughnessFactor"] = material.Roughness
            };
            Link(pbr,"baseColorTexture",material.Albedo);
            Link(pbr,"metallicRoughnessTexture",material.MetalRough);
            var m = new JsonObject
            {
                ["name"] = material.Name, ["pbrMetallicRoughness"] = pbr,
                ["emissiveFactor"] = new JsonArray(material.Emission.X, material.Emission.Y, material.Emission.Z),
                ["alphaMode"] = material.Alpha.ToString().ToUpperInvariant(), ["doubleSided"] = material.DoubleSided
            };
            Link(m,"normalTexture",material.Normal,"scale");
            Link(m,"occlusionTexture",material.Occlusion,"strength");
            Link(m,"emissiveTexture",material.Emissive);
            if (material.Alpha == MeshAlpha.Mask) m["alphaCutoff"] = material.Cutoff;
            if (material.Unlit)
            {
                used.Add(Unlit);
                m["extensions"] = new JsonObject { [Unlit] = new JsonObject() };
            }
            materialArray.Add(m);
        }
        if (materialArray.Count > 0) root["materials"] = materialArray;
    }
}
