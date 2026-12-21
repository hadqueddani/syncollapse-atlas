using System.Security.Cryptography;
using Atlas.Core;
using Atlas.VersionControl;
using Atlas.Infrastructure;

namespace Atlas.Engineering;

public sealed partial class OptimizationExecutor
{
    public Task<ActionRecord> ApplyLocalAsync(Project p,string id,string confirmation,GitSession? session,
        CancellationToken ct,IProgress<WorkProgress>? progress=null) => Task.Run(async () =>
    {
        ct.ThrowIfCancellationRequested();
        var job=store.Action(p.Id,id);
        Guard.Require(id==confirmation && job.State==ActionState.Prepared && !job.Plan.Editor,"confirm");
        var gate=new ProgressGate(progress);
        List<ChangeEvidence> results=[];
        int touched=0;
        EditorLease? lease=null;
        try
        {
            await Verify(p,job,ct);
            await Preflight(p,job,session,ct);
            if(job.Plan.AssetReview is {} review)
            {
                lease=await EditorLease.Acquire(p,job.Plan,false,null,ct,progress);
                await RecheckAssets(p,review,ct,progress);
                Closed(p,lease);
                var latest=await GitPreflight.ReadAsync(p,session,ct);
                Guard.Require(latest.State==job.Plan.Git.State && latest.Fingerprint==job.Plan.Git.Fingerprint,"gitReview");
            }
            job=store.Record(job,ActionState.Applying);
            for(int i=0;i<job.Plan.Steps.Length;i++)
            {
                ct.ThrowIfCancellationRequested();
                var step=job.Plan.Steps[i];
                var s=step.Signature!;
                Closed(p,lease);
                SafeFileSystem.RequireUnchanged(p.Root,new(step.Path,s.Size,s.Modified));
                string file=SafeFileSystem.Child(p.Root,step.Path);
                string staged=Stage(p,id,i,step.Path);
                SafeFileSystem.RequireVacant(staged);
                // A write-ahead record and a verified recovery copy exist before the first move.
                using(var locked=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete,
                    32*1024,FileOptions.SequentialScan|FileOptions.Asynchronous))
                {
                    Guard.Require(Convert.ToHexStringLower(await SHA256.HashDataAsync(locked,ct))==s.Hash,"changed");
                    ct.ThrowIfCancellationRequested();
                    Closed(p,lease);
                    File.Move(file,staged);
                    touched=i+1;
                    try
                    {
                        Guard.Require(await Streams.HashAsync(staged,ct)==s.Hash,"changed");
                        Guard.Require(await Streams.HashAsync(Payload(RecoveryFolder(id),i),ct)==s.Hash,"verification");
                        File.Delete(staged);
                    }
                    catch
                    {
                        if(File.Exists(staged) && !File.Exists(file)) File.Move(staged,file);
                        throw;
                    }
                }
                Guard.Require(!File.Exists(file),"verification");
                results.Add(new(step.Path,s.Hash,"",s.Size));
                gate.Report("quarantine",i+1,job.Plan.Steps.Length,step.Path,force:i==0);
            }
            ct.ThrowIfCancellationRequested();
            await scanner.ScanAsync(p,ct,progress);
            foreach(var step in job.Plan.Steps)
                Guard.Require(catalog.FileAt(p.Id,step.Path)==null && !File.Exists(SafeFileSystem.Child(p.Root,step.Path)),"verification");
            return store.Record(job with { Results=[..results] },ActionState.Applied);
        }
        catch(Exception ex)
        {
            state.Log("smart-apply",ex);
            var status=ex is OperationCanceledException?ActionState.Cancelled:ActionState.Failed;
            if (touched>0)
            {
                try
                {
                    // Roll back only missing paths belonging to this transaction. Never replace a newer file.
                    var restored=await RestoreMissing(p,job,null,CancellationToken.None,null,touched,lease);
                    results=[..restored];
                    await scanner.ScanAsync(p,CancellationToken.None);
                    status=ActionState.Restored;
                }
                catch (Exception recovery)
                {
                    status=ActionState.NeedsReview;
                    state.Log("smart-recovery",recovery);
                }
            }
            store.Record(job with { Results=[..results],Issue=Error(ex) },status);
            throw;
        }
        finally{lease?.Dispose();}
    },ct);

    public Task<ActionRecord> RestoreAsync(Project p,string id,bool confirmed,CancellationToken ct,string? onlyPath=null,
        IProgress<WorkProgress>? progress=null) => Task.Run(async () =>
    {
        var job=store.Action(p.Id,id);
        Guard.Require(confirmed && !job.Plan.Editor && job.State is ActionState.Applied or ActionState.PartlyRestored or
            ActionState.Interrupted or ActionState.NeedsReview,"confirm");
        await Verify(p,job,ct);
        if(onlyPath!=null) Guard.Require(job.Plan.Steps.Any(s=>s.Path==onlyPath),"journal");
        using var lease=await EditorLease.Acquire(p,job.Plan,true,onlyPath,ct,progress);
        await CheckGuidConflicts(p,job.Plan,onlyPath,ct,progress);
        Closed(p,lease);
        job=store.Record(job,ActionState.Restoring);
        try
        {
            var results=await RestoreMissing(p,job,onlyPath,ct,progress,lease:lease);
            await scanner.ScanAsync(p,ct,progress);
            return store.Record(job with { Results=results,Issue="" },results.All(x=>x.Reverted)?
                ActionState.Restored:ActionState.PartlyRestored);
        }
        catch(Exception ex)
        {
            state.Log("smart-restore",ex);
            store.Record(job with {Issue=Error(ex)},ActionState.NeedsReview);
            throw;
        }
    },ct);

    async Task<ChangeEvidence[]> RestoreMissing(Project p,ActionRecord job,string? onlyPath,CancellationToken ct,
        IProgress<WorkProgress>? progress,int touched=int.MaxValue,EditorLease? lease=null)
    {
        var plan=job.Plan;
        var vault=SafeFileSystem.Root(RecoveryFolder(plan.Id));
        var gate=new ProgressGate(progress);
        var results=new List<ChangeEvidence>();
        long required=0;
        foreach(var step in plan.Steps.Take(touched).Where(s=>Selected(plan,s.Path,onlyPath)))
        {
            var path=SafeFileSystem.Child(p.Root,step.Path);
            if (File.Exists(path)) Guard.Require(await Streams.HashAsync(path,ct)==step.Signature!.Hash,"occupied");
            else required=checked(required+step.Signature!.Size);
        }
        Capacity(p.Root,required);
        for(int i=0;i<Math.Min(plan.Steps.Length,touched);i++)
        {
            ct.ThrowIfCancellationRequested();
            var target=plan.Steps[i];
            var sig=target.Signature!;
            string file=SafeFileSystem.Child(p.Root,target.Path);
            bool restore=Selected(plan,target.Path,onlyPath);
            if (restore)
            {
                Closed(p,lease);
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                file=SafeFileSystem.Child(p.Root,target.Path);
                string partial=Stage(p,plan.Id,i,target.Path);
                if (!File.Exists(file))
                {
                    if (File.Exists(partial))
                        Guard.Require(await Streams.HashAsync(partial,ct)==sig.Hash,"occupied");
                    else
                    {
                        string pending=partial+"."+Guid.NewGuid().ToString("N");
                        var result=await Streams.CopyNewAsync(Payload(vault,i),pending,ct);
                        Guard.Require(result.Size==sig.Size && result.Hash==sig.Hash && await Streams.HashAsync(pending,ct)==sig.Hash,
                            "verification");
                        File.Move(pending,partial);
                    }
                    File.SetLastWriteTimeUtc(partial,new(sig.Modified,DateTimeKind.Utc));
                    Closed(p,lease);
                    File.Move(partial,file);
                }
                Guard.Require(await Streams.HashAsync(file,ct)==sig.Hash,"verification");
            }
            bool present=restore || File.Exists(file) && await Streams.HashAsync(file,ct)==sig.Hash;
            results.Add(new(target.Path,sig.Hash,present?sig.Hash:"",present?0:sig.Size,Reverted:present));
            gate.Report("restore",i+1,plan.Steps.Length,target.Path);
        }
        return [..results];
    }
}
