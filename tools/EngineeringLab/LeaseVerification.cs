using Atlas.Analytics;
using Atlas.Engineering;
using Atlas.Infrastructure;
using Atlas.Optimizer;
using Atlas.Storage;
using Atlas.Unity;
using Atlas.VersionControl;

internal static partial class AdvancedVerification
{
    static async Task<object> VerifyLease(string label,string git)
    {
        string root=Lab(label);
        string PathTo(string relative)=>SafeFileSystem.Child(root,relative);
        var started=DateTime.UtcNow;
        while(!File.Exists(PathTo(".lease-running")) && DateTime.UtcNow-started<TimeSpan.FromMinutes(3))
            await Task.Delay(350,Ct);
        if(!SafeFileSystem.EditorActive(root) || !File.Exists(PathTo(".lease-running")) ||
            !File.Exists(PathTo(".git/HEAD")))throw new IOException("Expected isolated editor fixture.");
        var state=new LocalState(Directory.CreateDirectory(Path.Combine(output,"Data")).FullName);
        var catalog=new AtlasDatabase(state);
        var project=catalog.Register(new ProjectProbe().Inspect(root));
        var store=new EngineeringStore(state);
        var reader=new MemoryImporter(store);
        var scan=new Scanner(catalog,new(),new());
        var analyze=new OptimizationAnalysis(catalog,store,new(catalog,store,reader,new(new ToolProcess()),new(state)),reader,
            new(catalog,new()),new(store));
        var executor=new OptimizationExecutor(store,catalog,state,analyze,scan);
        var session=await GitSession.ConnectAsync(root,root,git,true,Ct);
        await scan.ScanAsync(project,Ct);
        var graph=await new AssetIntelligence(catalog,store).AnalyzeAsync(project,new(),Ct);
        const string file="Assets/Lease.txt";
        Console.WriteLine($"Assets {graph.Assets} · gaps {graph.ReadGaps} · candidates {graph.Candidates} · test {graph.Find(file)?.State}");
        var target=graph.Find(file)!;
        foreach(var edge in target.Incoming.Take(5))Console.WriteLine("From "+edge.Source.Path+" · "+edge.Evidence);
        foreach(var note in target.Evidence.Take(5))Console.WriteLine("Evidence "+note);
        foreach(var node in graph.Nodes.Where(x=>x.Gap).Take(12))
            Console.WriteLine(node.Path+" · "+string.Join(", ",node.Evidence.Select(x=>x.Detail)));
        string original=await Streams.HashAsync(PathTo(file),Ct);
        string importer=await Streams.HashAsync(PathTo(file+".meta"),Ct);
        var job=await executor.PrepareAssetsAsync(project,graph,[file],session,Ct);
        var p=catalog.Get(project.Id)!;
        var id=job.Plan.Id;
        var removed=await executor.ApplyLocalAsync(p,id,id,session,Ct);
        if(removed.State!=ActionState.Applied || File.Exists(PathTo(file)) || File.Exists(PathTo(file+".meta")))throw new IOException();
        var restored=await executor.RestoreAsync(p,id,true,Ct);
        if(restored.State!=ActionState.Restored || original!=await Streams.HashAsync(PathTo(file),Ct)
            || importer!=await Streams.HashAsync(PathTo(file+".meta"),Ct))throw new IOException("Recovery did not match.");
        File.WriteAllText(PathTo(".lease-done"),"complete");
        while(!File.Exists(PathTo(".lease-passed")) && DateTime.UtcNow-started<TimeSpan.FromMinutes(5))
            await Task.Delay(250,Ct);
        if(!File.Exists(PathTo(".lease-passed")))throw new IOException("Editor check missing.");
        return new {label,graph.Assets,graph.Links,graph.DynamicGaps,graph.Candidates,graph.ReadGaps,
            verifiedOriginal=original,verifiedMeta=importer,editorConfirmed=true,removed.BackedUp};
    }
}
