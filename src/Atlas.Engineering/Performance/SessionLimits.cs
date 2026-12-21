using Atlas.Core;

namespace Atlas.Engineering;

public sealed record SessionLimits(int Sessions=50,int MiB=1024)
{
    public void Validate()=>Guard.Require(Sessions is >=1 and <=2000 && MiB is >=1 and <=65536,"budget");
}
public sealed record SessionSize(long Id,long Bytes,long Utc,string Digest);
public sealed partial class EngineeringStore
{
    public SessionSize[] AboveLimit(long project,SessionLimits limit,long keep,CancellationToken ct)
    {
        limit.Validate();
        using var db=Open();
        using var q=db.Query("""
            SELECT e.id,e.utc,e.digest,length(cast(e.header as blob))+
                (select coalesce(sum(length(cast(payload as blob))),0) from rows where capture=e.id)
            FROM evidence e WHERE e.project=$p AND e.family=$f
            ORDER BY (e.id=$keep) DESC,e.utc DESC,e.id DESC
            """,null,("$p",project),("$f",(int)EvidenceKind.Performance),("$keep",keep));
        using var r=q.ExecuteReader();
        List<SessionSize> extra=[];
        long total=0;int n=0;
        while(r.Read())
        {
            ct.ThrowIfCancellationRequested();
            long id=r.GetInt64(0),bytes=r.GetInt64(3);
            total+=bytes;
            if((++n>limit.Sessions || total>limit.MiB*Units.MiB) && id!=keep)
                extra.Add(new(id,bytes,r.GetInt64(1),r.GetString(2)));
        }
        return [..extra];
    }

    // Explicitly reviewed Atlas copies only. Never remove files in Library, assets, backups or reports.
    public void RemoveSessions(long project,SessionSize[] reviewed,CancellationToken ct)
    {
        using var db=Open();
        using var tx=db.BeginTransaction();
        foreach(var item in reviewed)
        {
            ct.ThrowIfCancellationRequested();
            using var q=db.Query("DELETE FROM evidence WHERE project=$p AND id=$id AND family=$f AND digest=$d",
                tx,("$p",project),("$id",item.Id),("$f",(int)EvidenceKind.Performance),("$d",item.Digest));
            Guard.Require(q.ExecuteNonQuery()==1,"stale");
        }
        ct.ThrowIfCancellationRequested();
        tx.Commit();
    }
}
