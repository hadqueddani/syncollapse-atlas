using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Atlas.Core;
using Atlas.Infrastructure;
using Microsoft.Data.Sqlite;

namespace Atlas.Engineering;

/// <summary>Evidence is append-only. The original Atlas catalog remains readable by 1.1.</summary>
public sealed partial class EngineeringStore
{
    readonly string connection;
    public string Database { get; }

    public EngineeringStore(LocalState state)
    {
        Database = SafeFileSystem.Child(state.Home, "engineering.sqlite3");
        connection = new SqliteConnectionStringBuilder
        {
            DataSource = Database, Pooling = false, ForeignKeys = true, DefaultTimeout = 5
        }.ToString();
        using var db = Open();
        var version = Convert.ToInt64(db.Query("PRAGMA user_version").ExecuteScalar());
        if (version > 5) throw new EngineeringException("newerStore");
        if (version == 5) return;
        db.Execute("PRAGMA journal_mode=WAL");
        using var tx = db.BeginTransaction();
        if (version < 1)
            db.Execute("""
                CREATE TABLE evidence(id INTEGER PRIMARY KEY, project INTEGER NOT NULL, family INTEGER NOT NULL, utc INTEGER NOT NULL,
                  header TEXT NOT NULL, amount INTEGER NOT NULL, issues INTEGER NOT NULL, digest TEXT NOT NULL, UNIQUE(project,digest));
                CREATE INDEX evidence_time ON evidence(project,family,utc DESC,id DESC);
                CREATE TABLE rows(capture INTEGER NOT NULL REFERENCES evidence(id) ON DELETE CASCADE,
                  n INTEGER NOT NULL, kind TEXT NOT NULL, payload TEXT NOT NULL, PRIMARY KEY(capture,n)) WITHOUT ROWID;
                CREATE TABLE preferences(project INTEGER NOT NULL, key TEXT NOT NULL, value TEXT NOT NULL,
                  PRIMARY KEY(project,key)) WITHOUT ROWID;
                """, tx);
        db.Execute("""
            CREATE INDEX IF NOT EXISTS row_types ON rows(capture,kind,n);
            CREATE TABLE IF NOT EXISTS metadata(project INTEGER NOT NULL, path TEXT NOT NULL, stamp TEXT NOT NULL,
              payload TEXT NOT NULL, PRIMARY KEY(project,path)) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS actions(id TEXT PRIMARY KEY, project INTEGER NOT NULL, utc INTEGER NOT NULL,
              state TEXT NOT NULL, payload TEXT NOT NULL);
            CREATE INDEX IF NOT EXISTS action_time ON actions(project,utc DESC);
            CREATE TABLE IF NOT EXISTS derived(project INTEGER NOT NULL,kind TEXT NOT NULL,path TEXT NOT NULL,
              stamp TEXT NOT NULL,utc INTEGER NOT NULL,payload TEXT NOT NULL,PRIMARY KEY(project,kind,path)) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS inspections(id INTEGER PRIMARY KEY,project INTEGER NOT NULL,utc INTEGER NOT NULL,
              stamp TEXT NOT NULL,incremental INTEGER NOT NULL);
            CREATE INDEX IF NOT EXISTS inspection_time ON inspections(project,utc DESC,id DESC);
            CREATE TABLE IF NOT EXISTS versions(id INTEGER PRIMARY KEY,project INTEGER NOT NULL,path TEXT NOT NULL,
              hash TEXT NOT NULL,bytes INTEGER NOT NULL,extra TEXT,UNIQUE(project,path,hash));
            CREATE TABLE IF NOT EXISTS members(snapshot INTEGER NOT NULL REFERENCES inspections(id) ON DELETE CASCADE,
              version INTEGER NOT NULL REFERENCES versions(id),modified INTEGER NOT NULL,PRIMARY KEY(snapshot,version)) WITHOUT ROWID;
            CREATE INDEX IF NOT EXISTS version_use ON members(version);
            CREATE TABLE IF NOT EXISTS identifiers(family TEXT PRIMARY KEY,latest INTEGER NOT NULL) WITHOUT ROWID;
            INSERT OR IGNORE INTO identifiers SELECT 'evidence',ifnull(max(id),0) FROM evidence;
            INSERT OR IGNORE INTO identifiers SELECT 'inspections',ifnull(max(id),0) FROM inspections;
            CREATE TABLE IF NOT EXISTS automation(project INTEGER NOT NULL,initial INTEGER NOT NULL,policy TEXT NOT NULL,
              PRIMARY KEY(project)) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS rules(project INTEGER NOT NULL,key TEXT NOT NULL,payload TEXT NOT NULL,
              last INTEGER NOT NULL DEFAULT 0,due INTEGER NOT NULL DEFAULT 0,PRIMARY KEY(project,key)) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS runs(key TEXT NOT NULL PRIMARY KEY,project INTEGER NOT NULL,rule TEXT NOT NULL,
              name TEXT NOT NULL,event INTEGER NOT NULL,utc INTEGER NOT NULL,state INTEGER NOT NULL,
              elapsed INTEGER NOT NULL,reason TEXT NOT NULL,count INTEGER NOT NULL,cost INTEGER NOT NULL,payload TEXT NOT NULL);
            CREATE INDEX IF NOT EXISTS run_time ON runs(project,utc DESC);
            CREATE TABLE IF NOT EXISTS requests(project INTEGER NOT NULL,key TEXT NOT NULL,utc INTEGER NOT NULL,
              path TEXT NOT NULL,kind INTEGER NOT NULL,payload TEXT NOT NULL,PRIMARY KEY(project,key)) WITHOUT ROWID;
            CREATE INDEX IF NOT EXISTS request_time ON requests(project,utc DESC);
            CREATE UNIQUE INDEX IF NOT EXISTS unique_request ON requests(project,path,kind);
            PRAGMA user_version=5;
            """, tx);
        tx.Commit();
    }

