using System.Globalization;
using Microsoft.Data.Sqlite;
using Atlas.Core;
using Atlas.VersionControl;

namespace Atlas.Engineering;

public sealed record SnapshotPolicy(int Count=32,int MiB=512)
{
    public void Validate()=>Guard.Require(Count is >=1 and <=2000 && MiB is >=1 and <=32768,"budget");
}
public sealed record SnapshotInfo(long Id,long Project,VersionStamp Stamp,int AddedEntries)
{
    public VersionSource Source=>new(VersionOrigin.Snapshot,Id.ToString(CultureInfo.InvariantCulture));
    public int Reused=>Stamp.Count-AddedEntries;
}
public sealed record SnapshotSpace(int Count,long LogicalBytes,long UniqueEntries);

public sealed partial class EngineeringStore
{
    public SnapshotInfo[] Snapshots(long project,CancellationToken ct)
    {
        using var db=Open();
        using var read=db.Query("SELECT id,stamp,incremental FROM inspections WHERE project=$p ORDER BY utc DESC,id DESC",null,("$p",project));
        using var r=read.ExecuteReader();
        List<SnapshotInfo> history=[];
        while(r.Read())
        {
            ct.ThrowIfCancellationRequested();
            history.Add(new(r.GetInt64(0),project,Exchange.Read<VersionStamp>(r.GetString(1)),r.GetInt32(2)));
        }
        return [..history];
    }
    public SnapshotSpace SnapshotUsage(long project)
    {
        using var db=Open();
        return Usage(db,null,project);
    }
    // Account separately for the logical payload and index references, without claiming physical
    // SQLite space can be reclaimed immediately. A single version is counted once across snapshots.
    static SnapshotSpace Usage(SqliteConnection db,SqliteTransaction? tx,long project)
    {
        using var q=db.Query("""
            SELECT (SELECT count(*) FROM inspections WHERE project=$p),
                coalesce(sum(length(cast(path as blob))+length(hash)+ifnull(length(cast(extra as blob)),0)+32),0)
                +(SELECT coalesce(sum(length(cast(stamp as blob))+32),0) FROM inspections WHERE project=$p)
                +(SELECT count(*)*24 FROM members m JOIN inspections s ON s.id=m.snapshot WHERE s.project=$p),
                count(*) FROM versions WHERE project=$p
            """,tx,("$p",project));
        using var r=q.ExecuteReader();
        r.Read();
        return new(r.GetInt32(0),r.GetInt64(1),r.GetInt64(2));
    }

