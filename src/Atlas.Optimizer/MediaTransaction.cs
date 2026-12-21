using System.Diagnostics;
using Atlas.Core;
using Atlas.Infrastructure;

namespace Atlas.Optimizer;

/// <summary>Write and decode a uniquely named staging file, then publish it in the same directory.</summary>
public sealed partial class MediaTransaction(LocalState state,MediaStore store,OutputPlanner planner,MediaEncoder encoder)
{
    internal FileStream Lease()
    {
        try
        {
            return new(SafeFileSystem.Child(state.Home,"optimizer.lock"),FileMode.OpenOrCreate,
                FileAccess.ReadWrite,FileShare.None);
        }
        catch(IOException ex){throw new MediaException("in-use",inner:ex);}
    }

    static async Task Recheck(MediaJob job,CancellationToken ct)
    {
        var source=job.Source;
        var path=SafeFileSystem.ExistingFile(source.Path);
        var info=new FileInfo(path);
        if(info.Length!=source.Size || info.LastWriteTimeUtc.Ticks!=source.Modified ||
            await ProjectPaths.InspectAsync(path,ct)!=source.Unity ||
            await Streams.HashAsync(path,ct)!=source.Sha256)throw new MediaException("changed");
    }

    string Staging(MediaJob job)
    {
        if(job.Destination==null || job.Output==null || !Enum.IsDefined(job.Mode))throw new MediaException("unsafe");
        var dir=SafeFileSystem.Root(job.Destination);
        if(!RelativePath.Comparer.Equals(Path.GetDirectoryName(job.Output),dir) ||
            (job.Mode==OutputMode.Replace)!=RelativePath.Comparer.Equals(job.Output,job.Source.Path))
            throw new MediaException("unsafe");
        ProjectPaths.PermitOutput(job.Source.Path,job.Source.Unity,dir,job.Mode,state);
        var file=SafeFileSystem.Child(dir,OutputPlanner.PartialName(job.Id,job.Options.Format));
        if(file!=job.Temp || RelativePath.Comparer.Equals(file,job.Source.Path) ||
            RelativePath.Comparer.Equals(file,job.Output))throw new MediaException("unsafe");
        return file;
    }
    void Clean(MediaJob job)
    {
        try
        {
            if(job.Temp!=null && File.Exists(job.Temp))StagingFile.RemoveOwned(Staging(job),job.TempIdentity);
        }
        catch(Exception e) when(SafeFileSystem.Recoverable(e) || e is MediaException)
        { state.Log("media-staging",e); }
    }
    async Task<string> Backup(MediaJob job,CancellationToken ct)
    {
        string path=planner.BackupPath(job,true);
        var part=path+".pending";
        SafeFileSystem.RequireVacant(path);
        SafeFileSystem.RequireVacant(part);
        try
        {
            using(var reserve=new StagingFile(part,allowExternalWriter:false))
            {
                job=job with {BackupIdentity=reserve.Identity};
                store.Save(job);
                await reserve.CopyVerifiedAsync(job.Source,ct);
            }
            ct.ThrowIfCancellationRequested();
            File.Move(part,path,false);
            return path;
        }
        finally { CleanBackupPart(job); }
    }
    void CleanBackupPart(MediaJob job)
    {
        try
        {
            string part=planner.BackupPath(job)+".pending";
            StagingFile.RemoveOwned(part,job.BackupIdentity);
        }
        catch(Exception e) when(SafeFileSystem.Recoverable(e) || e is MediaException)
        { state.Log("media-partial",e); }
    }

