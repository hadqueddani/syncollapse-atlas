using Atlas.Core;
using Atlas.Infrastructure;

namespace Atlas.Backups;

public sealed partial class BackupService(IOperations operations,IProjectCatalog catalog,LocalState local)
{
    public const string Extension=".atlas";
    public const string Partial=".partial";

    static string Key()=>Guid.NewGuid().ToString("N");

    static bool Exclude(string root,string key,BackupOptions options)
    {
        if (key.Contains('/')) return false;
        if (!options.IncludeGit && key.Equals(".git",StringComparison.OrdinalIgnoreCase)) return true;
        if (options.IncludeCaches) return false;
        return (key.ToLowerInvariant() is "library" or "temp" or "obj" or "logs") && Directory.Exists(SafeFileSystem.Child(root,key));
    }

    void CheckSource(Project source)
    {
        var current=catalog.Get(source.Id);
        if (current==null || !RelativePath.Comparer.Equals(source.Root,current.Root))
            throw new InvalidOperationException("The project root changed. Refresh the project before backup.");
        var root=SafeFileSystem.Root(source.Root);
        SafeFileSystem.Separate(local.Home,root);
        if (SafeFileSystem.EditorActive(root)) throw new IOException("Close Unity before taking a backup.");
        if (Directory.Exists(SafeFileSystem.Child(root,".git")) && File.Exists(SafeFileSystem.Child(root,".git/index.lock")))
            throw new IOException("The Git index is locked. Finish other operations first.");
    }

    void OutsideProjects(string target)
    {
        SafeFileSystem.Separate(local.Home,target);
        SafeFileSystem.Separate(AppContext.BaseDirectory,target);
        foreach(var project in catalog.Projects().Concat(catalog.Projects(archived:true)))
            SafeFileSystem.Separate(project.Root,target);
    }

    ArchiveBook? FindBase(long project,string folder,CancellationToken ct)
    {
        for (int offset=0;;offset+=200)
        {
            ct.ThrowIfCancellationRequested();
            var records=operations.HistoryOf(project,["full","incremental"],offset);
            var found=records.FirstOrDefault(row=>row.Status=="verified" && row.Detail.Length==64 &&
                RelativePath.Comparer.Equals(Path.GetDirectoryName(row.Location),folder));
            if (found!=null)
            {
                var prior=ArchiveFormat.Read(found.Location,found.Detail,ct);
                RequireIdentity(found,prior);
                return prior;
            }
            if (records.Count<200) return null;
        }
    }