    internal SnapshotInfo SaveSnapshot(VersionTree tree,VersionStamp stamp,SnapshotPolicy policy,
        CancellationToken ct,IProgress<WorkProgress>? progress)
    {
        policy.Validate();
        Guard.Require(tree.Source.Kind==VersionOrigin.Project && tree.Files.Count>0,"unsafe");
        long p=tree.Project;
        using var db=Open();
        using var tx=db.BeginTransaction();
        using var create=db.Query("INSERT INTO inspections(id,project,utc,stamp,incremental) VALUES($i,$p,$t,$v,0) RETURNING id",tx,
            ("$i",NextId(db,tx,"inspections")),
            ("$p",p),("$t",stamp.Utc),("$v",Exchange.Pack(stamp)));
        long snapshot=(long)create.ExecuteScalar()!;
        using var find=db.Query("SELECT id FROM versions WHERE project=$p AND path=$key AND hash=$h",tx,
            ("$p",p),("$key",""),("$h",""));
        using var add=db.Query("INSERT INTO versions(project,path,hash,bytes,extra) VALUES($p,$key,$h,$b,$v) RETURNING id",tx,
            ("$p",p),("$key",""),("$h",""),("$b",0L),("$v",""));
        using var member=db.Query("INSERT INTO members(snapshot,version,modified) VALUES($s,$v,$u)",tx,
            ("$s",snapshot),("$v",0L),("$u",0L));
        find.Prepare();add.Prepare();member.Prepare();
        int inserted=0,n=0;
        var gate=new Atlas.Infrastructure.ProgressGate(progress);
        foreach(var file in tree.Files.Values)
        {
            ct.ThrowIfCancellationRequested();
            find.Parameters["$key"].Value=file.Path;
            find.Parameters["$h"].Value=file.Hash;
            if(find.ExecuteScalar() is not long variant)
            {
                add.Parameters["$key"].Value=file.Path;
                add.Parameters["$h"].Value=file.Hash;
                add.Parameters["$b"].Value=file.Bytes;
                add.Parameters["$v"].Value=file.Facts==null?DBNull.Value:Exchange.Pack(file.Facts);
                variant=(long)add.ExecuteScalar()!;
                inserted++;
            }
            member.Parameters["$v"].Value=variant;
            member.Parameters["$u"].Value=file.Modified;
            member.ExecuteNonQuery();
            gate.Report("snapshot",++n,tree.Files.Count,file.Path);
        }
        db.Execute("UPDATE inspections SET incremental=$n WHERE id=$i",tx,("$n",inserted),("$i",snapshot));
        var size=Usage(db,tx,p);
        Guard.Require(size.Count<=policy.Count && size.LogicalBytes<=policy.MiB*Units.MiB,"snapshotFull");
        ct.ThrowIfCancellationRequested();
        tx.Commit();
        return new(snapshot,p,stamp,inserted);
    }
    internal VersionTree ReadSnapshot(long project,string key,CancellationToken ct)
    {
        Guard.Require(long.TryParse(key,NumberStyles.None,CultureInfo.InvariantCulture,out var id),"invalid");
        using var db=Open();
        using var tx=db.BeginTransaction(deferred:true);
        using var header=db.Query("SELECT stamp FROM inspections WHERE id=$i AND project=$p",tx,("$i",id),("$p",project));
        var stamp=Exchange.Read<VersionStamp>(header.ExecuteScalar() as string??throw new EngineeringException("stale"));
        using var entries=db.Query("""
            SELECT v.path,v.bytes,m.modified,v.hash,v.extra FROM members m JOIN versions v ON v.id=m.version
            WHERE m.snapshot=$i AND v.project=$p
            """,tx,("$i",id),("$p",project));
        Dictionary<string,VersionFile> files=new(StringComparer.Ordinal);
        using var r=entries.ExecuteReader();
        long bytes=0;
        while(r.Read())
        {
            ct.ThrowIfCancellationRequested();
            string path=RelativePath.Validate(r.GetString(0));
            string hash=r.GetString(3);
            Guard.Hex(hash,64);
            long length=r.GetInt64(1);
            bytes=checked(bytes+length);
            Guard.Require(length>=0 && hash.Length==64 && files.TryAdd(path,new(path,length,r.GetInt64(2),hash,
                r.IsDBNull(4)?null:Exchange.Read<VersionFacts>(r.GetString(4)))),"verification");
        }
        Guard.Require(files.Count==stamp.Count && bytes==stamp.Bytes,"verification");
        return new(project,new(VersionOrigin.Snapshot,key),stamp,files,files.Count);
    }

    public Task RemoveSnapshotsAsync(long project,SnapshotInfo[] reviewed,bool confirmed,CancellationToken ct)=>Task.Run(()=>
    {
        Guard.Require(confirmed && reviewed.Length>0,"confirm");
        using var db=Open();
        using var tx=db.BeginTransaction();
        foreach(var item in reviewed)
        {
            ct.ThrowIfCancellationRequested();
            using var q=db.Query("DELETE FROM inspections WHERE project=$p AND id=$i AND stamp=$s",tx,
                ("$p",project),("$i",item.Id),("$s",Exchange.Pack(item.Stamp)));
            Guard.Require(item.Project==project && q.ExecuteNonQuery()==1,"stale");
        }
        db.Execute("DELETE FROM versions WHERE project=$p AND NOT EXISTS(SELECT 1 FROM members WHERE version=versions.id)",tx,("$p",project));
        ct.ThrowIfCancellationRequested();
        tx.Commit();
    },ct);
}

public sealed partial class ProjectVersions
{
    public Task<SnapshotInfo> CaptureAsync(Project project,string name,SnapshotPolicy limits,GitSession? git,
        CancellationToken ct,IProgress<WorkProgress>? progress=null,string? backup=null,VersionEvidence? evidence=null,
        DiffRunOptions? settings=null)=>Task.Run(async()=>
    {
        Guard.Text(name,150,true);limits.Validate();
        if(!string.IsNullOrEmpty(backup))
        {
            Guard.Require(Guid.TryParseExact(backup,"N",out _),"invalid");
            var verified=await backups.BrowseAsync(backup,ct);
            Guard.Require(verified.Info.ProjectName==project.Name,"projectMismatch");
        }
        var tree=await ReadAsync(project,new(),git,ct,progress,settings);
        var stamp=tree.Stamp with { Name=name.Trim(), Backup=backup??"",Evidence=evidence };
        ct.ThrowIfCancellationRequested();
        return store.SaveSnapshot(tree,stamp,limits,ct,progress);
    },ct);
}