    // SQLite INTEGER PRIMARY KEY can reuse the greatest deleted id. Links in snapshots
    // and action records must stay unambiguous after the user prunes local history.
    static long NextId(SqliteConnection db,SqliteTransaction tx,string family)
    {
        using var counter=db.Query("UPDATE identifiers SET latest=latest+1 WHERE family=$f RETURNING latest",tx,("$f",family));
        return (long)counter.ExecuteScalar()!;
    }

    internal SqliteConnection Open()
    {
        var db = new SqliteConnection(connection);
        try
        {
            db.Open();
            db.Execute("PRAGMA trusted_schema=OFF; PRAGMA synchronous=FULL; PRAGMA cache_size=-8192;");
            return db;
        }
        catch { db.Dispose(); throw; }
    }

    public T Preference<T>(long project, string key, T fallback)
    {
        using var db = Open();
        using var query = db.Query("SELECT value FROM preferences WHERE project=$p AND key=$k", null, ("$p",project),("$k",key));
        if (query.ExecuteScalar() is not string raw) return fallback;
        try { return Exchange.Read<T>(raw); }
        catch (Exception ex) when (ex is JsonException or EngineeringException) { return fallback; }
    }

    public void SavePreference<T>(long project, string key, T value)
    {
        using var db = Open();
        db.Execute("INSERT INTO preferences VALUES($p,$k,$v) ON CONFLICT(project,key) DO UPDATE SET value=excluded.value",
            null, ("$p",project),("$k",key),("$v",Exchange.Pack(value)));
    }

    public IReadOnlyList<Capture> History(long project, EvidenceKind family, int limit = 2000, int offset = 0)
    {
        using var db = Open();
        using var q = db.Query("""
            SELECT id,header,amount,issues,digest FROM evidence WHERE project=$p AND family=$f
            ORDER BY utc DESC,id DESC LIMIT $l OFFSET $o
            """, null, ("$p",project), ("$f",(int)family), ("$l",Math.Clamp(limit,1,10000)), ("$o",Math.Max(offset,0)));
        using var r = q.ExecuteReader();
        List<Capture> results = [];
        while (r.Read()) results.Add(new(r.GetInt64(0),project,Exchange.Read<CaptureHeader>(r.GetString(1)),
            r.GetInt32(2),r.GetInt32(3),r.GetString(4)));
        return results;
    }

    internal IEnumerable<string> Rows(Capture capture,CancellationToken ct) => Tagged(capture,ct).Select(x=>x.Payload);

