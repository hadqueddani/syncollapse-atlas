using System.Globalization;
using System.Text;
using Atlas.Core;
using Atlas.Infrastructure;

internal static partial class AdvancedVerification
{
    const string Variant="Bahía 音";
    const string Marker=".atlas-scale-lab";
    const int Buckets=256;

    static string SyntheticPath(int i)=>$"Assets/D{i%Buckets:000}/Item{i:000000}.asset";
    static string Key(int i)=>(i+1).ToString("x32",CultureInfo.InvariantCulture);
    static string Data(int i,int count,int delta=0)
    {
        string Ref(int step)=>"{fileID: 11400000, guid: "+Key((i+step)%count)+", type: 2}";
        return "%YAML 1.1\n%TAG !u! tag:unity3d.com,2011:\n--- !u!114 &11400000\nMonoBehaviour:\n"+
            $"  m_Name: Node {i}\n  a: {Ref(1)}\n  b: {Ref(97)}\n  c: {Ref(419+delta)}\n";
    }
    static void Create(string file,string text)
    {
        using var f=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        f.Write(Encoding.UTF8.GetBytes(text));
    }
    static Task<object> Seed(int count,bool revision)=>Task.Run<object>(()=>
    {
        if(count is <512 or >200000 || new DriveInfo(Path.GetPathRoot(output)!).AvailableFreeSpace<10L*1024*Units.MiB)
            throw new InvalidOperationException("Choose 512–200000 assets and keep 10 GiB free.");
        string Folder(string dir)=>Directory.CreateDirectory(SafeFileSystem.Child(output,Variant+"/"+dir)).FullName;
        Directory.CreateDirectory(SafeFileSystem.Child(output,Variant));
        var folder=Folder("Assets");
        Create(Path.Combine(Folder("Packages"),"manifest.json"),"{\"dependencies\":{}}\n");
        Create(Path.Combine(Folder("ProjectSettings"),"ProjectVersion.txt"),"m_EditorVersion: 6000.3.8f1\n");
        for(int i=0;i<Buckets;i++)Folder($"Assets/D{i:000}");
        string root=SafeFileSystem.Root(Path.GetDirectoryName(folder)!);
        int created=0;
        Parallel.For(0,count,new ParallelOptions{CancellationToken=Ct,MaxDegreeOfParallelism=4},i=>
        {
            // Only new, uniquely named files in this generated test fixture.
            int id=revision && i is >=160 and <192?i+count:i;
            var key=revision && i is >=128 and <160?$"Assets/D000/NewName{i:000000}.asset":SyntheticPath(id);
            var path=Path.Combine(root,key);
            Create(path,Data(id,count,revision && i<128?1:0));
            Create(path+".meta","fileFormatVersion: 2\nguid: "+Key(id)+"\n");
            int n=Interlocked.Increment(ref created);
            if(n%10000==0)Console.WriteLine($"{n*2} / {count*2} synthetic files");
        });
        Create(Path.Combine(output,Marker),Path.GetFileName(output)+"\n"+count.ToString(CultureInfo.InvariantCulture));
        return new {synthetic=true,revision,assets=created,files=created*2+2,edges=created*3};
    },Ct);

    static (string Home,string Root,int Count) ScaleHome(string key)
    {
        if(!System.Text.RegularExpressions.Regex.IsMatch(key,@"\Ascale-[0-9a-f]{10}\z"))throw new InvalidDataException("Scale fixture required.");
        var home=SafeFileSystem.Root(SafeFileSystem.Child(Path.GetFullPath("artifacts/Advanced"),key));
        var check=Streams.Text(SafeFileSystem.Child(home,Marker),128,true).Split('\n');
        if(check.Length!=2 || check[0]!=key || !int.TryParse(check[1],out var count) || count is <512 or >200000)
            throw new InvalidDataException("Incomplete scale fixture.");
        return (home,SafeFileSystem.Root(SafeFileSystem.Child(home,Variant)),count);
    }

    static async Task RunScale(string[] args)
    {
        var op=args[0];
        if(op is "seed" or "revision")
        {
            await MeasureScale(op,()=>Seed(int.Parse(args[1],CultureInfo.InvariantCulture),op=="revision"));
            return;
        }
        if(op is "frames" or "bursts" or "dense" or "batch")
        {
            int n=int.Parse(args[1],CultureInfo.InvariantCulture);
            await MeasureScale(op,()=>op switch {"frames"=>LongSession(n),"bursts"=>Bursts(n),"dense"=>Dense(n),_=>Batch(n)});
            return;
        }
        await MeasureScale(op,()=>CatalogScale(args));
    }
}
