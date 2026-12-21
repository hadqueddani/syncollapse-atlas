using System.Numerics;
using System.Text;
using Atlas.Core;
using SkiaSharp;
using Syncollapse.Atlas;
using static Atlas.Optimizer.Geometry.MeshLimits;

namespace Atlas.Optimizer.Geometry;

/// <summary>Optional self-contained companion asset in addition to the interchange files.
/// Write the verified, re-imported geometry of each level without retaining the whole chain.</summary>
internal sealed class UnityLodWriter(MeshStage stage,MeshRecipe recipe) : IDisposable
{
    const string Name = "Model.atlaslod", Limit = "mesh-unity-limit";
    FileStream? stream;
    BinaryWriter? writer;
    int vertices,triangles,parts;
    MeshMaterial[]? materials;

    internal static long Estimate(MeshRecipe recipe,MeshAsset asset)
    {
        if (!recipe.GenerateLods || !recipe.UnityGroup) return 0;
        Require(recipe.Levels.Length*asset.Parts.Length<=AtlasLodData.MaxParts && asset.Materials.Length<=AtlasLodData.MaxMaterials,Limit);
        var imageBytes = asset.Materials.Where(m=>m.Albedo?.Coordinates==0).Select(m=>m.Albedo!.Texture).Distinct()
            .Select(i=>asset.Textures[i].Image).Sum(t=>4L*t.Width*t.Height);
        Require(imageBytes<=4L*AtlasLodData.MaxPixels,Limit);
        return Math.Min(AtlasLodData.Limit,imageBytes+recipe.Levels.Length*(asset.BufferBytes+asset.TriangleCount*6L)+2*MiB);
    }

    internal void Append(int index,MeshAsset asset,CancellationToken ct)
    {
        if (index==0)
        {
            stream = stage.Create(Name);
            writer = new(stream,Encoding.UTF8,leaveOpen:true);
            Header(writer,asset,ct);
        }
        Require(parts==asset.Parts.Length && materials!=null && asset.Materials.SequenceEqual(materials), "mesh-verify");
        var w=writer!;
        vertices += asset.VertexCount; triangles += asset.TriangleCount;
        Require(vertices<=AtlasLodData.MaxVertices && triangles<=AtlasLodData.MaxTriangles,Limit);
        foreach (var part in asset.Parts)
        {
            ct.ThrowIfCancellationRequested();
            long size=4L*part.Vertices.Length*AtlasLodData.Stride((int)part.Channels)+4L*part.Indices.Length;
            Require(stream!.Position+size+1056<=AtlasLodData.Limit,Limit);
            Text(w,part.Name);
            w.Write(part.Material); w.Write((int)part.Channels); w.Write(part.Vertices.Length); w.Write(part.Triangles);
            for(int i=0;i<part.Vertices.Length;i++)
            {
                if((i&8191)==0)ct.ThrowIfCancellationRequested();
                ref readonly var v=ref part.Vertices[i];
                Three(w,v.Position);
                if(part.Has(MeshChannels.Normal))Three(w,v.Normal);
                if(part.Has(MeshChannels.Tangent))Four(w,v.Tangent);
                for(int uv=0;uv<4;uv++)if(part.Has((MeshChannels)(4<<uv)))
                {
                    var point=v.Uv(uv);
                    w.Write(point.X);w.Write(point.Y);
                }
                if(part.Has(MeshChannels.Color))Four(w,v.Color);
            }
            for(int i=0;i<part.Indices.Length;i++)
            {
                if((i&65535)==0)ct.ThrowIfCancellationRequested();
                w.Write(part.Indices[i]);
            }
        }
    }

    static void Text(BinaryWriter writer,string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        Require(bytes.Length<=1024,Limit);
        writer.Write(bytes.Length);writer.Write(bytes);
    }
    static void Three(BinaryWriter writer,Vector3 v) {writer.Write(v.X);writer.Write(v.Y);writer.Write(v.Z);}
    static void Four(BinaryWriter writer,Vector4 v) {writer.Write(v.X);writer.Write(v.Y);writer.Write(v.Z);writer.Write(v.W);}

    void Header(BinaryWriter w,MeshAsset asset,CancellationToken ct)
    {
        parts=asset.Parts.Length;
        materials=asset.Materials;
        var textures=materials.Where(m=>m.Albedo?.Coordinates==0).Select(m=>m.Albedo!.Texture).Distinct().ToArray();
        Require(textures.Length<=AtlasLodData.MaxImages && materials.Length<=AtlasLodData.MaxMaterials,Limit);
        bool approximate=asset.Features.ApproximateMaterials || materials.Any(m=>m.Alpha!=MeshAlpha.Opaque || m.Unlit ||
            m.DoubleSided || m.Albedo is { Coordinates: not 0 } || m.Normal!=null || m.MetalRough!=null ||
            m.Emissive!=null || m.Occlusion!=null || m.Emission!=Vector3.Zero);
        w.Write(AtlasLodData.Header);
        w.Write(recipe.Levels.Length);w.Write(textures.Length);w.Write(materials.Length);w.Write(parts);
        w.Write(approximate?1:0);
        foreach(var step in recipe.Levels)w.Write(step.Transition);
        long remaining=AtlasLodData.MaxPixels;
        foreach(int i in textures)
        {
            ct.ThrowIfCancellationRequested();
            var map=asset.Textures[i]; var img=map.Image;
            remaining-=(long)img.Width*img.Height;
            Require(remaining>=0 && img.Width<=8192 && img.Height<=8192,Limit);
            Text(w,img.Name);
            w.Write(img.Width);w.Write(img.Height);w.Write(map.WrapS);w.Write(map.WrapT);
            var info=new SKImageInfo(img.Width,img.Height,SKColorType.Rgba8888,SKAlphaType.Unpremul);
            using var data=new MemoryStream(img.Data,false);
            using var codec=SKCodec.Create(data)??throw new MediaException("mesh-texture");
            using var bitmap=new SKBitmap();
            Require(bitmap.TryAllocPixels(info),Limit);
            Require(codec.GetPixels(info,bitmap.GetPixels())==SKCodecResult.Success,"mesh-texture");
            // Raw Unity texture rows begin at the bottom of the image.
            var pixels=bitmap.GetPixelSpan();
            for(int y=img.Height-1;y>=0;y--)
            {
                if((y&255)==0)ct.ThrowIfCancellationRequested();
                w.Write(pixels.Slice(y*bitmap.RowBytes,img.Width*4));
            }
        }
        foreach(var m in materials)
        {
            Text(w,m.Name);w.Write(m.Albedo is { Coordinates:0 } a?Array.IndexOf(textures,a.Texture):-1);
            Four(w,m.Color);w.Write(m.Metal);w.Write(m.Roughness);
        }
    }

    internal void Finish(MeshLevel[] levels,CancellationToken ct)
    {
        var file=stream!;
        writer!.Flush();
        var digest=AtlasLodData.Signature(file,file.Length,ct);
        file.Write(digest);
        file.Flush(true);
        var review=AtlasLodData.Read(file,null,ct);
        Require(review.Triangles.SequenceEqual(levels.Select(x=>x.Triangles)) &&
            review.Vertices.SequenceEqual(levels.Select(x=>x.Vertices)) &&
            review.Thresholds.SequenceEqual(recipe.Levels.Select(x=>x.Transition)),"mesh-verify");
        stage.Verified(Name,file,ct);
        Dispose();
    }
    public void Dispose()
    {
        writer?.Dispose();
        stream?.Dispose();
        stream=null;writer=null;
    }
}
