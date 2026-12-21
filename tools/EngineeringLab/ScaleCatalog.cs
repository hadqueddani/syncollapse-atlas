using System.Diagnostics;
using Atlas.Analytics;
using Atlas.Backups;
using Atlas.Core;
using Atlas.Engineering;
using Atlas.Infrastructure;
using Atlas.Storage;
using Atlas.Unity;

internal static partial class AdvancedVerification
{
    static async Task<object> CatalogScale(string[] args)
    {
        string op=args[0];
        var (home,root,count)=ScaleHome(args[1]);
        var state=new LocalState(Directory.CreateDirectory(SafeFileSystem.Child(op=="index"?output:home,"Data")).FullName);
        var db=new AtlasDatabase(state);
        var project=db.Register(new ProjectProbe().Inspect(root));
        var store=new EngineeringStore(state);
        var versions=new ProjectVersions(store,new BackupService(db,db,state));
        var progress=new Counter();
        int expected=count*2+2;
        switch(op)
        {
            case "scan" or "rescan" or "index":
            {
                var scan=await new Scanner(db,new(),new()).ScanAsync(project,Ct,progress,rebuild:op=="index");
                if(scan.Count!=expected || scan.Issues!=0 || op=="rescan" && scan.Reused!=expected)
                    throw new InvalidDataException($"Index mismatch {scan.Count}, {scan.Reused}, {scan.Issues}");
                return new {scan.Count,scan.Bytes,scan.Issues,scan.Reused,progress.Samples};
            }
            case "graph" or "graph-warm":
            {
                string source=SyntheticPath(0);
                var graph=await new AssetIntelligence(db,store).AnalyzeAsync(project,new(Roots:[source]),Ct,progress,op=="graph");
                int reached=graph.Traverse(graph.Find(source)!,false,Ct).Count();
                if(graph.Assets!=count || graph.Links!=3*count || graph.Components!=1 || graph.ReadGaps!=0 ||
                    graph.Candidates!=0 || reached!=count-1)
                    throw new InvalidDataException($"Graph {graph.Assets} {graph.Links} {graph.Components} {graph.ReadGaps} {graph.Candidates} {reached}");
                return new {graph.Assets,graph.Links,graph.Components,graph.ReadGaps,graph.Candidates,graph.CacheHits,reached,progress.Samples};
            }
            case "snapshot" or "snapshot-warm":
            {
                var snap=await versions.CaptureAsync(project,"Reference",new(8,1024),null,Ct,progress,
                    settings:new(VerifyAll:op=="snapshot"));
                if(snap.Stamp.Count!=expected || snap.Stamp.Partial+snap.Stamp.Skipped>0 ||
                    op=="snapshot-warm" && snap.Reused!=expected)throw new InvalidDataException("Snapshot mismatch.");
                return new {snap.Stamp.Bytes,snap.Stamp.Count,snap.Reused,snap.AddedEntries,progress.Samples};
            }
            case "diff" or "diff-warm" or "snapshot-diff":
            {
                var other=ScaleHome(args[2]);
                if(other.Count!=count || other.Root==root)throw new InvalidDataException("Second project required.");
                VersionSource first=op=="snapshot-diff"?store.Snapshots(project.Id,Ct)[0].Source:new();
                var pair=await new ProjectDiff(versions).CompareAsync(project,first,new(VersionOrigin.Directory,other.Root),
                    null,Ct,progress,new(VerifyAll:op=="diff"));
                var result=new {left=pair.A.Files.Count,right=pair.B.Files.Count,reusedA=pair.A.Reused,reusedB=pair.B.Reused,
                    changes=pair.Changes.Length,pair.Added,pair.Removed,pair.NewLinks,pair.LostLinks,pair.Affected,
                    pair.Moved,pair.Growth,pair.HasWarnings,progress.Samples};
                if(result.left!=expected || result.right!=expected || result.changes!=320 || pair.Added!=64 || pair.Removed!=64 ||
                    pair.Moved!=64 || pair.Affected!=count-192 || pair.NewLinks!=224 || pair.LostLinks!=224 || pair.HasWarnings)
                    throw new InvalidDataException($"Unexpected changes {result}");
                return result;
            }
            case "cancel":
            {
                var initial=store.Snapshots(project.Id,Ct);
                long index=project.ScannedUtc;
                async Task<double> Interrupt(Func<CancellationToken,Counter,Task> run)
                {
                    using var local=CancellationTokenSource.CreateLinkedTokenSource(Ct);
                    var timer=new Stopwatch();
                    var guard=new Counter(p=>
                    {
                        if(timer.IsRunning || count>=10000 && p.Done<200)return;
                        timer.Start();
                        local.Cancel();
                    });
                    try{await run(local.Token,guard);}
                    catch(OperationCanceledException) when(timer.IsRunning && !Ct.IsCancellationRequested)
                    {
                        return timer.Elapsed.TotalMilliseconds;
                    }
                    throw new InvalidOperationException("Did not stop.");
                }
                double scan=await Interrupt((ct,p)=>new Scanner(db,new(),new()).ScanAsync(project,ct,p,true));
                double capture=await Interrupt((ct,p)=>versions.CaptureAsync(project,"Interrupted",new(8,1024),null,ct,p,settings:new(VerifyAll:true)));
                if(index!=db.Get(project.Id)!.ScannedUtc || !initial.SequenceEqual(store.Snapshots(project.Id,Ct)))
                    throw new InvalidDataException("Cancelled results published.");
                return new {scanCancelMs=scan,captureCancelMs=capture,snapshots=initial.Length,stable=true};
            }
            default: throw new ArgumentException("Unknown workload.");
        }
    }
}
