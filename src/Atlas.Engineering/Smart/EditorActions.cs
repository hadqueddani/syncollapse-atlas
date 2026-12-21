using System.Text.Json;
using Atlas.Core;
using Atlas.VersionControl;
using Atlas.Infrastructure;

namespace Atlas.Engineering;

public sealed record EditorChange(string Path,string Guid,string SourceHash,string MetaHash,Suggestion[] Changes,string Risk,string? RestoreHash=null);
public sealed record EditorRequest(string Schema,int Version,string Kind,string Id,string Plan,string ProjectKey,string Unity,
    string Platform,string Target,long Created,long Expires,EditorChange[] Files);

public sealed record ReceiptItem(string Path,string Guid,string SourceHash,string BeforeHash,string MetaHash,string Before,
    string After,bool SameReferences,int ImportErrors,long NativeBefore,long NativeAfter,string[] References);
public sealed record EditorReceipt(string Schema,int Version,string Id,string Plan,string ProjectKey,bool Success,string Result,
    ReceiptItem[] Files);

public sealed partial class OptimizationExecutor
{
    public const string ReceiptFolder="Library/SyncollapseAtlas/receipts";

    public Task<ActionRecord> RequestEditorAsync(Project p,string id,string confirmation,GitSession? session,
        string directory,CancellationToken ct,bool undo=false,string? onlyPath=null) => Task.Run(async () =>
    {
        var job=store.Action(p.Id,id);
        Guard.Require(id==confirmation && job.Plan.Editor && (undo ?
            job.State is ActionState.EditorApplied or ActionState.PartlyRestored : job.State==ActionState.Prepared),"confirm");
        await Verify(p,job,ct);
        if (!undo) await Preflight(p,job,session,ct);
        else
        {
            var git=await GitPreflight.ReadAsync(p,session,ct);
            Guard.Require(git.State is "none" or "clean" or "dirty","gitReview");
            Guard.Require(!(git.Paths??[]).Intersect(job.Plan.Steps.Select(s=>s.Path),RelativePath.Comparer).Any(),"gitPending");
        }
        directory=SafeFileSystem.Root(directory);
        SafeFileSystem.Separate(p.Root,directory);
        string request=Guid.NewGuid().ToString("N");
        var previous=job.Results.ToDictionary(x=>x.Path);
        List<EditorChange> items=[];
        foreach (var step in job.Plan.Steps)
        {
            var sig=step.Signature!;
            string hash=sig.MetaHash;
            if (undo)
            {
                if (onlyPath!=null && onlyPath!=step.Path || previous[step.Path].Reverted) continue;
                hash=previous[step.Path].MetaHash;
                Guard.Require(await Streams.HashAsync(SafeFileSystem.Child(p.Root,step.Path),ct)==sig.Hash &&
                    await Streams.HashAsync(SafeFileSystem.Child(p.Root,step.Path+".meta"),ct)==hash,"changed");
            }
            items.Add(new(step.Path,sig.Guid,sig.Hash,hash,step.Changes,step.Risk.ToString(),undo?sig.MetaHash:null));
        }
        Guard.Require(items.Count>0,"nothingSelected");
        long now=Units.Now;
        var packet=new EditorRequest("atlas.change",1,undo?"undo":"apply",request,id,job.RootKey,p.Info.Version,
            job.Plan.Platform.Target.ToString(),job.Plan.Platform.ImportTarget,now,now+TimeSpan.FromHours(2).Ticks,[..items]);
        string output=SafeFileSystem.Child(directory,$"Atlas-{packet.Kind}-{request}.json");
        var raw=JsonSerializer.SerializeToUtf8Bytes(packet,Exchange.Json);
        Guard.Require(raw.Length<=4*Units.MiB,"splitBatch");
        ct.ThrowIfCancellationRequested();
        string pending=SafeFileSystem.Child(directory,".atlas-"+request+".pending");
        SafeFileSystem.RequireVacant(output);
        // Commit the receipt key before publishing anything Unity could open, even on a hard stop.
        var waiting=store.Record(job with {Request=output,RequestKey=request,Expires=packet.Expires,Issue="",
            UndoPaths=undo?items.Select(x=>x.Path).ToArray():null},undo?ActionState.AwaitingUndo:ActionState.AwaitingEditor);
        bool created=false;
        try
        {
            using(var f=new FileStream(pending,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                created=true;
                f.Write(raw);
                f.Flush(true);
            }
            ct.ThrowIfCancellationRequested();
            File.Move(pending,output);
            return waiting;
        }
        catch(Exception ex)
        {
            state.Log("smart-request",ex);
            if(created)
            {
                try { File.Delete(SafeFileSystem.Child(directory,Path.GetFileName(pending))); }
                catch(Exception cleanup) { state.Log("smart-request-staging",cleanup); }
            }
            store.Record(waiting with {Issue="requestWrite"},undo?job.State:ActionState.EditorFailed);
            throw;
        }
    },ct);

    public Task<ActionRecord> ReconcileEditorAsync(Project p,string id,CancellationToken ct,IProgress<WorkProgress>? progress=null) =>
        Task.Run(async () =>
    {
        var job=store.Action(p.Id,id);
        Identity(p,job);
        Guard.Require(job.Plan.Editor && job.State is ActionState.AwaitingEditor or ActionState.AwaitingUndo &&
            Guid.TryParseExact(job.RequestKey,"N",out _),"journal");
        await Verify(p,job,ct);
        var response=SafeFileSystem.Child(p.Root,ReceiptFolder+"/"+job.RequestKey+".json");
        if(!File.Exists(response) && job.Expires>0 && job.Expires<=Units.Now)
        {
            Closed(p);
            var pending=SafeFileSystem.Child(p.Root,"Library/SyncollapseAtlas/transactions/"+id+"/"+
                (job.State==ActionState.AwaitingEditor?"apply":"undo-"+job.RequestKey)+"/ready");
            Guard.Require(!File.Exists(pending),"editorInterrupted");
            var previous=job.Results.ToDictionary(x=>x.Path);
            foreach(var step in job.Plan.Steps)
            {
                var sig=step.Signature!;
                var pre=previous.TryGetValue(step.Path,out var old)?old.MetaHash:sig.MetaHash;
                var path=SafeFileSystem.Child(p.Root,step.Path);
                Guard.Require(await Streams.HashAsync(path,ct)==sig.Hash && await Streams.HashAsync(path+".meta",ct)==pre,"changed");
            }
            return store.Record(job with { Issue="expired" },job.State==ActionState.AwaitingEditor?ActionState.Cancelled:
                job.Results.Any(x=>x.Reverted)?ActionState.PartlyRestored:ActionState.EditorApplied);
        }
        Guard.Require(File.Exists(response),"receiptPending");
        using var file=Streams.Read(response);
        Guard.Require(file.Length<=32*Units.MiB,"largeReport");
        var receipt=await JsonSerializer.DeserializeAsync<EditorReceipt>(file,Exchange.Json,ct)??throw new EngineeringException("receipt");
        Guard.Require(receipt.Schema=="atlas.receipt" && receipt.Version==1 && receipt.Id==job.RequestKey &&
            receipt.Plan==id && job.RootKey==receipt.ProjectKey && receipt.Files!=null,"receipt");
        if (!receipt.Success)
        {
            Guard.Require(receipt.Files!.Length==0,"receipt");
            var failure=receipt.Result is "rolledBack" or "rejected"?"editorRejected":"editorInterrupted";
            return store.Record(job with {Issue=failure},failure=="editorInterrupted"?ActionState.NeedsReview:
                job.State==ActionState.AwaitingUndo?(job.Results.Any(r=>r.Reverted)?ActionState.PartlyRestored:ActionState.EditorApplied):ActionState.EditorFailed);
        }
        Guard.Require(receipt.Result=="ok","receipt");
        var outputs=job.Results.ToDictionary(x=>x.Path);
        bool undo=job.State==ActionState.AwaitingUndo;
        var want=job.Plan.Steps.Where(t=>!undo || (job.UndoPaths?.Contains(t.Path)??false)).ToDictionary(x=>x.Path);
        Guard.Require(receipt.Files!.Length==want.Count && want.Count>0,"receipt");
        foreach(var row in receipt.Files)
        {
            ct.ThrowIfCancellationRequested();
            if(row==null || row.Path==null || !want.Remove(row.Path,out var step)) throw new EngineeringException("receipt");
            var sig=step.Signature!;
            Guard.Text(row.Before,4096,true); Guard.Text(row.After,4096,true);
            Guard.Bytes(row.NativeBefore,row.NativeAfter);
            Guard.Hex(row.MetaHash,64);
            Guard.Require(row.Before!=row.After && row.MetaHash.Length==64,"receipt");
            Guard.Require(row.Guid==sig.Guid && row.SourceHash==sig.Hash && row.SameReferences && row.ImportErrors==0 &&
                row.BeforeHash==(undo?outputs[row.Path].MetaHash:sig.MetaHash) &&
                (undo?row.MetaHash==sig.MetaHash:row.MetaHash!=row.BeforeHash) && row.References is {Length:<=100000},"receipt");
            foreach(var link in row.References!) Guard.Path(link,true);
            Guard.Require(row.References!.Distinct().Count()==row.References!.Length &&
                (!undo || row.References.SequenceEqual(outputs[row.Path].References??[])),"receipt");
            string path=SafeFileSystem.Child(p.Root,step.Path);
            Guard.Require(await Streams.HashAsync(path,ct)==sig.Hash &&
                await Streams.HashAsync(SafeFileSystem.ExistingFile(path+".meta"),ct)==row.MetaHash,"changed");
            outputs[step.Path]=new(step.Path,row.Before,row.After,0,row.MetaHash,true,true,0,
                row.NativeBefore>0?row.NativeBefore:null,row.NativeAfter>0?row.NativeAfter:null,undo,row.References);
        }
        await scanner.ScanAsync(p,ct,progress);
        foreach(var step in job.Plan.Steps)
            Guard.Require(catalog.FileAt(p.Id,step.Path+".meta")?.Guid==step.Signature!.Guid,"verification");
        var stateAfter=undo?outputs.Values.All(x=>x.Reverted)?ActionState.Restored:ActionState.PartlyRestored:ActionState.EditorApplied;
        return store.Record(job with {Results=[..outputs.Values],Issue=""},stateAfter);
    },ct);
}
