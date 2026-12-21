using System.Numerics;
using System.Text;
using Atlas.Infrastructure;
using Atlas.Optimizer.Geometry;
using SkiaSharp;

// Original parametric harbor markers generated only beneath the isolated verification output.
internal static partial class AdvancedVerification
{
    static async Task<object> Beacon()
    {
        var engine = new GeometryEngine();
        List<object> results = [];
        foreach (bool detailed in new[] { true, false })
        {
            var name = detailed ? "Breakwater" : "Nearshore";
            var writer = new BeaconWriter(output,name,detailed);
            writer.Build();
            var model = await engine.InspectAsync(Path.Combine(output,name+".obj"),Ct);
            results.Add(new { name, model.Asset.VertexCount, model.Asset.TriangleCount, model.Asset.TotalBytes,
                materials = model.Asset.Materials.Length, parts = model.Asset.Parts.Length,
                checks = model.Findings.GroupBy(x=>x.Issue).ToDictionary(x=>x.Key.ToString(),x=>x.Sum(i=>i.Count)) });
            var renderer = new MeshRenderer();
            var camera = MeshCamera.Fit(model.Bounds,1) with { Yaw = .47f, Pitch = .24f, Height = 5.7f };
            var candidate = await engine.SimplifyAsync(model, MeshRecipe.For(GeometryPreset.Mobile), -1, Ct);
            Console.WriteLine($"{name}  {model.Asset.TriangleCount} -> {candidate.Model.TriangleCount} triangles");
            using var picture = await renderer.RenderAsync(new(model.Asset,model.Bounds,camera,candidate.Model,
                Compare:MeshCompare.SideBySide),1240,810,Ct);
            using var bitmap = new SKBitmap(1240,810,SKColorType.Bgra8888,SKAlphaType.Opaque);
            System.Runtime.InteropServices.Marshal.Copy(picture.Frame.Bgra,0,bitmap.GetPixels(),1240*810*4);
            using var png = bitmap.Encode(SKEncodedImageFormat.Png,100);
            using var stream = File.Open(Path.Combine(output,name+"-comparison.png"),FileMode.CreateNew);
            png.SaveTo(stream);
        }
        return results;
    }
}

internal sealed class BeaconWriter(string folder,string name,bool detailed)
{
    static readonly Vector3 Y = Vector3.UnitY;
    static readonly Vector3 X = Vector3.UnitX;
    int Main => detailed ? 96 : 24;
    int Tube => detailed ? 12 : 6;
    int last;
    StreamWriter obj = null!;
    StreamWriter mtl = null!;
    StreamWriter Text(string extension) => new(new FileStream(SafeFileSystem.Child(folder,name+extension),
        FileMode.CreateNew,FileAccess.Write),new UTF8Encoding(false)) { NewLine = "\n" };
    void Line(FormattableString text) => obj.WriteLine(FormattableString.Invariant(text));

