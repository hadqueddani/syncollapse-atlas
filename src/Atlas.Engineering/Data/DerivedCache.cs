using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Atlas.Core;

namespace Atlas.Engineering;

/// <summary>Disposable, content-independent hints. Never an authority for file mutations or restoration.
/// Flush in short transactions. Failed or cancelled passes leave only reusable complete entries.</summary>
internal sealed class DerivedCache : IDisposable
{
    readonly SqliteConnection db;
    readonly SqliteCommand read;
    readonly List<(string Path,string Stamp,string Payload)> batch=[];
    readonly long project;
    readonly string kind;
    readonly bool force;
    long pending,used;
    readonly long maxBytes,cutoff;
    bool writing;
    readonly string pendingKey;

    public int Reused {get;private set;}

    public static string Fingerprint<T>(T value)=>Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Exchange.Pack(value))));
    public DerivedCache(EngineeringStore store,long project,string kind,bool force=false)
    {
        this.project=project;
        this.kind=kind;
        var policy=store.LoadStorage();
        this.force=force || policy.CacheMiB==0;
        maxBytes=policy.CacheMiB*Units.MiB;
        cutoff=DateTime.UtcNow.AddDays(-policy.CacheDays).Ticks;
        pendingKey="derived-pending."+kind;
        db=store.Open();
        read=db.Query("SELECT payload FROM derived WHERE project=$p AND kind=$k AND path=$f AND stamp=$s AND utc>=$u",
            null,("$p",project),("$k",kind),("$f",""),("$s",""),("$u",cutoff));
        read.Prepare();
    }

    public bool Get<T>(string path,string stamp,out T value,Func<T,bool>? current=null)
    {
        value=default!;
        if(force)return false;
        read.Parameters["$f"].Value=path;
        read.Parameters["$s"].Value=stamp;
        if(read.ExecuteScalar() is not string payload)return false;
        try {value=Exchange.Read<T>(payload);if(current!=null && !current(value))return false;Reused++;return true;}
        catch(Exception e) when(e is JsonException or EngineeringException){return false;}
    }

    public void Put<T>(string path,string stamp,T value)
    {
        if(used>=maxBytes)return;
        var payload=Exchange.Pack(value);
        long cost=Encoding.UTF8.GetByteCount(payload)+Encoding.UTF8.GetByteCount(path)+stamp.Length;
        if(cost>2*Units.MiB || used+cost>maxBytes)return;
        batch.Add((path,stamp,payload));
        used+=cost;
        pending+=cost;
        if(batch.Count>=512 || pending>=2*Units.MiB)Flush();
    }

    void Flush()
    {
        if(batch.Count==0)return;
        // An interrupted pass can leave at most one pass of new entries. Before the next
        // write, enforce the limit left pending by its transaction. Survives a process exit.
        if(!writing)
        {
            using var dirty=db.Query("SELECT 1 FROM preferences WHERE project=$p AND key=$k",null,
                ("$p",project),("$k",pendingKey));
            if(dirty.ExecuteScalar()!=null)Trim();
        }
        using var tx=db.BeginTransaction();
        if(!writing)db.Execute("INSERT OR IGNORE INTO preferences VALUES($p,$k,'true')",tx,("$p",project),("$k",pendingKey));
        using var q=db.Query("""
            INSERT INTO derived VALUES($p,$k,$f,$s,$u,$v)
            ON CONFLICT(project,kind,path) DO UPDATE SET stamp=excluded.stamp,utc=excluded.utc,payload=excluded.payload
            """,tx,("$p",project),("$k",kind),("$f",""),("$s",""),("$u",Units.Now),("$v",""));
        q.Prepare();
        foreach(var row in batch)
        {
            q.Parameters["$f"].Value=row.Path;
            q.Parameters["$s"].Value=row.Stamp;
            q.Parameters["$v"].Value=row.Payload;
            q.ExecuteNonQuery();
        }
        tx.Commit();
        writing=true;
        pending=0;
        batch.Clear();
    }

    public void Complete()
    {
        Flush();
        Trim();
        if(writing)db.Execute("DELETE FROM preferences WHERE project=$p AND key=$k",null,("$p",project),("$k",pendingKey));
        writing=false;
    }

    void Trim()
    {
        if(maxBytes==0)
        {
            db.Execute("DELETE FROM derived WHERE project=$p AND kind=$k",null,("$p",project),("$k",kind));
            return;
        }
        // Skip the window sort entirely when all current rows fit.
        using(var fit=db.Query("""
            SELECT min(utc)>=$u AND sum(length(cast(payload as blob))+length(cast(path as blob))+length(stamp))<=$b
            FROM derived WHERE project=$p AND kind=$k
            """,null,("$p",project),("$k",kind),("$b",maxBytes),("$u",cutoff)))
            if(fit.ExecuteScalar() is 1L)return;
        db.Execute("""
            DELETE FROM derived WHERE project=$p AND kind=$k AND path IN (
              SELECT path FROM (
                SELECT path,utc,sum(length(cast(payload as blob))+length(cast(path as blob))+length(stamp))
                  OVER (ORDER BY utc DESC,path) AS total
                FROM derived WHERE project=$p AND kind=$k
              ) WHERE total>$b OR utc<$u
            )
            """,null,("$p",project),("$k",kind),("$b",maxBytes),("$u",cutoff));
    }
    public void Dispose(){read.Dispose();db.Dispose();}
}
