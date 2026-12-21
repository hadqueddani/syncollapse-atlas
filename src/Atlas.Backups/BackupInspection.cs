using Atlas.Core;

namespace Atlas.Backups;

public sealed partial class BackupService
{
    // Comparison never extracts a tree. The stored receipt authenticates the manifest we indexed.
    // Every payload requested by a caller traverses PackReader and its existing content verification.
    public Task<BackupInspection> InspectAsync(string key,CancellationToken ct)=>Task.Run(()=>
    {
        var row=Lookup(key);
        var book=ArchiveFormat.Read(row.Location,row.Detail,ct);
        RequireIdentity(row,book);
        return new BackupInspection(row.Location,book,ct);
    },ct);
}

public sealed class BackupInspection
{
    readonly string main;
    readonly Dictionary<string,Payload> entries=new(StringComparer.Ordinal);
    internal BackupInspection(string path,ArchiveBook book,CancellationToken ct)
    {
        main=path;
        Info=book.Info;
        foreach(var row in book.Rows)
        {
            ct.ThrowIfCancellationRequested();
            if(!row.Item.Directory)entries.Add(row.Item.Relative,row);
        }
    }
    public ArchiveInfo Info {get;}
    public IEnumerable<BackupItem> Files(CancellationToken ct)
    {
        var own=Guid.ParseExact(Info.Key,"N");
        foreach(var (name,row) in entries)
        {
            ct.ThrowIfCancellationRequested();
            yield return new(name,row.Item.Bytes,row.Item.Utc,row.Hash,row.Owner!=own);
        }
    }
    public void Read(IEnumerable<string> keys,Func<string,Stream> open,CancellationToken ct)
    {
        using var reader=new PackReader(main,Info.Key);
        foreach(string key in keys)
        {
            ct.ThrowIfCancellationRequested();
            if(!entries.TryGetValue(key,out var row))throw new InvalidDataException("Not a backup member.");
            using var output=open(key);
            reader.Transfer(row,output,ct);
        }
    }
}