    internal void Build()
    {
        using var data = obj = Text(".obj");
        using var library = mtl = Text(".mtl");
        obj.WriteLine("# SYNCOLLAPSE Atlas · Signal Harbor · procedural marker");
        obj.WriteLine("mtllib "+name+".mtl");
        void Material(string id,float r,float g,float b,bool surface = false)
        {
            if (id != "Armour") mtl.WriteLine();
            mtl.WriteLine("newmtl "+id);
            mtl.WriteLine(FormattableString.Invariant($"Kd {r} {g} {b}"));
            if (surface) mtl.WriteLine("map_Kd Waterline.png");
        }
        Material("Armour",.055f,.083f,.135f);
        Material("Enamel",.78f,.8f,.79f);
        Material("Cobalt",.027f,.21f,.61f,true);
        Material("Alloy",.31f,.4f,.49f);
        Material("Solar",.032f,.082f,.16f);
        Material("Lens",1f,.46f,.088f);
        Material("Signal",.92f,.22f,.033f);
        if (detailed) Paint();

        Group("Keel","Armour");
        Surface((0,.02f),(.6f,.02f),(.72f,.10f),(1.1f,.24f),(1.27f,.54f),(1.29f,.63f),(1.29f,.68f));
        Group("Waterline","Cobalt");
        Surface((1.29f,.68f),(1.3f,.77f),(1.33f,1.14f),(1.31f,1.18f));
        Group("Buffer","Armour");
        Ring(Y*.66f,Y,1.292f,.072f);
        Ring(Y*1.18f,Y,1.315f,.059f);
        if (detailed) for (int i = 0; i < 12; i++)
        {
            float t = MathF.Tau * i/12;
            var dir = Radial(t);
            TubeBetween(dir*1.306f + Y*.7f, dir*1.335f+Y*1.137f,.034f);
        }
        Group("Shoulder","Enamel");
        Surface((1.31f,1.18f),(1.245f,1.29f),(.975f,1.41f),(.92f,1.425f));
        Group("Deck","Alloy");
        Surface((.92f,1.425f),(.83f,1.455f),(.65f,1.468f),(0,1.468f));
        Ring(Y*1.423f,Y,.96f,.03f);
        if(detailed) for(int i=0; i<16; i++)
        {
            var dir = Radial(MathF.Tau*i/16);
            TubeBetween(Y*1.427f+dir*.86f,Y*1.479f+dir*.86f,.027f);
        }
        Group("Handrails","Enamel");
        Ring(Y*1.97f,Y,.926f,.024f);
        for(int i=0;i<8;i++)
        {
            var d = Radial(MathF.Tau*i/8);
            TubeBetween(Y*1.43f+d*.926f,Y*1.97f+d*.926f,.023f);
        }
        Group("Mount","Armour");
        Surface((.58f,1.47f),(.58f,1.55f),(.54f,1.61f),(0,1.61f));
        Group("Struts","Enamel");
        for (int i = 0; i < 4; i++)
        {
            var d = Radial(MathF.Tau*(i+.5f)/4);
            TubeBetween(d*.50f+Y*1.6f,d*.332f+Y*3.15f,.047f);
            if (!detailed) continue;
            var next = Radial(MathF.Tau*(i+1.5f)/4);
            TubeBetween(d*.49f+Y*1.66f,next*.430f+Y*2.3f,.023f);
            TubeBetween(next*.43f+Y*2.3f,d*.337f+Y*3.12f,.023f);
        }
        Group("Battery","Cobalt");
        Surface((.268f,1.615f),(.285f,1.66f),(.285f,2.16f),(.25f,2.20f),(0,2.20f));
        if(detailed)
        {
            Group("SolarArray","Solar");
            for(int i=0;i<4;i++) Panel(i,false);
            Group("SolarFrame","Alloy");
            for(int i=0;i<4;i++) Panel(i,true);
        }
        Group("LanternBase","Armour");
        Surface((0,3.11f),(.41f,3.11f),(.48f,3.16f),(.48f,3.225f),(.432f,3.25f),(0,3.25f));
        Group("Hood","Signal");
        Surface((.345f,3.25f),(.343f,3.36f),(.292f,3.39f),(0,3.39f));
        Group("Fresnel","Lens");
        Surface((.245f,3.38f),(.255f,3.46f),(.25f,3.72f),(.22f,3.8f),(0,3.8f));
        if(detailed) for(int j=0;j<7;j++) Ring(Y*(3.458f+j*.043f),Y,.248f,.014f);
        Group("Guard","Alloy");
        for(int i=0;i<6;i++)
        {
            var d=Radial(MathF.Tau*i/6);
            TubeBetween(Y*3.36f+d*.292f,Y*3.79f+d*.292f,.016f);
        }
        Group("Cap","Signal");
        Surface((0,3.762f),(.34f,3.762f),(.34f,3.83f),(.135f,3.923f),(0,3.923f));
        Group("LiftingEye","Armour");
        Ring(Y*4.03f,Vector3.UnitZ,.124f,.027f);
    }

    void Paint()
    {
        using var bitmap = new SKBitmap(512,64);
        for(int y=0;y<64;y++)
        for(int x=0;x<512;x++)
        {
            bool border = y is < 4 or > 59;
            bool stripe = (x+y/3)%64 < 9 && y is > 15 and < 48;
            byte k = border ? (byte)151 : stripe ? (byte)198 : (byte)255;
            bitmap.SetPixel(x,y,new SKColor(k,k,k));
        }
        using var image = bitmap.Encode(SKEncodedImageFormat.Png,100);
        using var file = File.Open(SafeFileSystem.Child(folder,"Waterline.png"),FileMode.CreateNew);
        image.SaveTo(file);
    }
    void Group(string id,string material)
    {
        obj.WriteLine("o "+id);
        obj.WriteLine("usemtl "+material);
    }

