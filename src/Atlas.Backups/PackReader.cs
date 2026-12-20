using Atlas.Core;
using Atlas.Infrastructure;

namespace Atlas.Backups;

/// <summary>Bounded handles. References can only be GUID filenames next to the selected snapshot.</summary>
internal sealed class PackReader(string main,string key) : IDisposable
{
    const int MaxHandles=6;
    readonly string folder=SafeFileSystem.Root(Path.GetDirectoryName(main)!);
    readonly Guid own=Guid.ParseExact(key,"N");
    readonly Dictionary<Guid,(FileStream Data,long End)> open=[];
    readonly Queue<Guid> order=new();
    readonly ContentPipe pipe=new();

    (FileStream Data,long End) Get(Guid id)
    {
        if (open.TryGetValue(id,out var pack)) return pack;
        while (open.Count>=MaxHandles)
        {
            var victim=order.Dequeue();
            open[victim].Data.Dispose();
            open.Remove(victim);
        }
        string path=id==own ? SafeFileSystem.ExistingFile(main) : SafeFileSystem.Child(folder,id.ToString("N")+".atlas");
        if (!File.Exists(path)) throw new InvalidDataException($"Missing required backup pack {id:N}.atlas.");
        var input=Streams.Read(path);
        try
        {
            var header=ArchiveFormat.Header(input);
            if (header.Id!=id) throw new InvalidDataException("Incorrect referenced backup pack.");
            order.Enqueue(id);
            return open[id]=(input,header.Start);
        }
        catch { input.Dispose(); throw; }
    }

    public void Transfer(Payload row,Stream? destination,CancellationToken ct,Action<long>? progress=null)
    {
        var (data,end)=Get(row.Owner);
        if (row.Offset<ArchiveFormat.HeaderBytes || row.Offset>end || row.Item.Bytes>end-row.Offset)
            throw new InvalidDataException("Backup entry exceeds the data region.");
        if (data.Position!=row.Offset) data.Position=row.Offset;
        var actual=pipe.Copy(data,row.Item.Bytes,destination,ct,progress);
        if (actual!=row.Hash) throw new InvalidDataException("File integrity check failed. Keep the source and earlier snapshots.");
    }

    public void Dispose()
    {
        foreach(var pack in open.Values) pack.Data.Dispose();
        pipe.Dispose();
    }
}

public sealed record BackupItem(string Path,long Size,long Modified,string Hash,bool Reused);

public sealed class BackupBrowser
{
    readonly ArchiveBook data;
    internal BackupBrowser(ArchiveBook book) { data=book; }
    public ArchiveInfo Info=>data.Info;

    public Page<BackupItem> Files(string search,int offset,int limit,CancellationToken ct)
    {
        var results=new List<BackupItem>();
        int count=0;
        offset=Math.Max(0,offset);
        limit=Math.Clamp(limit,1,500);
        var own=Guid.ParseExact(data.Info.Key,"N");
        foreach (var row in data.Rows)
        {
            ct.ThrowIfCancellationRequested();
            if (row.Item.Directory || !row.Item.Relative.Contains(search,StringComparison.OrdinalIgnoreCase)) continue;
            if (count++<offset || results.Count>=limit) continue;
            results.Add(new(row.Item.Relative,row.Item.Bytes,row.Item.Utc,row.Hash,row.Owner!=own));
        }
        return new(results,count,offset);
    }
}
