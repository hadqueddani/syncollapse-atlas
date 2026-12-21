using System.Numerics;
using static Atlas.Optimizer.Geometry.MeshLimits;
using J = System.Text.Json.JsonElement;

namespace Atlas.Optimizer.Geometry;

internal sealed partial class GltfData
{
    internal MeshTexture[] Textures()
    {
        var sources = root.Field("images");
        var images = new MeshImage[sources.Size(MaxTextures)];
        for (int i = 0; i < images.Length; i++)
        {
            Token.ThrowIfCancellationRequested();
            var node = sources[i];
            var uri = node.Value("uri");
            var name = node.Value("name", "Image " + (i + 1));
            int view = node.Number("bufferView");
            Require((view >= 0) != (uri.Length > 0));
            if (view >= 0)
            {
                var buffer = View(view);
                Count(buffer.Length, MaxTexture);
                images[i] = inputs.Image(name, buffer.ToArray());
            }
            else images[i] = uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase)
                ? inputs.Image(name, Embedded(uri, MaxTexture, true)) : inputs.ImageFile(uri, true);
            string mime = node.Value("mimeType");
            Require(mime == "" || !images[i].Present || mime == images[i].Mime);
        }

        var items = root.Field("textures");
        var textures = new MeshTexture[items.Size(MaxTextures)];
        for (int i = 0; i < textures.Length; i++)
        {
            var node = items[i];
            int s = node.Number("sampler"), image = node.Number("source");
            Require((uint)image < (uint)images.Length, "mesh-index");
            var sampler = s < 0 ? default : root.Field("samplers").At(s);
            int wrapS = sampler.Number("wrapS", 10497), wrapT = sampler.Number("wrapT", 10497);
            int min = sampler.Number("minFilter", 0), mag = sampler.Number("magFilter", 0);
            Require(wrapS is 10497 or 33071 or 33648 && wrapT is 10497 or 33071 or 33648 &&
                min is 0 or 9728 or 9729 or >= 9984 and <= 9987 && mag is 0 or 9728 or 9729);
            textures[i] = new(images[image], wrapS, wrapT, min, mag);
        }
        return textures;
    }

    internal MeshMaterial[] Materials(out bool approximate)
    {
        var array = root.Field("materials");
        var materials = new MeshMaterial[array.Size(MaxParts)];
        bool partial = false;
        MeshMap? Map(J obj, string property, string? strength = null)
        {
            var reference = obj.Field(property);
            if (!reference.Defined()) return null;
            if (reference.Field("extensions").Defined()) partial = true;
            return new(reference.Number("index"), reference.Number("texCoord", 0),
                strength == null ? 1 : reference.Scalar(strength, 1));
        }
        for (int i = 0; i < materials.Length; i++)
        {
            Token.ThrowIfCancellationRequested();
            var m = array[i];
            var pbr = m.Field("pbrMetallicRoughness");
            var extensions = m.Field("extensions");
            if (extensions.Defined() && extensions.EnumerateObject().Any(x => !x.NameEquals(Unlit))) partial = true;
            var color = Vector4.One;
            if (pbr.Field("baseColorFactor").Defined())
            {
                var rgba = pbr.Vector("baseColorFactor", 4);
                Require(rgba.All(v => v is >= 0 and <= 1));
                color = new(rgba[0], rgba[1], rgba[2], rgba[3]);
            }
            var emission = Vector3.Zero;
            if (m.Field("emissiveFactor").Defined())
            {
                var rgb = m.Vector("emissiveFactor", 3);
                Require(rgb.All(v => v is >= 0 and <= 1));
                emission = new(rgb[0], rgb[1], rgb[2]);
            }
            var alpha = m.Value("alphaMode", "OPAQUE") switch
            {
                "OPAQUE" => MeshAlpha.Opaque, "MASK" => MeshAlpha.Mask, "BLEND" => MeshAlpha.Blend,
                _ => throw new MediaException("mesh-invalid")
            };
            float metal = pbr.Scalar("metallicFactor", 1), rough = pbr.Scalar("roughnessFactor", 1);
            Require(metal is >= 0 and <= 1 && rough is >= 0 and <= 1);
            materials[i] = new(Label(m.Value("name"), "Material " + (i + 1)), color, metal, rough,
                Map(pbr, "baseColorTexture"), Map(pbr, "metallicRoughnessTexture"), Map(m, "normalTexture", "scale"),
                Map(m, "occlusionTexture", "strength"), Map(m, "emissiveTexture"), emission, alpha,
                m.Scalar("alphaCutoff", .5f), m.Flag("doubleSided"), extensions.Field(Unlit).Defined());
            Require(materials[i].Cutoff >= 0 && (materials[i].Occlusion?.Strength ?? 1) is >= 0 and <= 1);
        }
        approximate = partial;
        return materials;
    }
}
