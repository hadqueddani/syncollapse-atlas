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
    readonly long maxBytes;

    public int Reused {get;private set;}

    public static string Fingerprint<T>(T value)=>Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Exchange.Pack(value))));
    public DerivedCache(EngineeringStore store,long project,string kind,bool force=false,int maxMiB=128)
    {
        this.project=project;
        this.kind=kind;
        this.force=force;
        maxBytes=Math.Clamp(maxMiB,1,2048)*Units.MiB;
        db=store.Open();
        read=db.Query("SELECT payload FROM derived WHERE project=$p AND kind=$k AND path=$f AND stamp=$s",
            null,("$p",project),("$k",kind),("$f",""),("$s",""));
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
        if(cost>2*Units.MiB)return;
        batch.Add((path,stamp,payload));
        used+=cost;
        pending+=cost;
        if(batch.Count>=512 || pending>=2*Units.MiB)Flush();
    }

    void Flush()
    {
        if(batch.Count==0)return;
        using var tx=db.BeginTransaction();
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
        pending=0;
        batch.Clear();
    }

    public void Complete()
    {
        Flush();
        // Keep at most maxBytes per project and domain. Rows older than 90 days also expire.
        db.Execute("""
            DELETE FROM derived WHERE project=$p AND kind=$k AND path IN (
              SELECT path FROM (
                SELECT path,utc,sum(length(cast(payload as blob))+length(cast(path as blob))+length(stamp))
                  OVER (ORDER BY utc DESC,path) AS total
                FROM derived WHERE project=$p AND kind=$k
              ) WHERE total>$b OR utc<$u
            )
            """,null,("$p",project),("$k",kind),("$b",maxBytes),("$u",DateTime.UtcNow.AddDays(-90).Ticks));
    }
    public void Dispose(){read.Dispose();db.Dispose();}
}