    internal IEnumerable<(string Kind,string Payload)> Tagged(Capture capture, CancellationToken ct, string? type = null)
    {
        using var db = Open();
        using var command = db.Query("""
            SELECT kind,payload FROM rows WHERE capture=$id AND EXISTS
            (SELECT 1 FROM evidence WHERE id=$id AND project=$p AND digest=$d)
            """ + (type == null ? "" : " AND kind=$kind") + " ORDER BY n", null,
            ("$id",capture.Id), ("$p",capture.Project), ("$d",capture.Digest));
        if (type != null) command.Parameters.AddWithValue("$kind", type);
        using var r = command.ExecuteReader();
        while (r.Read()) { ct.ThrowIfCancellationRequested(); yield return (r.GetString(0),r.GetString(1)); }
    }

    internal sealed class Writer : IDisposable
    {
        readonly long project;
        readonly SqliteConnection db;
        readonly SqliteTransaction tx;
        readonly SqliteCommand append;
        readonly IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        readonly long id;
        int count;
        public int Count => count;
        public Writer(EngineeringStore store, long project)
        {
            this.project = project;
            db = store.Open();
            try
            {
                tx = db.BeginTransaction();
                using var create = db.Query("""
                    INSERT INTO evidence(id,project,family,utc,header,amount,issues,digest)
                    VALUES($i,$p,0,0,'',0,0,'pending') RETURNING id
                    """,tx,("$p",project),("$i",NextId(db,tx,"evidence")));
                id = (long)create.ExecuteScalar()!;
                append = db.Query("INSERT INTO rows VALUES($id,$n,$k,$v)",tx,("$id",id),("$n",0),("$k",""),("$v",""));
                append.Prepare();
            }
            catch { hash.Dispose(); db.Dispose(); throw; }
        }

        public void Add(string kind, string raw)
        {
            if (++count > 4_000_000) throw new EngineeringException("largeReport");
            append.Parameters["$n"].Value = count;
            append.Parameters["$k"].Value = kind;
            append.Parameters["$v"].Value = raw;
            append.ExecuteNonQuery();
            hash.AppendData(Encoding.UTF8.GetBytes(raw));
        }

        public Capture Publish(CaptureHeader header, int issues, CancellationToken ct, string? folder=null)
        {
            header.Check();
            Guard.Require(issues is >= 0 and <= 4_000_000);
            string json = Exchange.Pack(header);
            hash.AppendData(Encoding.UTF8.GetBytes(json + "|" + issues));
            string digest = Convert.ToHexStringLower(hash.GetHashAndReset());
            ct.ThrowIfCancellationRequested();
            using var find = db.Query("SELECT id FROM evidence WHERE digest=$d AND project=$p",tx,("$p",project),("$d",digest));
            if (find.ExecuteScalar() is long same) return new(same,project,header,count,issues,digest);
            db.Execute("UPDATE evidence SET family=$f,utc=$u,header=$h,amount=$n,issues=$i,digest=$d WHERE id=$id",tx,
                ("$f",(int)header.Family),("$u",header.Utc),("$h",json),("$n",count),("$i",issues),("$d",digest),("$id",id));
            // Keep user-selected folders out of the capture and of every export.
            if (folder!=null)
                db.Execute("INSERT INTO preferences VALUES($p,$k,$v)",tx,("$p",project),("$k","output."+digest),("$v",Exchange.Pack(folder)));
            ct.ThrowIfCancellationRequested();
            tx.Commit();
            return new(id,project,header,count,issues,digest);
        }

        public void Dispose()
        {
            append.Dispose(); tx.Dispose(); db.Dispose(); hash.Dispose();
        }
    }
}

internal static class EngineeringSql
{
    internal static SqliteCommand Query(this SqliteConnection db, string text, SqliteTransaction? tx = null,
        params (string Name,object Value)[] args)
    {
        var q = db.CreateCommand();
        q.Transaction = tx;
        q.CommandText = text;
        foreach (var (name,value) in args) q.Parameters.AddWithValue(name,value);
        return q;
    }
    internal static void Execute(this SqliteConnection db, string text, SqliteTransaction? tx = null,
        params (string Name,object Value)[] args)
    {
        using var q = db.Query(text, tx, args);
        q.ExecuteNonQuery();
    }
}
