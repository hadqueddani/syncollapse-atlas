using Atlas.Core;
using Atlas.Infrastructure;
using Atlas.Optimizer;

namespace Atlas.Engineering;

public sealed class AutomationMedia(MediaStore storage,MediaCatalog catalog,OutputPlanner planner,MediaQueue queue,
    EngineDiscovery discovery)
{
    public async Task<StepReceipt> RunAsync(ExecutionContextInfo context,ActionPlan plan,string destination,CancellationToken ct)
    {
        var target=context.Target;
        string root=SafeFileSystem.Root(target.Project.Root);
        var settings=storage.Settings(target.Options.GitLimitMiB) with {Mode=OutputMode.External,Destination=destination};
        var paths=plan.Paths.Select(path=>
        {
            Guard.Require(AssetRules.IsAsset(path),"unsafe");
            return SafeFileSystem.ExistingFile(SafeFileSystem.Child(root,path));
        }).ToArray();
        var caps=await discovery.SelectAsync(target.Options.ConverterExecutable,ct);
        var result=await catalog.AnalyzeAsync(paths,caps,settings,ct,context.Progress,refresh:true);
        Guard.Require(result.Files.Count==paths.Length && result.ProblemCount==0,"unsupported");
        if(plan.Step.Action==AutoAction.InspectMedia)return new(result.Files.Count.ToString());
        ct.ThrowIfCancellationRequested();
        if(plan.Step.Action==AutoAction.Queue)
        {
            var pending=storage.Pending();
            var seen=pending.Select(j=>j.Source.Path).ToHashSet(RelativePath.Comparer);
            var jobs=result.Files.Where(f=>seen.Add(f.Path)).Select(f=>MediaJob.New(f,Presets.Default(f))).ToArray();
            if(jobs.Length==0)return new(Skip:"alreadyQueued");
            Guard.Require(pending.Count+jobs.Length<=context.Policy.QueueLimit,"queueLimit");
            storage.SaveJobs(jobs);
            return new(jobs.Length.ToString());
        }
        Guard.Require(plan.Step.Action==AutoAction.ConvertCopy,"invalidAction");
        var preset=Presets.BuiltIn.Single(x=>x.Name==plan.Step.Parameter);
        var media=planner.Prepare(result.Files.Select(f=>MediaJob.New(f,preset)),OutputMode.External,settings,caps,ct);
        if(media.Blocked>0)throw new MediaException(media.Jobs.First(x=>x.Error!=null).Error!);
        Guard.Require(media.Jobs.All(x=>x.Mode==OutputMode.External && x.Output!=null &&
            RelativePath.Under(x.Output,destination) && !RelativePath.Under(x.Output,root,true)),"unsafe");
        // The shared queue checks every job against its persisted, reviewed inputs.
        // Never reuse or discard a pending user job, even if the source is identical.
        ct.ThrowIfCancellationRequested();
        storage.SaveJobs(media.Jobs);
        BatchSummary summary;
        try{summary=await queue.RunAsync(media,null,ct);}
        finally{storage.RemovePending(media.Jobs.Select(x=>x.Id));}
        ct.ThrowIfCancellationRequested();
        var published=storage.GetBatch(media.Batch);
        Guard.Require(summary.Failed==0 && summary.Cancelled==0 && published.Count==paths.Length &&
            published.All(x=>x.Verified && x.Result!=null && File.Exists(SafeFileSystem.ExistingFile(x.Result.Path))),"verification");
        var sources=published.Select(x=>new AutomationFacts(Path.GetRelativePath(root,x.Source.Path).Replace('\\','/'),
            Bytes:x.Source.Size)).ToArray();
        return new(summary.Processed.ToString(),destination,[AutomationSignal.For(target.Project.Id,AutomationEvent.Converted,sources)]);
    }
}
