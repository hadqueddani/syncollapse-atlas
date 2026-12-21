using Atlas.Core;
using Atlas.Infrastructure;
using Atlas.VersionControl;

namespace Atlas.Engineering;

public sealed record UsageReview(string[] Paths,UsageOptions Options,int DynamicGaps,string Evidence,string[] Related)
{
    public bool Includes(string path,string? only)=>
        only==null || Base(path)==Base(only);
    static string Base(string path)=>path.EndsWith(".meta",StringComparison.OrdinalIgnoreCase)?path[..^5]:path;
}

/// <summary>Reuse Smart Optimization's write-ahead journal and verified vault. A review contains
/// exact, adjacent file pairs, never a recursive directory or a wildcard granted for mutation.</summary>
public sealed partial class OptimizationExecutor
{
    public Task<ActionRecord> PrepareAssetsAsync(Project source,UsageGraph displayed,IEnumerable<string> keys,
        GitSession? session,CancellationToken ct,IProgress<WorkProgress>? progress=null)=>Task.Run(async ()=>
    {
        var paths=keys.Distinct(RelativePath.Comparer).Take(101).ToArray();
        Guard.Require(source.Id==displayed.ProjectId && source.Root==displayed.Root && paths.Length is >=1 and <=100,"projectMismatch");
        foreach(var path in paths)Guard.Require(MayQuarantine(displayed.Find(path)),"assetRisk");
        var review=Summary(displayed,paths);
        var p=await RecheckAssets(source,review,ct,progress);
        var git=await GitPreflight.ReadAsync(p,session,ct);
        List<PlanStep> steps=[];
        foreach(var path in paths)
        {
            var item=displayed.Find(path)!;
            foreach(string key in new[]{path,path+".meta"})
            {
                var file=SafeFileSystem.Stat(p.Root,key);
                var digest=await Streams.HashAsync(SafeFileSystem.Child(p.Root,key),ct);
                SafeFileSystem.RequireUnchanged(p.Root,file);
                var signature=new Signature(file.Bytes,file.Utc,digest,item.Guid);
                steps.Add(new(key,[],[new(ChangeAction.Quarantine)],Execution.LocalReview,signature,Risk.High,
                    new(Local:file.Bytes),item.Outgoing.Select(x=>x.Target.Path).Distinct().Take(128).ToArray()));
            }
        }
        var size=Savings.Combine(steps.Select(x=>x.Estimate));
        var plan=new OptimizationPlan(Guid.NewGuid().ToString("N"),p.Id,p.ScannedUtc,Units.Now,analyzer.Revision(p),
            new("Asset Intelligence"),PlatformProfile.Defaults[0],[],[..steps],size,size,[],git,AssetReview:review);
        return await PrepareAsync(p,plan,session,ct,progress);
    },ct);

    public static bool MayQuarantine(UsageNode? node)=>
        node is {IsAsset:true,HasMeta:true,Editor:false,Ignore:false,Gap:false,Ambiguous:false,Missing:false,
            EntryPoint:false,Conditional:false,Reachable:false,State:UsageState.PotentiallyUnused,Incoming.Count:0}
        && node.File.Kind is not (AssetKind.Script or AssetKind.Plugin or AssetKind.Metadata)
        && node.Path.StartsWith("Assets/",StringComparison.Ordinal) && AssetRules.ExpectsMeta(node.Path)
        && !node.Path.Contains("/.atlas-",StringComparison.OrdinalIgnoreCase)
        && node.File.Extension is not (".asmdef" or ".asmref" or ".rsp" or ".exe" or ".bat" or ".cmd" or ".ps1");

    static UsageReview Summary(UsageGraph graph,string[] paths)
    {
        Guard.Require(graph.ReadGaps==0,"assetRisk");
        var selection=paths.Select(x=>graph.Find(x)).ToArray();
        Guard.Require(selection.All(MayQuarantine),"assetRisk");
        var items=selection.Select(node=>new {
            node!.Path,node.Guid,node.File.Bytes,node.File.ModifiedUtc,node.Source.MetaBytes,node.Source.MetaModified,
            Links=node.Outgoing.Select(l=>new{l.Target.Path,l.Target.Guid,l.Evidence,l.Enabled})
                .OrderBy(x=>x.Path,StringComparer.Ordinal).ThenBy(x=>x.Evidence.Line).ToArray()
        }).ToArray();
        string[] related=items.SelectMany(x=>x.Links.Select(l=>l.Path)).Distinct().Order(StringComparer.Ordinal).Take(2001).ToArray();
        Guard.Require(related.Length<=2000,"largeGraph");
        return new(paths,graph.Options,graph.DynamicGaps,DerivedCache.Fingerprint(items),related);
    }

    async Task<Project> RecheckAssets(Project source,UsageReview review,CancellationToken ct,IProgress<WorkProgress>? progress)
    {
        await scanner.ScanAsync(source,ct,progress,rebuild:true);
        var current=catalog.Get(source.Id)??throw new EngineeringException("stale");
        var fresh=await new AssetIntelligence(catalog,store).AnalyzeAsync(current,review.Options,ct,progress,force:true);
        Guard.Require(Exchange.Pack(Summary(fresh,review.Paths))==Exchange.Pack(review),"stale");
        return current;
    }

    static void ValidatePairs(OptimizationPlan plan,UsageReview review)
    {
        Guard.Require(!plan.Editor && review.Paths.Length is >=1 and <=100 && plan.Steps.Length==review.Paths.Length*2,"unsafe");
        for(int i=0;i<review.Paths.Length;i++)
        {
            string path=review.Paths[i];
            var first=plan.Steps[2*i];var side=plan.Steps[2*i+1];
            Guard.Require(first.Path==path && side.Path==path+".meta" && AssetRules.ExpectsMeta(path) &&
                path.StartsWith("Assets/",StringComparison.Ordinal) && !path.Contains("/.atlas-",StringComparison.OrdinalIgnoreCase)
                && AssetRules.Classify(path) is not (AssetKind.Metadata or AssetKind.Script or AssetKind.Plugin)
                && AssetRules.IsGuid(first.Signature?.Guid) && first.Signature?.Guid==side.Signature?.Guid,"unsafe");
            foreach(var step in new[]{first,side})
                Guard.Require(step.Execution==Execution.LocalReview && step.Changes is [{Action:ChangeAction.Quarantine}] &&
                    step.Signature?.MetaHash=="","unsafe");
        }
    }

    async Task CheckGuidConflicts(Project p,OptimizationPlan plan,string? only,CancellationToken ct,IProgress<WorkProgress>? progress)
    {
        if(plan.AssetReview==null)return;
        await scanner.ScanAsync(p,ct,progress,rebuild:true);
        var ids=plan.Steps.Where(s=>plan.AssetReview.Includes(s.Path,only) && !s.Path.EndsWith(".meta",StringComparison.OrdinalIgnoreCase))
            .ToDictionary(s=>s.Signature!.Guid,s=>s.Path+".meta",StringComparer.OrdinalIgnoreCase);
        Guard.Require(catalog.IncompleteSources(p.Id)==0,"assetRisk");
        foreach(var (guid,path) in catalog.AllGuids(p.Id,ct))
            if(ids.TryGetValue(guid,out var expected))Guard.Require(expected==path,"ambiguousGuid");
    }

    static bool Selected(OptimizationPlan plan,string key,string? only)=>
        plan.AssetReview?.Includes(key,only)??(only==null || key==only);
}
