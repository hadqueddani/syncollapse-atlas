using System.Diagnostics;
using System.Text;
using Atlas.Infrastructure;
using Atlas.Optimizer;
using Atlas.Optimizer.Geometry;

internal static partial class AdvancedVerification
{
    // An indexed sine surface with known orientation, smooth normals and one UV island.
    static string Surface(string folder,int n,int variant)
    {
        int pitch=n+1;
        var path=Path.Combine(folder,$"Shoal-{variant:000}.ply");
        using var stream=new BinaryWriter(new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None,131072));
        stream.Write(Encoding.ASCII.GetBytes("ply\nformat binary_little_endian 1.0\n"+
            $"element vertex {pitch*pitch}\nproperty float x\nproperty float y\nproperty float z\n"+
            "property float nx\nproperty float ny\nproperty float nz\nproperty float u\nproperty float v\n"+
            $"element face {2*n*n}\nproperty list uchar int vertex_indices\nend_header\n"));
        for(int z=0;z<=n;z++)
        {
            Ct.ThrowIfCancellationRequested();
            float v=(float)z/n,a=MathF.Cos(8*v),b=MathF.Sin(8*v);
            for(int x=0;x<=n;x++)
            {
                float u=(float)x/n,c=12*u+.03f*variant;
                float s=MathF.Sin(c),t=MathF.Cos(c);
                stream.Write(u-.5f);stream.Write(.058f*s*a);stream.Write(v-.5f);
                var normal=System.Numerics.Vector3.Normalize(new(-12*.058f*t*a,1,8*.058f*s*b));
                stream.Write(normal.X);stream.Write(normal.Y);stream.Write(normal.Z);
                stream.Write(u);stream.Write(v);
            }
        }
        void Triangle(int a,int b,int c){stream.Write((byte)3);stream.Write(a);stream.Write(b);stream.Write(c);}
        for(int z=0;z<n;z++)
        {
            Ct.ThrowIfCancellationRequested();
            for(int x=0;x<n;x++)
            {
                int a=z*pitch+x;
                Triangle(a,a+pitch,a+1);
                Triangle(a+1,a+pitch,a+pitch+1);
            }
        }
        return path;
    }

    static async Task<object> Dense(int n)
    {
        if(n is <32 or >1200)throw new ArgumentOutOfRangeException(nameof(n));
        var state=new LocalState(Directory.CreateDirectory(Path.Combine(output,"Data")).FullName);
        var engine=new GeometryEngine();
        var clock=Stopwatch.StartNew();
        var path=Surface(output,n,0);
        var generateMs=clock.Elapsed.TotalMilliseconds;
        clock.Restart();
        var source=await engine.InspectAsync(path,Ct);
        var analyzeMs=clock.Elapsed.TotalMilliseconds;
        var asset=source.Asset;
        if(asset.TriangleCount!=2*n*n || asset.VertexCount!=(n+1)*(n+1) || source.Topology.Single().OpenEdges!=4*n ||
            source.Findings.Any(x=>x.Issue!=GeometryIssue.HighDensity))throw new InvalidDataException("Grid mismatch.");
        Console.WriteLine($"{asset.TriangleCount} triangles inspected.");
        var recipe=MeshRecipe.For(GeometryPreset.Mobile);
        clock.Restart();
        var reduced=await engine.SimplifyAsync(source,recipe,-1,Ct);
        var simplifyMs=clock.Elapsed.TotalMilliseconds;
        var triangles=reduced.Model.TriangleCount;
        if(triangles>=asset.TriangleCount || triangles==0)throw new InvalidDataException("Expected triangle reduction.");
        Console.WriteLine($"{triangles} triangles retained.");
        clock.Restart();
        var camera=MeshCamera.Fit(source.Bounds,1) with {Pitch=.63f};
        using(var picture=await new MeshRenderer().RenderAsync(new(asset,source.Bounds,camera,reduced.Model,
            Compare:MeshCompare.SideBySide),1600,900,Ct))
        {
            if(picture.Pick(400,450)?.Candidate!=false || picture.Pick(1200,450)?.Candidate!=true)
                throw new InvalidDataException("Rendered selection mismatch.");
        }
        var renderMs=clock.Elapsed.TotalMilliseconds;
        clock.Restart();
        var error=await engine.MeasureAsync(asset,reduced.Model,Ct);
        var distanceMs=clock.Elapsed.TotalMilliseconds;
        clock.Restart();
        var export=await new MeshExporter(state,new(state),new(state)).ExportAsync(source,recipe,Path.Combine(output,"Optimized"),Ct);
        var reloaded=await engine.ImportAsync(Path.Combine(export.Directory,export.Levels.Single().Name),Ct);
        var writeReadMs=clock.Elapsed.TotalMilliseconds;
        if(reloaded.TriangleCount!=triangles || !reloaded.Parts.Single().Has(MeshChannels.Uv0) ||
            !reloaded.Parts.Single().Has(MeshChannels.Normal))
            throw new InvalidDataException("Roundtrip mismatch.");
        return new {asset.TriangleCount,asset.VertexCount,asset.TotalBytes,generateMs,analyzeMs,simplifyMs,renderMs,
            distanceMs,writeReadMs,error.Samples,error.Normalized,triangles,export.Bytes,verified=true};
    }

    static async Task<object> Batch(int n)
    {
        if(n is <1 or >256)throw new ArgumentOutOfRangeException(nameof(n));
        string Folder(string name)=>Directory.CreateDirectory(SafeFileSystem.Child(output,name)).FullName;
        var state=new LocalState(Folder("Data"));
        var db=new MediaStore(state);
        var runner=new ToolProcess();
        var tx=new MediaTransaction(state,db,new(state),new(runner,new(runner),new(runner)));
        var queue=new MediaQueue(tx,db);
        var source=Folder("Shallows");
        var dest=Folder("Export");
        const int size=96;
        for(int k=0;k<n;k++)Surface(source,size,k);
        var counter=new Counter();
        var items=await queue.AddModelsAsync([source],MeshRecipe.For(GeometryPreset.Balanced),Ct,counter);
        if(items.Added.Length!=n || items.Problems.Length!=0)throw new InvalidDataException("Bulk import mismatch.");
        var plan=await queue.PlanModelsAsync(items.Added.Select(x=>x.Id).ToArray(),dest,true,Ct);
        var summary=await queue.RunModelsAsync(plan,null,Ct);
        var jobs=new MediaStore(state).ModelsHistory(n);
        if(summary.Processed!=n || summary.Failed+summary.Pending+summary.Cancelled!=0 || jobs.Length!=n ||
            jobs.Any(x=>!x.Verified || x.Output==null))throw new InvalidDataException($"Batch mismatch {summary}");
        return new {summary,triangles=2*n*size*size,reduced=jobs.Sum(x=>x.Output!.Levels.Single().Triangles),verified=jobs.Length};
    }
}