    public Task<OperationRecord> CreateAsync(Project source,string folder,BackupOptions options,CancellationToken ct,
        IProgress<WorkProgress>? progress=null) => Task.Run(()=>
    {
        ct.ThrowIfCancellationRequested();
        string root=source.Root;
        var id=Guid.NewGuid();
        string key=id.ToString("N");
        string destination=SafeFileSystem.Child(SafeFileSystem.Root(folder),key+Extension);
        OutsideProjects(destination);
        SafeFileSystem.RequireVacant(destination);
        string partial=SafeFileSystem.Child(folder,key+Extension+Partial);
        SafeFileSystem.RequireVacant(partial);
        var record=new OperationRecord(key,source.Id,Units.Now,options.Incremental?"incremental":"full",destination,"running");
        operations.Record(record);
        var gate=new ProgressGate(progress);
        try
        {
            CheckSource(source);
            var prior=options.Incremental ? FindBase(source.Id,folder,ct) ??
                throw new InvalidOperationException("Create a verified full backup in this folder before starting an incremental backup.") : null;
            var old=prior?.Rows.Where(p=>!p.Item.Directory).ToDictionary(p=>p.Item.Relative,RelativePath.Comparer);
            var index=new List<Payload>();
            long done=0;
            int count=0;
            string digest;
            using(var output=new FileStream(partial,FileMode.CreateNew,FileAccess.Write,FileShare.None,128*1024,FileOptions.SequentialScan))
            using(var pipe=new ContentPipe())
            {
                ArchiveFormat.Begin(output,id);
                foreach(var entry in SafeFileSystem.Walk(root,ct,skip:key=>Exclude(root,key,options),includeDirectories:true))
                {
                    ct.ThrowIfCancellationRequested();
                    if (index.Count>=ArchiveFormat.MaxRows) throw new InvalidDataException("Project exceeds the v1 backup entry limit.");
                    if (entry.Directory)
                    {
                        index.Add(new(entry,Guid.Empty,0,""));
                        continue;
                    }
                    if (RelativePath.Name(entry.Relative).Equals(".git",StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Linked Git files can point outside the project. Use a standalone checkout or exclude the local .git folder.");
                    string inputPath=SafeFileSystem.Child(root,entry.Relative);
                    using var input=Streams.Read(inputPath);
                    if (input.Length!=entry.Bytes) throw new IOException("A source file changed. Retry after edits finish.");
                    bool reused=false;
                    void Report(long n)=>gate.Report("backup",count,null,entry.Relative,done+n);
                    if (old!=null && old.TryGetValue(entry.Relative,out var previous) && previous.Item.Bytes==entry.Bytes)
                    {
                        var sourceHash=pipe.Copy(input,entry.Bytes,null,ct,Report);
                        if (sourceHash==previous.Hash)
                        {
                            index.Add(previous with { Item=entry });
                            reused=true;
                        }
                        else input.Position=0;
                    }
                    if (!reused)
                    {
                        long offset=output.Position;
                        string hash=pipe.Copy(input,entry.Bytes,output,ct,Report);
                        index.Add(new(entry,id,offset,hash));
                    }
                    SafeFileSystem.RequireUnchanged(root,entry);
                    done=checked(done+entry.Bytes);
                    gate.Report("backup",++count,null,entry.Relative,done);
                }
                if (count==0) throw new InvalidDataException("Refusing an empty project backup.");
                VerifySourceTree(root,index,options,ct,gate);
                CheckSource(source);
                ct.ThrowIfCancellationRequested();
                digest=ArchiveFormat.Finish(output,source,id,record.Utc,options,index,ct);
            }
            record=record with { Status="verifying", Bytes=done, Count=count, Detail=digest };
            operations.Record(record);
            var book=ArchiveFormat.Read(partial,digest,ct);
            RequireIdentity(record,book);
            VerifyAll(partial,book,gate,ct);
            ct.ThrowIfCancellationRequested();
            File.Move(partial,destination,false);
            record=record with { Status="verified" };
            operations.Record(record);
            return record;
        }
        catch(Exception error)
        {
            SaveFailure(record,error);
            throw;
        }
    },ct);

    static void VerifySourceTree(string root,List<Payload> index,BackupOptions options,CancellationToken ct,ProgressGate gate)
    {
        var expected=index.ToDictionary(x=>x.Item.Relative,x=>x.Item,RelativePath.Comparer);
        foreach (var current in SafeFileSystem.Walk(root,ct,skip:key=>Exclude(root,key,options),includeDirectories:true))
        {
            // NTFS can publish delayed directory timestamps during enumeration. Validate directory membership
            // and exact names, while requiring the entire file metadata tuple for every actual payload.
            if (!expected.Remove(current.Relative,out var start) || start.Relative!=current.Relative ||
                start.Directory!=current.Directory || (!current.Directory && start!=current))
                throw new IOException("Files changed during the backup. Close other writers and retry.");
            gate.Report("source",index.Count-expected.Count,index.Count,current.Relative);
        }
        if (expected.Count>0) throw new IOException("A source item disappeared during the backup. Retry after edits finish.");
    }

    static void VerifyAll(string path,ArchiveBook archive,ProgressGate gate,CancellationToken ct)
    {
        using var reader=new PackReader(path,archive.Info.Key);
        int count=0;
        long done=0;
        foreach(var row in archive.Rows)
        {
            ct.ThrowIfCancellationRequested();
            if (row.Item.Directory) continue;
            reader.Transfer(row,null,ct,n=>gate.Report("verify",count,archive.Info.Files,row.Item.Relative,done+n));
            done+=row.Item.Bytes;
            gate.Report("verify",++count,archive.Info.Files,row.Item.Relative,done);
        }
        if (count!=archive.Info.Files || done!=archive.Info.Bytes) throw new InvalidDataException("Backup totals do not reconcile.");
        gate.Report("verify",count,count,bytes:done,force:true);
    }

    void SaveFailure(OperationRecord row,Exception error)
    {
        local.Log(row.Type,error);
        try { operations.Record(row with { Status=error is OperationCanceledException ? "cancelled" : "failed" }); }
        catch(Exception second) { local.Log("journal",second); }
    }

    OperationRecord Lookup(string key)
    {
        if (!Guid.TryParseExact(key,"N",out _) || operations.Operation(key) is not {Type:"full" or "incremental" or "external"} row ||
            !row.Location.EndsWith(Extension,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The backup is not registered.");
        return row;
    }

    static void RequireIdentity(OperationRecord row,ArchiveBook archive)
    {
        if (row.Type!="external" && (row.Key!=archive.Info.Key || row.Utc!=archive.Info.Utc ||
            (row.Type=="incremental")!=archive.Info.Options.Incremental ||
            Path.GetFileName(row.Location)!=row.Key+Extension))
            throw new InvalidDataException("The local receipt and archive identity do not match.");
    }

    public Task<BackupBrowser> BrowseAsync(string key,CancellationToken ct) => Task.Run(()=>
    {
        var row=Lookup(key);
        var book=ArchiveFormat.Read(row.Location,row.Detail,ct);
        RequireIdentity(row,book);
        return new BackupBrowser(book);
    },ct);

    public Task<OperationRecord> ImportAsync(string path,CancellationToken ct,IProgress<WorkProgress>? progress=null) => Task.Run(()=>
    {
        var input=SafeFileSystem.ExistingFile(path);
        if (!input.EndsWith(Extension,StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Choose an Atlas backup.");
        var record=new OperationRecord(Key(),0,Units.Now,"external",input,"verifying");
        operations.Record(record);
        try
        {
            var book=ArchiveFormat.Read(input,null,ct);
            VerifyAll(input,book,new(progress),ct);
            ct.ThrowIfCancellationRequested();
            record=record with { Bytes=book.Info.Bytes, Count=book.Info.Files, Detail=book.Info.Digest, Status="verified" };
            operations.Record(record);
            return record;
        }
        catch(Exception error)
        {
            SaveFailure(record,error);
            throw;
        }
    },ct);

    public Task<OperationRecord> VerifyAsync(string key,CancellationToken ct,IProgress<WorkProgress>? progress=null) => Task.Run(()=>
    {
        var row=Lookup(key);
        bool partial=false;
        try
        {
            string path=row.Location;
            if (!File.Exists(path) && row.Type!="external" && File.Exists(path+Partial))
            {
                path+=Partial;
                partial=true;
            }
            var book=ArchiveFormat.Read(path,row.Detail,ct);
            RequireIdentity(row,book);
            VerifyAll(path,book,new(progress),ct);
            ct.ThrowIfCancellationRequested();
            if (partial)
            {
                OutsideProjects(row.Location);
                File.Move(path,row.Location,false);
            }
            var verified=row with { Status="verified", Detail=book.Info.Digest, Count=book.Info.Files, Bytes=book.Info.Bytes };
            operations.Record(verified);
            return verified;
        }
        catch(OperationCanceledException) { throw; }
        catch(Exception error)
        {
            local.Log("verify",error);
            operations.Record(row with { Status="damaged" });
            throw;
        }
    },ct);
}
