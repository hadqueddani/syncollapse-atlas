using System;
using System.IO;
using System.Threading;
using UnityEditor.AssetImporters;
using UnityEngine;
using UnityEngine.Rendering;

namespace Syncollapse.Atlas
{
    // Unity owns the import artifact. Never write project files, change scenes or regenerate metadata here.
    [ScriptedImporter(1, AtlasLodData.Extension)]
    public sealed class AtlasLodImporter : ScriptedImporter
    {
        public override void OnImportAsset(AssetImportContext context)
        {
            try
            {
                using(var input=new FileStream(AtlasPaths.Asset(context.assetPath),FileMode.Open,FileAccess.Read,FileShare.Read,131072))
                {
                    // Validate the entire asset before allocating a Unity object.
                    AtlasLodData.Read(input,null,CancellationToken.None);
                    var builder=new Builder(context);
                    AtlasLodData.Read(input,builder,CancellationToken.None);
                    builder.Finish();
                }
            }
            catch(Exception ex) when(ex is IOException || ex is InvalidDataException || ex is ArgumentException ||
                ex is UnauthorizedAccessException || ex is InvalidOperationException || ex is OverflowException)
            {
                context.LogImportError("Atlas LOD import failed. Check file integrity, dimensions and the companion version. "+ex.GetType().Name);
            }
        }

        sealed class Builder : AtlasLodData.IConsumer
        {
            readonly AssetImportContext ctx;
            GameObject root;
            Transform[] levels;
            LOD[] lods;
            Material[] materials;
            Texture2D[] textures;
            Shader shader;
            Material fallback;
            public Builder(AssetImportContext context)=>ctx=context;

            public void Start(AtlasLodData.Overview record)
            {
                var pipeline=GraphicsSettings.currentRenderPipeline;
                shader=pipeline && pipeline.defaultMaterial ? pipeline.defaultMaterial.shader : Shader.Find("Standard");
                if(!shader)shader=Shader.Find("Unlit/Texture");
                if(!shader)throw new InvalidOperationException("No compatible shader.");
                root=new GameObject(Path.GetFileNameWithoutExtension(ctx.assetPath));
                ctx.AddObjectToAsset("atlas-root",root);
                ctx.SetMainObject(root);
                textures=new Texture2D[record.Images];
                materials=new Material[record.Materials];
                lods=new LOD[record.Thresholds.Length];
                levels=new Transform[lods.Length];
                for(int i=0;i<lods.Length;i++)
                {
                    levels[i]=new GameObject("LOD"+i).transform;
                    levels[i].SetParent(root.transform,false);
                    lods[i]=new LOD(record.Thresholds[i],new Renderer[record.Parts]);
                }
                if(record.Approximate)ctx.LogImportWarning("Atlas imported base colors and compatible UV0 color maps. Review advanced materials in the target render pipeline.");
            }
            public void Texture(int index,AtlasLodData.Image image)
            {
                var texture=new Texture2D(image.Width,image.Height,TextureFormat.RGBA32,true,false)
                {name=image.Name,wrapModeU=Wrap(image.S),wrapModeV=Wrap(image.T)};
                ctx.AddObjectToAsset("texture-"+index,texture);
                texture.SetPixelData(image.Rgba,0);
                texture.Apply(true,true);
                textures[index]=texture;
            }
            static TextureWrapMode Wrap(int mode)=>mode==33071 ? TextureWrapMode.Clamp :
                mode==33648 ? TextureWrapMode.Mirror : TextureWrapMode.Repeat;

            public void Surface(int index,AtlasLodData.Material entry)
            {
                var material=new Material(shader){name=entry.Name};
                ctx.AddObjectToAsset("material-"+index,material);
                var color=new Color(entry.Red,entry.Green,entry.Blue,entry.Alpha).gamma;
                if(material.HasProperty("_BaseColor"))material.SetColor("_BaseColor",color);
                else if(material.HasProperty("_Color"))material.SetColor("_Color",color);
                if(entry.BaseMap>=0)
                {
                    var map=textures[entry.BaseMap];
                    if(material.HasProperty("_BaseMap"))material.SetTexture("_BaseMap",map);
                    else if(material.HasProperty("_BaseColorMap"))material.SetTexture("_BaseColorMap",map);
                    else if(material.HasProperty("_MainTex"))material.SetTexture("_MainTex",map);
                }
                if(material.HasProperty("_Metallic"))material.SetFloat("_Metallic",entry.Metal);
                if(material.HasProperty("_Smoothness"))material.SetFloat("_Smoothness",1-entry.Rough);
                else if(material.HasProperty("_Glossiness"))material.SetFloat("_Glossiness",1-entry.Rough);
                materials[index]=material;
            }

            public void Geometry(int level,int index,AtlasLodData.Part part)
            {
                var node=new GameObject(part.Name);
                node.transform.SetParent(levels[level],false);
                var mesh=new Mesh {name=part.Name,indexFormat=part.Count<=65535?IndexFormat.UInt16:IndexFormat.UInt32};
                ctx.AddObjectToAsset("mesh-"+level+"-"+index,mesh);
                var points=new Vector3[part.Count];
                var normals=part.Has(1)?new Vector3[part.Count]:null;
                var tangents=part.Has(2)?new Vector4[part.Count]:null;
                var colors=part.Has(64)?new Color[part.Count]:null;
                var uv=new Vector2[4][];
                for(int j=0;j<4;j++)if(part.Has(4<<j))uv[j]=new Vector2[part.Count];
                int k=0;
                var a=part.Data;
                for(int i=0;i<part.Count;i++)
                {
                    // Mirror X from right-handed Y-up. Flipping texture V and mirroring the
                    // frame both invert tangent handedness, so the two sign changes cancel.
                    points[i]=new Vector3(-a[k++],a[k++],a[k++]);
                    if(normals!=null)normals[i]=new Vector3(-a[k++],a[k++],a[k++]);
                    if(tangents!=null)tangents[i]=new Vector4(-a[k++],a[k++],a[k++],a[k++]);
                    for(int j=0;j<4;j++)if(uv[j]!=null)uv[j][i]=new Vector2(a[k++],1-a[k++]);
                    if(colors!=null)colors[i]=new Color(a[k++],a[k++],a[k++],a[k++]);
                }
                mesh.vertices=points;
                if(normals!=null)mesh.normals=normals;
                if(tangents!=null)mesh.tangents=tangents;
                for(int j=0;j<4;j++)if(uv[j]!=null)mesh.SetUVs(j,uv[j]);
                if(colors!=null)mesh.colors=colors;
                var indices=part.Indices;
                for(int i=0;i<indices.Length;i+=3)
                {
                    int other=indices[i+1];
                    indices[i+1]=indices[i+2];
                    indices[i+2]=other;
                }
                mesh.triangles=indices;
                if(normals==null)mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                node.AddComponent<MeshFilter>().sharedMesh=mesh;
                var renderer=node.AddComponent<MeshRenderer>();
                if(part.Material<0 && !fallback)
                {
                    fallback=new Material(shader){name="Default"};
                    ctx.AddObjectToAsset("fallback",fallback);
                }
                renderer.sharedMaterial=part.Material<0?fallback:materials[part.Material];
                lods[level].renderers[index]=renderer;
            }
            public void Finish()
            {
                var group=root.AddComponent<LODGroup>();
                group.SetLODs(lods);
                group.RecalculateBounds();
                if(group.lodCount!=lods.Length || !(group.size>0))throw new InvalidDataException();
            }
        }
    }
}