    internal async Task<MediaJob> ExecuteAsync(MediaJob job,MediaPlan plan,IProgress<MediaEvent>? sink,CancellationToken ct)
    {
        var timer=Stopwatch.StartNew();
        var throttle=new Stopwatch();
        string? last=null;
        void Progress(int percent,string stage)
        {
            if(last==stage && throttle.ElapsedMilliseconds<150)return;
            throttle.Restart();
            last=stage;
            sink?.Report(new(job.Id,percent,stage));
        }

        bool ownTemp=false,published=false;
        var limits=plan.Settings;
        try
        {
            ct.ThrowIfCancellationRequested();
            if(job.Error!=null)throw new MediaException(job.Error);
            var input=job.Source;
            var src=SafeFileSystem.ExistingFile(input.Path);
            string dest=job.Destination!;
            string target=job.Output!;
            ProjectPaths.PermitOutput(src,input.Unity,dest,job.Mode,state);
            MediaRules.Validate(input,job.Options,job.Mode,plan.Engine,limits);
            var temp=Staging(job);
            SafeFileSystem.RequireVacant(temp);
            planner.RequireSpace(dest,OutputPlanner.Estimate(job),limits);
            job=job with {Status=MediaStatus.Running,Updated=Units.Now};
            store.Save(job);
            sink?.Report(new(job.Id,1,"checking",job));
            // Deny writers while reading. The handle is closed before the final atomic publication.
            await using var guard=Streams.Read(src);
            await Recheck(job,ct);
            SafeFileSystem.RequireVacant(temp);
            using var reserve=new StagingFile(temp);
            ownTemp=true;
            job=job with {TempIdentity=reserve.Identity};
            store.Save(job);
            var result=await encoder.ProduceAsync(job,reserve,limits,plan.Engine,Progress,ct);
            ct.ThrowIfCancellationRequested();
            if(job.Mode==OutputMode.Replace)
            {
                Progress(91,"backup");
                planner.RequireSpace(state.Home,input.Size,limits);
                var backup=await Backup(job,ct);
                job=job with {Backup=backup,Updated=Units.Now};
                store.Save(job);
            }
            Progress(95,"publishing");
            // The copy was verified before the rename. Reopen and verify its final name,
            // holding it and the importer read-only until publication has finished.
            await using var saved=job.Mode==OutputMode.Replace
                ? Streams.Read(SafeFileSystem.ExistingFile(planner.BackupPath(job)),true) : null;
            if(saved!=null && (saved.Length!=input.Size || Convert.ToHexStringLower(
                await System.Security.Cryptography.SHA256.HashDataAsync(saved,ct))!=input.Sha256))
                throw new MediaException("backup");
            await using var sidecar=job.Mode==OutputMode.Replace && input.Unity.MetaHash!=null
                ? Streams.Read(SafeFileSystem.ExistingFile(src+".meta")) : null;
            await Recheck(job,ct);
            planner.RequireSpace(dest,0,limits);
            if(target!=SafeFileSystem.Child(SafeFileSystem.Root(dest),Path.GetFileName(target)))
                throw new MediaException("unsafe");
            if(job.Mode!=OutputMode.Replace)
            {
                SafeFileSystem.RequireVacant(target);
                SafeFileSystem.RequireVacant(target+".meta");
            }
            else if(target!=src || job.Backup==null)throw new MediaException("backup");
            var staging=SafeFileSystem.ExistingFile(Staging(job));
            await using(var staged=new FileStream(staging,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
            {
                staged.Flush(true);
                if(StagingFile.Identify(staged.SafeFileHandle)!=job.TempIdentity ||
                    staged.Length!=result.Bytes || Convert.ToHexStringLower(
                    await System.Security.Cryptography.SHA256.HashDataAsync(staged,ct))!=result.Sha256)
                    throw new MediaException("verify");
            }
            result=result with {Path=target,Backup=job.Backup};
            job=job with {Status=MediaStatus.Publishing,Result=result,Updated=Units.Now};
            store.Save(job);
            ProjectPaths.PermitOutput(src,input.Unity,dest,job.Mode,state);
            if(await ProjectPaths.InspectAsync(src,ct)!=input.Unity)throw new MediaException("changed");
            ct.ThrowIfCancellationRequested();
            if(job.Mode==OutputMode.Replace)
            {
                // Overlap both read handles. No writer can slip between the final read and ReplaceFile.
                using var publishing=new FileStream(src,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
                if(StagingFile.Identify(publishing.SafeFileHandle)!=StagingFile.Identify(guard.SafeFileHandle))
                    throw new MediaException("changed");
                await guard.DisposeAsync();
                File.Replace(staging,target,null);
            }
            else
            {
                SafeFileSystem.RequireVacant(target+".meta");
                File.Move(staging,target,false);
            }
            published=true;
            if(await Streams.HashAsync(SafeFileSystem.ExistingFile(target),CancellationToken.None)!=result.Sha256)
                throw new MediaException("verify");
            job=job with {Status=MediaStatus.Complete,Result=result with {ElapsedMs=timer.ElapsedMilliseconds},Temp=null};
        }
        catch(Exception ex) when(ex is not OutOfMemoryException)
        {
            var code=MediaException.Reason(ex);
            if(ex is not OperationCanceledException)state.Log("media-"+code,ex);
            job=job with {Status=published ? MediaStatus.Interrupted :
                ex is OperationCanceledException ? MediaStatus.Cancelled : MediaStatus.Failed,
                Error=code, Detail=(ex as MediaException)?.Detail??$"{last??"preflight"} · {ex.GetType().Name} {ex.HResult:X8}",
                Result=published?job.Result:null};
        }
        finally { if(ownTemp && !published)Clean(job); }
        job=job with {Elapsed=timer.ElapsedMilliseconds,Updated=Units.Now};
        store.Save(job);
        sink?.Report(new(job.Id,100,"done",job));
        return job;
    }

    /// <summary>Recover the journal without ever resuming a replacement or opening a project for writing.</summary>
    public async Task<int> RecoverAsync(CancellationToken ct)
    {
        using var lease=Lease();
        int recovered=0;
        foreach(var job in store.Unfinished())
        {
            ct.ThrowIfCancellationRequested();
            string? backup=null;
            bool matches=false;
            try
            {
                if(job.Mode==OutputMode.Replace)
                {
                    var expected=planner.BackupPath(job);
                    if(File.Exists(expected) &&
                        await Streams.HashAsync(SafeFileSystem.ExistingFile(expected),ct)==job.Source.Sha256)
                        backup=expected;
                    CleanBackupPart(job);
                }
                if(job.Status==MediaStatus.Publishing && job.Result is { } staged && staged.Path==job.Output &&
                    !File.Exists(job.Temp) && File.Exists(job.Output))
                {
                    matches=await Streams.HashAsync(SafeFileSystem.ExistingFile(staged.Path),ct)==staged.Sha256;
                }
            }
            catch(Exception ex) when(SafeFileSystem.Recoverable(ex) || ex is MediaException)
            { state.Log("media-rescue",ex); }
            Clean(job);
            store.Save(job with {Status=MediaStatus.Interrupted,Updated=Units.Now,Backup=backup,
                Error=matches?"published-check":"interrupted",Result=matches?job.Result:null});
            recovered++;
        }
        return recovered + await RecoverModelsAsync(ct).ConfigureAwait(false);
    }

    public async Task<string> RecoverCopyAsync(string jobId,string destination,CancellationToken ct)
    {
        var job=store.Get(jobId)??throw new MediaException("missing");
        if(job.Backup==null || job.Mode!=OutputMode.Replace || job.Backup!=planner.BackupPath(job))
            throw new MediaException("backup");
        var backup=SafeFileSystem.ExistingFile(job.Backup);
        var root=SafeFileSystem.Root(destination);
        ProjectPaths.PermitOutput(job.Source.Path,job.Source.Unity,root,OutputMode.External,state);
        var target=OutputPlanner.FreeName(root,Path.GetFileNameWithoutExtension(job.Source.Path),
            Path.GetExtension(job.Source.Path)[1..]);
        var partial=SafeFileSystem.Child(root,OutputPlanner.PartialName(Guid.NewGuid().ToString("N"),job.Options.Format));
        SafeFileSystem.RequireVacant(partial);
        planner.RequireSpace(root,job.Source.Size,store.Settings());
        string? key=null;
        try
        {
            using(var writer=new StagingFile(partial,allowExternalWriter:false))
            {
                key=writer.Identity;
                await writer.CopyVerifiedAsync(job.Source with {Path=backup},ct);
            }
            if(await Streams.HashAsync(SafeFileSystem.ExistingFile(partial),ct)!=job.Source.Sha256)
                throw new MediaException("backup");
            ct.ThrowIfCancellationRequested();
            SafeFileSystem.Root(root);
            SafeFileSystem.RequireVacant(target+".meta");
            File.Move(partial,target,false);
            return target;
        }
        finally
        {
            StagingFile.RemoveOwned(partial,key);
        }
    }
}
