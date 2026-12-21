#nullable disable
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

// This reader is shared by the desktop verifier and the optional Unity editor importer.
// All records are little-endian and bounded. No paths, asset references, code or serialized
// object graphs are accepted. The digest checks transport integrity, not authorship.
namespace Syncollapse.Atlas
{
    internal static class AtlasLodData
    {
        public const int Limit=384*1024*1024, MaxParts=2048, MaxVertices=4000000, MaxTriangles=4000000;
        public const int MaxPixels=32*1024*1024, MaxMaterials=512, MaxImages=128;
        public const string Extension="atlaslod";
        public static readonly byte[] Header=Encoding.ASCII.GetBytes("ATLOD001");
        static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);

        public sealed class Overview
        {
            public float[] Thresholds;
            public int Images,Materials,Parts;
            public int[] Triangles,Vertices;
            public bool Approximate;
        }
        public sealed class Image
        {
            public string Name;
            public int Width,Height,S,T;
            public byte[] Rgba;
        }
        public sealed class Material
        {
            public string Name;
            public int BaseMap;
            public float Red,Green,Blue,Alpha,Metal,Rough;
        }
        public sealed class Part
        {
            public string Name;
            public int Material,Channels,Count;
            public float[] Data;
            public int[] Indices;
            public bool Has(int channel)=>(Channels&channel)!=0;
        }
        public interface IConsumer
        {
            void Start(Overview record);
            void Texture(int index,Image image);
            void Surface(int index,Material material);
            void Geometry(int level,int index,Part part);
        }

        static void Check(bool test)
        {
            if(!test)throw new InvalidDataException("Invalid or unsupported Atlas LOD data.");
        }
        static int Range(int value,int max,int min=0)
        {
            Check(value>=min && value<=max);
            return value;
        }
        static string Name(BinaryReader reader)
        {
            var length=Range(reader.ReadInt32(),1024);
            var data=reader.ReadBytes(length);
            Check(length==data.Length);
            var value=Utf8.GetString(data);
            foreach(char c in value)Check(!char.IsControl(c) && !(c>='\u202a' && c<='\u202e') && !(c>='\u2066' && c<='\u2069'));
            return value;
        }
        static float Unit(BinaryReader r)
        {
            float value=r.ReadSingle();
            Check(value>=0 && value<=1);
            return value;
        }
        public static int Stride(int mask)
        {
            int n=3;
            if((mask&1)!=0)n+=3;
            if((mask&2)!=0)n+=4;
            for(int i=0;i<4;i++)if((mask&(4<<i))!=0)n+=2;
            if((mask&64)!=0)n+=4;
            return n;
        }
        static int Wrap(int mode)
        {
            Check(mode==10497 || mode==33071 || mode==33648);
            return mode;
        }

        public static byte[] Signature(Stream stream,long size,CancellationToken ct)
        {
            Check(stream.CanSeek && size>=24 && size<=Limit);
            stream.Position=0;
            using(var hash=SHA256.Create())
            {
                var scratch=new byte[131072];
                while(size>0)
                {
                    ct.ThrowIfCancellationRequested();
                    int n=stream.Read(scratch,0,(int)Math.Min(scratch.Length,size));
                    Check(n>0);
                    hash.TransformBlock(scratch,0,n,scratch,0);
                    size-=n;
                }
                hash.TransformFinalBlock(Array.Empty<byte>(),0,0);
                return hash.Hash;
            }
        }
        public static Overview Read(Stream stream,IConsumer consumer,CancellationToken ct)
        {
            long end=stream.Length-32;
            var digest=Signature(stream,end,ct);
            foreach(var b in digest)Check(b==stream.ReadByte());
            stream.Position=0;
            using(var r=new BinaryReader(stream,Utf8,true))
            {
                foreach(var b in Header)Check(b==r.ReadByte());
                int count=Range(r.ReadInt32(),8,2);
                var doc=new Overview
                {
                    Images=Range(r.ReadInt32(),MaxImages),Materials=Range(r.ReadInt32(),MaxMaterials),
                    Parts=Range(r.ReadInt32(),MaxParts/count,1),Approximate=Range(r.ReadInt32(),1)!=0,
                    Thresholds=new float[count],Triangles=new int[count],Vertices=new int[count]
                };
                for(int i=0;i<count;i++)
                {
                    doc.Thresholds[i]=Unit(r);
                    if(i>0)Check(doc.Thresholds[i]<doc.Thresholds[i-1]);
                }
                consumer?.Start(doc);
                int pixels=0;
                for(int i=0;i<doc.Images;i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var image=new Image { Name=Name(r),Width=Range(r.ReadInt32(),8192,1),Height=Range(r.ReadInt32(),8192,1),
                        S=Wrap(r.ReadInt32()),T=Wrap(r.ReadInt32()) };
                    int n=image.Width*image.Height;
                    pixels=Range(pixels+n,MaxPixels);
                    Check(n*4L<=end-stream.Position);
                    if(consumer==null)stream.Position+=n*4;
                    else
                    {
                        image.Rgba=r.ReadBytes(n*4);
                        Check(image.Rgba.Length==n*4);
                        consumer.Texture(i,image);
                    }
                }
                for(int i=0;i<doc.Materials;i++)
                {
                    var material=new Material {Name=Name(r),BaseMap=Range(r.ReadInt32(),doc.Images-1,-1),
                        Red=Unit(r),Green=Unit(r),Blue=Unit(r),Alpha=Unit(r),Metal=Unit(r),Rough=Unit(r)};
                    consumer?.Surface(i,material);
                }
                int vertices=0,triangles=0;
                for(int i=0;i<count;i++)
                for(int j=0;j<doc.Parts;j++)
                {
                    ct.ThrowIfCancellationRequested();
                    var part=new Part {Name=Name(r),Material=Range(r.ReadInt32(),doc.Materials-1,-1),
                        Channels=Range(r.ReadInt32(),127),Count=Range(r.ReadInt32(),MaxVertices,1)};
                    int faces=Range(r.ReadInt32(),MaxTriangles,1);
                    vertices=Range(vertices+part.Count,MaxVertices);
                    triangles=Range(triangles+faces,MaxTriangles);
                    doc.Vertices[i]+=part.Count;
                    doc.Triangles[i]+=faces;
                    int values=part.Count*Stride(part.Channels);
                    Check(4L*(values+3L*faces)<=end-stream.Position);
                    if(consumer!=null)part.Data=new float[values];
                    for(int k=0;k<values;k++)
                    {
                        if((k&65535)==0)ct.ThrowIfCancellationRequested();
                        float value=r.ReadSingle();
                        Check(Math.Abs(value)<=1e9f);
                        if(consumer!=null)part.Data[k]=value;
                    }
                    if(consumer!=null)part.Indices=new int[faces*3];
                    for(int k=0;k<faces*3;k++)
                    {
                        if((k&65535)==0)ct.ThrowIfCancellationRequested();
                        int index=Range(r.ReadInt32(),part.Count-1);
                        if(consumer!=null)part.Indices[k]=index;
                    }
                    consumer?.Geometry(i,j,part);
                }
                Check(stream.Position==end);
                return doc;
            }
        }
    }
}
