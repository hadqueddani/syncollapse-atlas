using Atlas.Core;
using Atlas.Infrastructure;
using Microsoft.Data.Sqlite;

namespace Atlas.Optimizer;

/// <summary>Dedicated journal. Index transactions in atlas.sqlite3 cannot stall the independent queue.</summary>
public sealed class MediaStore
{
    readonly string connection;
    readonly object gate=new();
    public string Path { get; }
    public MediaStore(LocalState state)
    {
        Path=SafeFileSystem.Child(state.Home,"optimizer.sqlite3");
        connection=new SqliteConnectionStringBuilder{DataSource=Path,Pooling=false,DefaultTimeout=8}.ToString();
        using var db=Open();
        using var version=Command(db,"PRAGMA user_version");
        long schema=(long)version.ExecuteScalar()!;
        if(schema>2)throw new MediaException("schema");
        if(schema==0)
        {
            using var ddl=Command(db,"""
                PRAGMA journal_mode=WAL;
                BEGIN IMMEDIATE;
                CREATE TABLE IF NOT EXISTS media(key TEXT PRIMARY KEY, size INTEGER, stamp INTEGER, side TEXT, json TEXT);
                CREATE TABLE IF NOT EXISTS jobs(id TEXT PRIMARY KEY, state INTEGER, created INTEGER, updated INTEGER,
                    input INTEGER, output INTEGER, json TEXT NOT NULL);
                CREATE INDEX IF NOT EXISTS ix_queue ON jobs(state,updated DESC);
                CREATE INDEX IF NOT EXISTS ix_history ON jobs(updated DESC);
                CREATE TABLE IF NOT EXISTS profiles(name TEXT PRIMARY KEY COLLATE NOCASE, json TEXT);
                CREATE TABLE IF NOT EXISTS preferences(id INTEGER PRIMARY KEY, json TEXT);
                PRAGMA user_version=1;
                COMMIT;
                """);
            ddl.ExecuteNonQuery();
        }
        if(schema<2)
        {
            using var migrate=Command(db,"""
                BEGIN IMMEDIATE;
                ALTER TABLE jobs ADD COLUMN batch TEXT;
                CREATE INDEX ix_batch ON jobs(batch);
                PRAGMA user_version=2;
                COMMIT;
                """);
            migrate.ExecuteNonQuery();
        }
    }
    SqliteConnection Open()
    {
        var db=new SqliteConnection(connection);
        try
        {
            db.Open();
            using var setup=Command(db,"PRAGMA trusted_schema=OFF; PRAGMA synchronous=FULL; PRAGMA cache_size=-4096;");
            setup.ExecuteNonQuery();
            return db;
        }
        catch { db.Dispose(); throw; }
    }
    static SqliteCommand Command(SqliteConnection db, string sql, params object[] args)
    {
        var cmd=db.CreateCommand();
        cmd.CommandText=sql;
        for(int i=0;i<args.Length;i++)cmd.Parameters.AddWithValue("$p"+i,args[i]);
        return cmd;
    }
    static string Key(string path)=>OperatingSystem.IsWindows()?path.ToUpperInvariant():path;
    public sealed class Reader : IDisposable
    {
        readonly SqliteConnection db;
        readonly SqliteCommand cmd;
        internal Reader(SqliteConnection sql)
        {
            db=sql;
            cmd=Command(db,"SELECT json FROM media WHERE key=$p0 AND size=$p1 AND stamp=$p2 AND side=$p3","",0L,0L,"");
            cmd.Prepare();
        }
        public MediaInput? Find(string path,long length,long stamp,LocationInfo where)
        {
            cmd.Parameters[0].Value=Key(path);
            cmd.Parameters[1].Value=length;
            cmd.Parameters[2].Value=stamp;
            cmd.Parameters[3].Value=where.MetaHash??"";
            if(cmd.ExecuteScalar() is not string json)return null;
            try
            {
                var value=MediaJson.Read<MediaInput>(json);
                if(value.Path==path && value.Unity==where && value.Size==length && value.Modified==stamp &&
                    value.Sha256?.Length==64 && value.Info!=null)return value;
            }
            catch(System.Text.Json.JsonException){ }
            return null;
        }
        public void Dispose(){cmd.Dispose(); db.Dispose();}
    }
    public Reader OpenReader()=>new(Open());
    public void Cache(IEnumerable<MediaInput> media)
    {
        lock(gate)
        {
            using var db=Open();
            using var tx=db.BeginTransaction();
            using var cmd=Command(db,"INSERT OR REPLACE INTO media VALUES($p0,$p1,$p2,$p3,$p4)","",0L,0L,"","");
            cmd.Transaction=tx;
            cmd.Prepare();
            foreach(var m in media)
            {
                cmd.Parameters[0].Value=Key(m.Path);
                cmd.Parameters[1].Value=m.Size;
                cmd.Parameters[2].Value=m.Modified;
                cmd.Parameters[3].Value=m.Unity.MetaHash??"";
                cmd.Parameters[4].Value=MediaJson.Pack(m);
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }
    public MediaSettings Settings(int fileLimitMiB=50)
    {
        using var db=Open();
        using var read=Command(db,"SELECT json FROM preferences WHERE id=1");
        if(read.ExecuteScalar() is string raw) return MediaJson.Read<MediaSettings>(raw).Validated();
        return new MediaSettings(FileLimitMiB:fileLimitMiB).Validated();
    }
    public void Save(MediaSettings settings)=>Write("INSERT OR REPLACE INTO preferences VALUES(1,$p0)",MediaJson.Pack(settings.Validated()));
    public void Save(Preset preset)
    {
        preset.Validate();
        if(Presets.BuiltIn.Any(x=>string.Equals(preset.Name,x.Name,StringComparison.OrdinalIgnoreCase)))throw new MediaException("reserved");
        Write("INSERT OR REPLACE INTO profiles VALUES($p0,$p1)",preset.Name,MediaJson.Pack(preset));
    }
    public void RemovePreset(string name)=>Write("DELETE FROM profiles WHERE name=$p0",name);
    public IReadOnlyList<Preset> Custom()
    {
        using var db=Open();
        using var cmd=Command(db,"SELECT json FROM profiles ORDER BY name");
        using var r=cmd.ExecuteReader();
        var list=new List<Preset>();
        while(r.Read())list.Add(MediaJson.Read<Preset>(r.GetString(0)).Validate());
        return list;
    }
    void Write(string sql, params object[] args)
    {
        lock(gate)
        {
            using var db=Open();
            using var cmd=Command(db,sql,args);
            cmd.ExecuteNonQuery();
        }
    }

    public void Save(MediaJob job)=>SaveJobs([job]);
    public void SaveJobs(IEnumerable<MediaJob> jobs)
    {
        lock(gate)
        {
            using var db=Open();
            using var tx=db.BeginTransaction();
            using var cmd=Command(db,"INSERT OR REPLACE INTO jobs VALUES($p0,$p1,$p2,$p3,$p4,$p5,$p6,$p7)","",0,0L,0L,0L,0L,"","");
            cmd.Transaction=tx;
            cmd.Prepare();
            foreach(var job in jobs)
            {
                if(!Guid.TryParseExact(job.Id,"N",out _))throw new MediaException("unsafe");
                cmd.Parameters[0].Value=job.Id;
                cmd.Parameters[1].Value=(int)job.Status;
                cmd.Parameters[2].Value=job.Created;
                cmd.Parameters[3].Value=job.Updated;
                cmd.Parameters[4].Value=job.Source.Size;
                cmd.Parameters[5].Value=job.Result?.Bytes??0;
                cmd.Parameters[6].Value=MediaJson.Pack(job);
                cmd.Parameters[7].Value=job.Batch??"";
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }
    public void RemovePending(IEnumerable<string> ids)
    {
        lock(gate)
        {
            using var db=Open();
            using var tx=db.BeginTransaction();
            using var cmd=Command(db,"DELETE FROM jobs WHERE id=$p0 AND state=$p1","",(int)MediaStatus.Ready);
            cmd.Transaction=tx;
            foreach(var id in ids){cmd.Parameters[0].Value=id;cmd.ExecuteNonQuery();}
            tx.Commit();
        }
    }
    public IReadOnlyList<MediaJob> GetBatch(string batch)=>Read("WHERE batch=$p0",batch);
    public MediaJob? Get(string id)=>Read("WHERE id=$p0",id).SingleOrDefault();
    public IReadOnlyList<MediaJob> Pending()=>Read("WHERE state=$p0 ORDER BY created",(int)MediaStatus.Ready);
    public IReadOnlyList<MediaJob> Unfinished()=>Read("WHERE state IN ($p0,$p1)",(int)MediaStatus.Running,(int)MediaStatus.Publishing);
    public IReadOnlyList<MediaJob> History(int limit=250,int offset=0)=>Read(
        "WHERE state>=$p0 ORDER BY updated DESC,id LIMIT $p1 OFFSET $p2",
        (int)MediaStatus.Complete,Math.Clamp(limit,1,10000),Math.Max(0,offset));
    List<MediaJob> Read(string clause, params object[] args)
    {
        using var db=Open();
        using var cmd=Command(db,"SELECT json FROM jobs "+clause,args);
        using var r=cmd.ExecuteReader();
        List<MediaJob> list=[];
        while(r.Read())list.Add(MediaJson.Read<MediaJob>(r.GetString(0)));
        return list;
    }
    public MediaStats Statistics()
    {
        using var db=Open();
        using var cmd=Command(db,"""
            SELECT COUNT(*) FILTER (WHERE state=$p0),
                COALESCE(SUM(input) FILTER (WHERE state=$p0),0),
                COALESCE(SUM(output) FILTER (WHERE state=$p0),0),
                COUNT(*) FILTER (WHERE state>$p0)
            FROM jobs
            """,(int)MediaStatus.Complete);
        using var r=cmd.ExecuteReader();
        r.Read(); return new(r.GetInt64(0),r.GetInt64(1),r.GetInt64(2),r.GetInt64(3));
    }
}
