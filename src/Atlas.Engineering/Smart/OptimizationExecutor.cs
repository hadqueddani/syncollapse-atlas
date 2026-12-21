using System.Security.Cryptography;
using Atlas.Analytics;
using Atlas.Core;
using Atlas.Infrastructure;
using Atlas.Storage;
using Atlas.Unity;
using Atlas.VersionControl;

namespace Atlas.Engineering;

/// <summary>Review a verified batch, then authorize its exact ID. Never execute an imported desktop report.</summary>
public sealed partial class OptimizationExecutor(EngineeringStore store,AtlasDatabase catalog,LocalState state,
    OptimizationAnalysis analyzer,Scanner scanner)
{
    public string RecoveryFolder(string id)
    {
        Guard.Require(Guid.TryParseExact(id,"N",out _),"journal");
        return SafeFileSystem.Child(state.Home,"Recovery/Smart/"+id);
    }

    static string Payload(string folder,int index,bool sidecar=false) =>
        SafeFileSystem.Child(folder,$"{index:D5}"+(sidecar?".meta.bin":".source.bin"));
    static string RootKey(Project p)=>GitPreflight.Digest(SafeFileSystem.Root(p.Root).Replace('\\','/'));
    static string Stage(Project p,string id,int index,string key)
    {
        var parent=RelativePath.Parent(key);
        return SafeFileSystem.Child(p.Root,parent+"/.atlas-smart-"+id+"-"+index+".pending");
    }

    static void Capacity(string target,long bytes)
    {
        var volume=new DriveInfo(Path.GetPathRoot(target)!);
        Guard.Require(volume.AvailableFreeSpace>=checked(bytes+4*Units.MiB),"space");
    }

    void Identity(Project p,ActionRecord job)
    {
        var current=catalog.Get(p.Id);
        Guard.Require(p.Id==job.Plan.Project && job.RootKey==RootKey(p) && current?.Root==p.Root &&
            current.Info.Complete && !current.Archived && new ProjectProbe().Inspect(p.Root).Complete,"projectMismatch");
        Guard.Require(Guid.TryParseExact(job.Plan.Id,"N",out _) && job.Plan.Ready && job.Plan.Steps.Length<=2000,"journal");
        SafeFileSystem.Separate(p.Root,state.Home);
        if(job.Plan.AssetReview is {} review)ValidatePairs(job.Plan,review);
        HashSet<string> unique=new(RelativePath.Comparer);
        foreach (var step in job.Plan.Steps)
        {
            Guard.Require(step.Signature!=null && step.Signature.Hash.Length==64 && step.Signature.Size>=0 &&
                step.Signature.Modified>0 && RelativePath.Validate(step.Path)==step.Path && unique.Add(step.Path),"journal");
            Guard.Hex(step.Signature!.Hash,64);
            if(job.Plan.AssetReview!=null)continue;
            if (!job.Plan.Editor)
            {
                Guard.Require(step.Execution==Execution.LocalReview && step.Changes is [{Action:ChangeAction.Quarantine}] &&
                    RecoveryRules.Eligible(step.Path) && AssetRules.Cache(step.Path) &&
                    !step.Path.Contains("/.atlas-",StringComparison.OrdinalIgnoreCase) &&
                    !step.Path.Split('/').Any(x=>x.ToLowerInvariant() is ".git" or ".hg" or ".svn"),"unsafe");
            }
            else
            {
                Guard.Require(step.Execution==Execution.EditorReview && step.Path.StartsWith("Assets/",StringComparison.Ordinal)
                    && !step.Path.EndsWith(".meta",StringComparison.OrdinalIgnoreCase) && step.Signature.MetaHash.Length==64 &&
                    AssetRules.IsGuid(step.Signature.Guid) && step.Changes.All(x=>x.Action is not (ChangeAction.None or ChangeAction.Quarantine)),"unsafe");
            }
        }
    }

    static void Closed(Project p,EditorLease? lease=null)
    {
        if(lease!=null)lease.Check();
        else if(SafeFileSystem.EditorActive(p.Root))throw new EngineeringException("editorOpen");
        GitUnlocked(p);
    }

    static void GitUnlocked(Project p)
    {
        var repo=ProjectProbe.RepositoryRoot(p.Root);
        if(repo!=null && Directory.Exists(SafeFileSystem.Child(repo,".git")) && File.Exists(SafeFileSystem.Child(repo,".git/index.lock")))
            throw new EngineeringException("gitReview");
    }

    static async Task GuardSource(Project p,PlanStep step,bool meta,CancellationToken ct)
    {
        string path=meta?step.Path+".meta":step.Path;
        var sig=step.Signature!;
        var expected=meta ? new Entry(path,sig.MetaSize,sig.MetaModified) : new Entry(path,sig.Size,sig.Modified);
        SafeFileSystem.RequireUnchanged(p.Root,expected);
        string file=SafeFileSystem.Child(p.Root,path);
        if (sig.MetaHash=="" || meta)
        {
            Guard.Require(!File.GetAttributes(file).HasFlag(FileAttributes.ReadOnly),"permissions");
            using var permission=new FileStream(file,FileMode.Open,FileAccess.ReadWrite,FileShare.Read);
        }
        string current=await Streams.HashAsync(file,ct).ConfigureAwait(false);
        Guard.Require(current==(meta?sig.MetaHash:sig.Hash),"changed");
        SafeFileSystem.RequireUnchanged(p.Root,expected);
    }

    async Task Preflight(Project p,ActionRecord job,GitSession? session,CancellationToken ct)
    {
        Identity(p,job);
        var plan=job.Plan;
        Guard.Require(p.ScannedUtc==plan.Scanned && catalog.Get(p.Id)?.ScannedUtc==plan.Scanned &&
            plan.Revision==analyzer.Revision(p),"stale");
        if(plan.AssetReview!=null)GitUnlocked(p);
        else if(!plan.Editor)Closed(p);
        var git=await GitPreflight.ReadAsync(p,session,ct).ConfigureAwait(false);
        Guard.Require(git.State is "none" or "clean" or "dirty" && git.State==plan.Git.State &&
            git.Fingerprint==plan.Git.Fingerprint,"gitReview");
        var pending=git.Paths?.ToHashSet(RelativePath.Comparer)??[];
        foreach(var step in plan.Steps)
        {
            ct.ThrowIfCancellationRequested();
            Guard.Require(!pending.Contains(step.Path) && !pending.Contains(step.Path+".meta"),"gitPending");
            await GuardSource(p,step,false,ct);
            if (plan.Editor)
            {
                Guard.Require(catalog.FileAt(p.Id,step.Path+".meta")?.Guid==step.Signature!.Guid,"changed");
                await GuardSource(p,step,true,ct);
            }
        }
    }

    public Task<ActionRecord> PrepareAsync(Project p,OptimizationPlan plan,GitSession? session,CancellationToken ct,
        IProgress<WorkProgress>? progress=null) => Task.Run(async () =>
    {
        ct.ThrowIfCancellationRequested();
        var job=new ActionRecord(plan,RootKey(p),ActionState.Preparing,Units.Now,[]);
        Identity(p,job);
        Guard.Require(!store.HistoryOfActions(p.Id,2000).Any(x=>x.Id==plan.Id),"journal");
        var vault=RecoveryFolder(plan.Id);
        SafeFileSystem.RequireVacant(vault);
        job=store.Record(job,ActionState.Preparing,true);
        try
        {
            await Preflight(p,job,session,ct);
            long needed=plan.Steps.Sum(s=>checked(s.Signature!.Size+s.Signature.MetaSize));
            Capacity(state.Home,needed);
            Directory.CreateDirectory(vault);
            SafeFileSystem.Root(vault);
            var gate=new ProgressGate(progress);
            long bytes=0;
            for(int i=0;i<plan.Steps.Length;i++)
            {
                var step=plan.Steps[i];
                async Task Copy(bool meta)
                {
                    string path=step.Path+(meta?".meta":"");
                    var source=SafeFileSystem.Child(p.Root,path);
                    var target=Payload(vault,i,meta);
                    var copied=await Streams.CopyNewAsync(source,target,ct);
                    var sig=step.Signature!;
                    Guard.Require(copied.Hash==(meta?sig.MetaHash:sig.Hash) &&
                        await Streams.HashAsync(target,ct)==copied.Hash,"verification");
                    bytes=checked(bytes+copied.Size);
                }
                await Copy(false);
                if(plan.Editor) await Copy(true);
                gate.Report("backup",i+1,plan.Steps.Length,step.Path,bytes);
            }
            Guard.Require(bytes==needed,"verification");
            ct.ThrowIfCancellationRequested();
            Streams.AtomicJson(SafeFileSystem.Child(vault,"plan.json"),plan);
            return store.Record(job with { BackedUp=bytes },ActionState.Prepared);
        }
        catch(Exception ex)
        {
            state.Log("smart-prepare",ex);
            store.Record(job with {Issue=Error(ex)},ex is OperationCanceledException?ActionState.Cancelled:ActionState.Failed);
            throw;
        }
    },ct);

    public ActionRecord Cancel(Project p,string id)
    {
        var job=store.Action(p.Id,id);
        Guard.Require(job.State==ActionState.Prepared,"journal");
        return store.Record(job,ActionState.Cancelled);
    }

    static string Error(Exception ex) => ex is EngineeringException e?e.Code:ex.GetType().Name;

    async Task Verify(Project p,ActionRecord job,CancellationToken ct)
    {
        Identity(p,job);
        string vault=SafeFileSystem.Root(RecoveryFolder(job.Plan.Id));
        var saved=Streams.ReadJson<OptimizationPlan>(SafeFileSystem.Child(vault,"plan.json"),64*Units.MiB);
        Guard.Require(Exchange.Pack(job.Plan)==Exchange.Pack(saved),"journal");
        for(int i=0;i<job.Plan.Steps.Length;i++)
        {
            var sig=job.Plan.Steps[i].Signature!;
            Guard.Require(await Streams.HashAsync(Payload(vault,i),ct)==sig.Hash,"verification");
            if(job.Plan.Editor) Guard.Require(await Streams.HashAsync(Payload(vault,i,true),ct)==sig.MetaHash,"verification");
        }
    }
}
