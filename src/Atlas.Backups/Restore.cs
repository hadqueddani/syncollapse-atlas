using Atlas.Core;
using Atlas.Infrastructure;

namespace Atlas.Backups;

public sealed partial class BackupService
{
    /// <summary>Restore into a separate new sibling and publish only after rereading the destination.</summary>
    public Task<OperationRecord> RestoreAsync(string key,string parent,string name,string? item,bool approved,
        CancellationToken ct,IProgress<WorkProgress>? progress=null) => Task.Run(()=>
    {
        if (!approved) throw new InvalidOperationException("Review and approve the restoration first.");
        var backup=Lookup(key);
        if (backup.Status!="verified" || backup.Detail.Length!=64)
            throw new InvalidOperationException("Verify the selected backup before restoring it.");
        string directory=SafeFileSystem.Root(parent);
        string final=SafeFileSystem.NewDirectory(directory,name);
        string id=Key();
        string temporary=SafeFileSystem.NewDirectory(directory,"Atlas-Restore-"+id+Partial);
        // A new sibling beside a pack is safe. Prohibit overlap with catalogued projects and local state.
        _=SafeFileSystem.ExistingFile(backup.Location);
        OutsideProjects(final);
        OutsideProjects(temporary);
        var record=new OperationRecord(id,backup.Project,Units.Now,item==null?"restore":"restore-file",final,"restoring",Detail:key);
        operations.Record(record);
        var gate=new ProgressGate(progress);
        try
        {
            var book=ArchiveFormat.Read(backup.Location,backup.Detail,ct);
            RequireIdentity(backup,book);
            var rows=book.Rows;
            if (item!=null)
            {
                if (RelativePath.Validate(item)!=item) throw new InvalidDataException("Invalid file selection.");
                var target=rows.SingleOrDefault(x=>!x.Item.Directory && x.Item.Relative==item)
                    ?? throw new InvalidDataException("The selected file is not present.");
                rows=[target];
            }
            int count=0;
            long done=0;
            int total=item==null ? book.Info.Files : 1;
            ct.ThrowIfCancellationRequested();
            if (item==null)
            {
                Directory.CreateDirectory(temporary);
                _=SafeFileSystem.Root(temporary);
            }
            using var reader=new PackReader(backup.Location,book.Info.Key);
            using var pipe=new ContentPipe();
            foreach (var row in rows)
            {
                ct.ThrowIfCancellationRequested();
                var entry=row.Item;
                var path=item==null ? SafeFileSystem.Child(temporary,entry.Relative) : temporary;
                if (entry.Directory)
                {
                    SafeFileSystem.RequireVacant(path);
                    Directory.CreateDirectory(path);
                    continue;
                }
                using(var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,FileOptions.SequentialScan))
                {
                    reader.Transfer(row,output,ct,n=>gate.Report("restore",count,total,entry.Relative,done+n));
                    output.Flush(true);
                }
                var validated=SafeFileSystem.ExistingFile(path);
                using (var restored=Streams.Read(validated))
                {
                    if (restored.Length!=entry.Bytes || pipe.Copy(restored,restored.Length,null,ct)!=row.Hash)
                        throw new InvalidDataException("The restored file failed verification.");
                }
                File.SetLastWriteTimeUtc(validated,new DateTime(entry.Utc,DateTimeKind.Utc));
                done=checked(done+entry.Bytes);
                gate.Report("restore",++count,total,entry.Relative,done);
            }
            if (item==null)
            {
                // Child writes change directory modification times. Set times from the leaves towards the root.
                for (int i=rows.Count-1;i>=0;i--)
                {
                    ct.ThrowIfCancellationRequested();
                    var dir=rows[i].Item;
                    if (dir.Directory)
                        Directory.SetLastWriteTimeUtc(SafeFileSystem.Child(temporary,dir.Relative),new DateTime(dir.Utc,DateTimeKind.Utc));
                }
            }
            ct.ThrowIfCancellationRequested();
            if (count!=total) throw new InvalidDataException("Not all files were restored.");
            _=SafeFileSystem.NewDirectory(directory,name);
            if (item==null) Directory.Move(temporary,final);
            else File.Move(temporary,final,false);
            record=record with { Bytes=done,Count=count,Status="restored" };
            operations.Record(record);
            gate.Report("restored",count,total,bytes:done,force:true);
            return record;
        }
        catch (Exception error)
        {
            SaveFailure(record,error);
            throw;
        }
    },ct);
}