    void Panel(int n,bool frame)
    {
        var outward = Radial(MathF.Tau*n/4);
        var horizontal = Vector3.Cross(Y,outward);
        var bottom = outward*.57f + Y*2.32f;
        var top = outward*.31f + Y*3f;
        var along = Vector3.Normalize(top-bottom);
        var normal = Vector3.Cross(horizontal,along);
        if (frame)
        {
            foreach(float sign in new[]{-1f,1f}) TubeBetween(bottom+horizontal*(sign*.295f),top+horizontal*(sign*.295f),.014f);
            for(int i=0;i<=6;i++)
            {
                var center = Vector3.Lerp(bottom,top,i/6f);
                TubeBetween(center-horizontal*.295f,center+horizontal*.295f,i is 0 or 6?.014f:.004f);
            }
            TubeBetween(bottom,top,.006f);
        }
        else
        {
            for(int j=0;j<2;j++)
                for(int i=0;i<2;i++) Vertex((j==0?bottom:top)+horizontal*((i-.5f)*.59f),normal,i,j);
            Triangle(last-3,last-2,last); Triangle(last-3,last,last-1);
        }
    }

    static Vector3 Radial(float a) => new(MathF.Cos(a),0,-MathF.Sin(a));

    void Vertex(Vector3 p,Vector3 n,float u,float v)
    {
        Line($"v {p.X:F6} {p.Y:F6} {p.Z:F6}");
        Line($"vn {n.X:F6} {n.Y:F6} {n.Z:F6}");
        Line($"vt {u:F6} {v:F6}");
        last++;
    }
    void Triangle(int a,int b,int c) => Line($"f {a}/{a}/{a} {b}/{b}/{b} {c}/{c}/{c}");

    void Surface(params (float Radius,float Y)[] layers)
    {
        for(int i=0;i+1<layers.Length;i++)
        {
            var lo = layers[i]; var hi = layers[i+1];
            Section(Y*lo.Y,Y*hi.Y,Y,lo.Radius,hi.Radius,Main);
        }
    }
    void TubeBetween(Vector3 a,Vector3 b,float radius) => Section(a,b,Vector3.Normalize(b-a),radius,radius,Tube);

    void Section(Vector3 a,Vector3 b,Vector3 axis,float r0,float r1,int sides)
    {
        var u = Vector3.Normalize(Vector3.Cross(MathF.Abs(axis.Z)<.8f?Vector3.UnitZ:Y,axis));
        var v = Vector3.Cross(axis,u);
        float span = Vector3.Dot(b-a,axis);
        int start = last+1;
        for(int i=0;i<=sides;i++)
        {
            float t = MathF.Tau*(i%sides)/sides;
            var dir = u*MathF.Cos(t)+v*MathF.Sin(t);
            var normal = Vector3.Normalize(dir*span-axis*(r1-r0));
            Vertex(a+dir*r0,normal,i/(float)sides,0);
            Vertex(b+dir*r1,normal,i/(float)sides,1);
            int k = start + 2*i;
            if(i==0)continue;
            if(r0>0) Triangle(k-2,k,k-1);
            if(r1>0) Triangle(k-1,k,k+1);
        }
    }
    void Ring(Vector3 center, Vector3 axis,float radius,float thickness)
    {
        int count = Main, sides = Tube;
        var v = Vector3.Cross(axis,X);
        int start = last+1;
        for(int i=0;i<=count;i++)
        {
            float a = MathF.Tau*(i%count)/count;
            var dir = X*MathF.Cos(a)+v*MathF.Sin(a);
            for(int j=0;j<=sides;j++)
            {
                float b = MathF.Tau*(j%sides)/sides;
                var normal = dir*MathF.Cos(b)+axis*MathF.Sin(b);
                Vertex(center+dir*radius+normal*thickness,normal,i/(float)count,j/(float)sides);
                if(i==0 || j==0)continue;
                int k = start + i*(sides+1)+j;
                Triangle(k-sides-2,k-1,k);
                Triangle(k-sides-2,k,k-sides-1);
            }
        }
    }
}
