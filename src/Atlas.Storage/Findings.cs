using Atlas.Core;
using Microsoft.Data.Sqlite;

namespace Atlas.Storage;

public sealed partial class AtlasDatabase
{
    public long LastCheck(long project, string topic)
    {
        using var db = Open();
        using var cmd = db.Command("SELECT utc FROM checks WHERE project=$p AND topic=$topic", ("$p",project), ("$topic",topic));
        return cmd.ExecuteScalar() as long? ?? 0;
    }

    public int SaveFindings(long project, string topic, long scan, IEnumerable<Finding> findings, CancellationToken ct)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        using var guard = db.Command("SELECT scanned FROM projects WHERE id=$p", ("$p", project));
        guard.Transaction = tx;
        if (guard.ExecuteScalar() as long? != scan) throw new InvalidOperationException("The index changed. Run checks again.");
        using var clear = db.Command("DELETE FROM findings WHERE project=$p AND topic=$t", ("$p", project), ("$t",topic));
        clear.Transaction = tx;
        clear.ExecuteNonQuery();
        using var write = db.Command("INSERT INTO findings VALUES($p,$t,$code,$path,$severity,$certainty,$detail,$size,$space)",
            ("$p", project), ("$t", topic), ("$code", ""), ("$path", ""), ("$severity", 0), ("$certainty", 0),
            ("$detail", ""), ("$size", 0L), ("$space", 0L));
        write.Transaction = tx;
        write.Prepare();
        var p = write.Parameters;
        int count = 0;
        foreach (var item in findings)
        {
            ct.ThrowIfCancellationRequested();
            p[2].Value = item.Code;
            p[3].Value = item.Path;
            p[4].Value = (int)item.Severity;
            p[5].Value = (int)item.Confidence;
            p[6].Value = item.Detail;
            p[7].Value = item.Bytes;
            p[8].Value = item.Recoverable;
            write.ExecuteNonQuery();
            count++;
        }
        using var stamp = db.Command("INSERT OR REPLACE INTO checks VALUES($p,$t,$utc,$scan)",
            ("$p",project), ("$t",topic), ("$utc", Units.Now), ("$scan", scan));
        stamp.Transaction = tx;
        stamp.ExecuteNonQuery();
        ct.ThrowIfCancellationRequested();
        tx.Commit();
        return count;
    }

    public Page<Finding> Findings(long project, string topic, Severity? severity = null, string search = "", int skip = 0,
        int limit = 250)
    {
        using var db = Open();
        const string clause = """
            FROM findings WHERE project=$p AND topic=$t AND ($severity<0 OR severity=$severity)
             AND ($search='' OR instr(lower(path),lower($search))>0 OR instr(lower(code),lower($search))>0)
            """;
        using var cmd = db.Command("SELECT count(*) " + clause, ("$p",project), ("$t",topic),
            ("$severity",severity == null ? -1 : (int)severity), ("$search",search));
        var total = (long)cmd.ExecuteScalar()!;
        cmd.CommandText = "SELECT code,path,severity,confidence,detail,bytes,recoverable " + clause +
            " ORDER BY severity DESC,bytes DESC,path LIMIT $n OFFSET $skip";
        cmd.Parameters.AddWithValue("$n", Math.Clamp(limit,1,1000));
        cmd.Parameters.AddWithValue("$skip", Math.Max(0,skip));
        using var r = cmd.ExecuteReader();
        var list = new List<Finding>();
        while (r.Read()) list.Add(new(r.GetString(0), r.GetString(1), (Severity)r.GetInt32(2), (Confidence)r.GetInt32(3),
            r.GetString(4), r.GetInt64(5), r.GetInt64(6)));
        return new(list, total, skip);
    }

    public IEnumerable<Finding> IndexIssues(long project, int rootLength, long large, long gitLimit,
        bool git, CancellationToken ct)
    {
        using var db = Open();
        using var registration = ct.Register(() => SQLitePCL.raw.sqlite3_interrupt(db.Handle));
        IEnumerable<(string Key,string Detail,long Size)> Query(string sql)
        {
            using var query = db.Command(sql, ("$p", project), ("$meta", (int)AssetKind.Metadata),
                ("$length", Math.Max(0, 240 - rootLength)), ("$large", large), ("$git", gitLimit));
            using var r = query.ExecuteReader();
            while (r.Read())
            {
                ct.ThrowIfCancellationRequested();
                yield return (r.GetString(0), r.GetString(1), r.GetInt64(2));
            }
        }
        foreach (var row in Query("SELECT path,code,0 FROM issues WHERE project=$p"))
            yield return new(row.Detail, row.Key, row.Detail=="link" ? Severity.Information : Severity.Warning, Confidence.Confirmed);
        foreach (var row in Query("SELECT path,issue,bytes FROM files WHERE project=$p AND issue IS NOT NULL"))
            yield return new(row.Detail, row.Key, row.Detail is "binary" or "unsupported" ? Severity.Information : Severity.Warning,
                Confidence.Confirmed, Bytes:row.Size);
        foreach (var row in Query("""
                SELECT path,'',bytes FROM files a WHERE project=$p AND path>='Assets/' AND path<'Assets0'
                AND kind!=$meta AND NOT EXISTS(SELECT 1 FROM files m WHERE m.project=a.project AND m.path=a.path||'.meta')
                UNION ALL
                SELECT path,'',bytes FROM folders d WHERE project=$p AND path>='Assets/' AND path<'Assets0'
                AND NOT EXISTS(SELECT 1 FROM files m WHERE m.project=d.project AND m.path=d.path||'.meta')
                """))
            if (AssetRules.ExpectsMeta(row.Key))
                yield return new("missingMeta", row.Key, Severity.Warning, Confidence.Inferred, Bytes:row.Size);
        foreach (var row in Query("""
                SELECT path,guid,bytes FROM files WHERE project=$p AND guid IN
                (SELECT guid FROM files WHERE project=$p AND guid IS NOT NULL GROUP BY guid HAVING COUNT(*)>1)
                """))
            yield return new("duplicateGuid", row.Key, Severity.Error, Confidence.Confirmed, row.Detail, row.Size);
        foreach (var row in Query("""
                SELECT r.path,r.guid,0 FROM refs r WHERE r.project=$p AND NOT EXISTS
                (SELECT 1 FROM files f WHERE f.project=r.project AND f.guid=r.guid)
                AND NOT EXISTS (SELECT 1 FROM editor_assets e WHERE e.project=r.project AND e.guid=r.guid)
                """))
            yield return new("unresolved", row.Key, Severity.Warning, Confidence.Uncertain, row.Detail);
        foreach (var row in Query("SELECT path,'',bytes FROM files WHERE project=$p AND length(path)>=$length"))
            yield return new("longPath", row.Key, Severity.Warning, Confidence.Inferred, (row.Key.Length+rootLength).ToString(), row.Size);
        foreach (var row in Query("SELECT path,'',bytes FROM files WHERE project=$p AND bytes>=$large AND origin=0"))
        {
            yield return new("large", row.Key, Severity.Warning, Confidence.Confirmed, Units.Size(large), row.Size);
        }
        if (git)
            foreach (var row in Query("SELECT path,'',bytes FROM files WHERE project=$p AND bytes>=$git AND origin=0"))
                yield return new("gitLimit", row.Key, Severity.Warning, Confidence.Confirmed, Units.Size(gitLimit), row.Size);
    }

    public IEnumerable<Finding> Opportunities(long project, long large, CancellationToken ct)
    {
        using var db = Open();
        using var registration = ct.Register(() => SQLitePCL.raw.sqlite3_interrupt(db.Handle));
        using (var folders = db.Command("""
            SELECT path,bytes,files FROM folders WHERE project=$p AND bytes>0 AND path IN ('Temp','Library','Logs','obj')
            """, ("$p",project)))
        using (var r = folders.ExecuteReader())
        {
            while (r.Read())
            {
                ct.ThrowIfCancellationRequested();
                long size = r.GetInt64(1);
                yield return new("cache", r.GetString(0), Severity.Information, Confidence.Inferred,
                    r.GetInt64(2).ToString("N0"), size, size);
            }
        }
        using var files = db.Command($"""
            SELECT {FileColumns} FROM files WHERE project=$p AND origin=0 AND
              (bytes>=$large OR bytes>=$medium AND kind IN ($tex,$audio,$video) OR ext IN ('.tmp','.bak','.temp') OR name LIKE '%~')
            """, ("$p",project), ("$large", large), ("$medium",8*Units.MiB),
            ("$tex", (int)AssetKind.Texture), ("$audio",(int)AssetKind.Audio), ("$video",(int)AssetKind.Video));
        using var reader = files.ExecuteReader();
        while (reader.Read())
        {
            ct.ThrowIfCancellationRequested();
            var row = ReadFile(reader);
            string code = row.Extension is ".tmp" or ".temp" or ".bak" || row.Path.EndsWith('~') ? "temporary" :
                row.Kind switch { AssetKind.Texture => "texture", AssetKind.Audio => "audio", AssetKind.Video => "video", _ => "large" };
            yield return new(code, row.Path, Severity.Information, Confidence.Inferred, code == "large" ? Units.Size(large) : "", row.Bytes);
        }
    }

    public IEnumerable<IndexEntry> HashCandidates(long project, CancellationToken ct, bool onlyMissing=false)
    {
        using var db = Open();
        using var registration = ct.Register(() => SQLitePCL.raw.sqlite3_interrupt(db.Handle));
        using var query = db.Command($"""
            SELECT {FileColumns} FROM files WHERE project=$p AND kind!=$meta AND origin=0 {(onlyMissing ? "AND hash IS NULL" : "")} AND bytes IN
             (SELECT bytes FROM files WHERE project=$p AND origin=0 AND bytes>0 AND kind!=$meta GROUP BY bytes HAVING COUNT(*)>1)
             ORDER BY bytes DESC,path
            """, ("$p",project), ("$meta",(int)AssetKind.Metadata));
        using var reader = query.ExecuteReader();
        while (reader.Read()) { ct.ThrowIfCancellationRequested(); yield return ReadFile(reader); }
    }

    public void StoreHashes(long project, IReadOnlyList<IndexEntry> hashed, CancellationToken ct)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        using var write = db.Command("UPDATE files SET hash=$hash WHERE project=$p AND path=$key AND modified=$utc AND bytes=$size",
            ("$hash", ""), ("$p", project), ("$key", ""), ("$utc", 0L), ("$size", 0L));
        write.Transaction = tx;
        write.Prepare();
        foreach (var file in hashed)
        {
            ct.ThrowIfCancellationRequested();
            write.Parameters[0].Value = (object?)file.Hash ?? DBNull.Value;
            write.Parameters[2].Value = file.Path;
            write.Parameters[3].Value = file.ModifiedUtc;
            write.Parameters[4].Value = file.Bytes;
            write.ExecuteNonQuery();
        }
        tx.Commit();
    }

    public IEnumerable<Finding> HashGroups(long project, CancellationToken ct)
    {
        using var db = Open();
        using var query = db.Command("""
            SELECT min(path),hash,bytes,count(*) FROM files WHERE project=$p AND hash IS NOT NULL AND origin=0
             GROUP BY hash,bytes HAVING count(*)>1 ORDER BY bytes*(count(*)-1) DESC
            """, ("$p", project));
        using var reader = query.ExecuteReader();
        while (reader.Read())
        {
            ct.ThrowIfCancellationRequested();
            var amount = reader.GetInt64(2);
            long extra = reader.GetInt64(3) - 1;
            yield return new("duplicate", reader.GetString(0), Severity.Information, Confidence.Confirmed,
                reader.GetString(1), amount, checked(extra * amount));
        }
    }
}
