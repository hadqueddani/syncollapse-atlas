using Atlas.Core;
using Atlas.Infrastructure;
using Atlas.Optimizer.Geometry;
using Microsoft.Data.Sqlite;

namespace Atlas.Optimizer;

public sealed partial class MediaStore
{
    static void AddGeometry(SqliteConnection db)
    {
        using var migrate = Command(db,"""
            BEGIN IMMEDIATE;
            CREATE TABLE IF NOT EXISTS mesh_jobs(
                id TEXT PRIMARY KEY, state INTEGER, priority INTEGER, created INTEGER, updated INTEGER, json TEXT NOT NULL);
            CREATE INDEX IF NOT EXISTS ix_mesh_queue ON mesh_jobs(state,priority DESC,created);
            CREATE INDEX IF NOT EXISTS ix_mesh_history ON mesh_jobs(updated DESC);
            CREATE TABLE IF NOT EXISTS mesh_profiles(name TEXT PRIMARY KEY COLLATE NOCASE, json TEXT NOT NULL);
            PRAGMA user_version=3;
            COMMIT;
            """);
        migrate.ExecuteNonQuery();
    }

    public MeshSettings ModelSettings()
    {
        using var db = Open();
        using var query = Command(db,"SELECT json FROM preferences WHERE id=2");
        if (query.ExecuteScalar() is string json)
            try
            {
                var settings = MediaJson.Read<MeshSettings>(json);
                settings.Validate();
                return settings;
            }
            catch (Exception ex) when (InvalidData(ex)) { }
        return new(new());
    }

    public void SaveModels(MeshSettings settings)
    {
        settings.Validate();
        Write("INSERT OR REPLACE INTO preferences VALUES(2,$p0)",MediaJson.Pack(settings));
    }

    public void SaveModelProfile(MeshProfile profile)
    {
        profile.Validate();
        Write("INSERT OR REPLACE INTO mesh_profiles VALUES($p0,$p1)",profile.Name,MediaJson.Pack(profile));
    }
    public void RemoveModelProfile(string name) => Write("DELETE FROM mesh_profiles WHERE name=$p0",name);

    public MeshProfile[] ModelProfiles()
    {
        using var db = Open();
        using var query = Command(db,"SELECT name,json FROM mesh_profiles ORDER BY name LIMIT 1000");
        using var reader = query.ExecuteReader();
        List<MeshProfile> result = [];
        while (reader.Read())
            try
            {
                var profile = MediaJson.Read<MeshProfile>(reader.GetString(1));
                profile.Validate();
                if (profile.Name != reader.GetString(0)) throw new MediaException("bad-data");
                result.Add(profile);
            }
            catch (Exception ex) when (InvalidData(ex)) { }
        return result.ToArray();
    }

    internal void SaveModels(IEnumerable<MeshJob> jobs)
    {
        lock (gate)
        {
            using var temporary = batchWriter == null ? Open() : null;
            var db = batchWriter ?? temporary!;
            using var tx = db.BeginTransaction();
            using var cmd = Command(db,"INSERT OR REPLACE INTO mesh_jobs VALUES($p0,$p1,$p2,$p3,$p4,$p5)","",0,0,0L,0L,"");
            cmd.Transaction = tx;
            cmd.Prepare();
            foreach (var job in jobs)
            {
                job.Validate();
                cmd.Parameters[0].Value = job.Id;
                cmd.Parameters[1].Value = (int)job.Status;
                cmd.Parameters[2].Value = job.Priority;
                cmd.Parameters[3].Value = job.Created;
                cmd.Parameters[4].Value = job.Updated;
                cmd.Parameters[5].Value = MediaJson.Pack(job);
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    internal void TrimModels(int keep)
        => Write("""
            DELETE FROM mesh_jobs WHERE id IN (
                SELECT id FROM mesh_jobs WHERE state >= $p0
                ORDER BY updated DESC,id LIMIT -1 OFFSET $p1)
            """,(int)MediaStatus.Complete,Math.Clamp(keep,20,10000));

    internal void RemoveModel(string id)
        => Write("DELETE FROM mesh_jobs WHERE id=$p0 AND state=$p1",id,(int)MediaStatus.Ready);

    public MeshJob[] ModelsPending() => Models("WHERE state=$p0 ORDER BY priority DESC,created,id",(int)MediaStatus.Ready);
    public MeshJob[] ModelsHistory(int limit=250,int offset=0) => Models("WHERE state>=$p0 ORDER BY updated DESC,id LIMIT $p1 OFFSET $p2",
        (int)MediaStatus.Complete, Math.Clamp(limit,1,10000), Math.Max(offset,0));
    internal MeshJob[] ModelsUnfinished() => Models("WHERE state IN ($p0,$p1)",(int)MediaStatus.Running,(int)MediaStatus.Publishing);
    internal MeshJob? Model(string id) => Models("WHERE id=$p0",id).SingleOrDefault();
    internal LocalState Local => state;

    public (int Pending,long Bytes,int Review) ModelTotals()
    {
        int count = 0, review = 0;
        long bytes = 0;
        foreach (var job in ReadModels("WHERE state=$p0",(int)MediaStatus.Ready))
        {
            count++;
            bytes += job.Source.Bytes;
            if (job.Source.Triangles >= 150000 || job.Source.Features.Warnings > 0) review++;
        }
        return (count,bytes,review);
    }

    MeshJob[] Models(string clause, params object[] args) => ReadModels(clause,args).ToArray();
    IEnumerable<MeshJob> ReadModels(string clause, params object[] args)
    {
        using var db = Open();
        using var cmd = Command(db,"SELECT id,state,json FROM mesh_jobs "+clause,args);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            MeshJob job;
            try
            {
                job = MediaJson.Read<MeshJob>(reader.GetString(2));
                job.Validate();
                if (job.Id != reader.GetString(0) || (int)job.Status != reader.GetInt32(1))
                    throw new MediaException("bad-data");
            }
            catch (Exception ex) when (InvalidData(ex)) { continue; }
            yield return job;
        }
    }
}
