using System.Text.Json;
using Atlas.Core;
using Microsoft.Data.Sqlite;

namespace Atlas.Storage;

public sealed partial class AtlasDatabase
{
    public IndexSession BeginIndex(long project)
    {
        var db = Open();
        try { return new IndexSession(db, project); }
        catch { db.Dispose(); throw; }
    }
}

/// <summary>One writer. WAL readers keep seeing the previous committed index during a scan.</summary>
public sealed class IndexSession : IDisposable
{
    readonly SqliteConnection db;
    readonly SqliteTransaction transaction;
    readonly long project;
    readonly List<SqliteCommand> commands = [];
    readonly SqliteCommand seen, cached, file, links, clearLinks, issue, folder;
    bool complete;

    internal IndexSession(SqliteConnection db, long project)
    {
        this.db = db;
        this.project = project;
        // A single scan writer changes several indexes per file. Let SQLite keep the active
        // secondary-index pages in memory while readers remain at the normal 8 MiB setting.
        // The cache grows on demand and this dedicated connection is disposed at scan end.
        db.Execute("PRAGMA main.cache_size=-49152");
        transaction = db.BeginTransaction();
        Prepare("CREATE TEMP TABLE seen(path TEXT PRIMARY KEY) WITHOUT ROWID").ExecuteNonQuery();
        Prepare("DELETE FROM issues WHERE project=$p").ExecuteNonQuery();
        Prepare("DELETE FROM folders WHERE project=$p").ExecuteNonQuery();
        seen = Prepare("INSERT INTO seen VALUES($key)", "$key");
        cached = Prepare("""
            SELECT 1 FROM files WHERE project=$p AND path=$key AND bytes=$size AND modified=$mtime
             AND (issue IS NULL OR issue IN ('binary','unsupported','invalidMeta','referenceLimit'))
            """, "$key", "$size", "$mtime");
        file = Prepare("""
            INSERT INTO files(project,path,parent,name,ext,bytes,modified,kind,origin,guid,hash,issue)
            VALUES($p,$key,$parent,$name,$ext,$size,$mtime,$kind,$origin,$guid,$hash,$issue)
            ON CONFLICT(project,path) DO UPDATE SET bytes=excluded.bytes,modified=excluded.modified,kind=excluded.kind,
              origin=excluded.origin,guid=excluded.guid,hash=excluded.hash,issue=excluded.issue
            """, "$key", "$parent", "$name", "$ext", "$size", "$mtime", "$kind", "$origin", "$guid", "$hash", "$issue");
        clearLinks = Prepare("DELETE FROM refs WHERE project=$p AND path=$key", "$key");
        links = Prepare("INSERT OR IGNORE INTO refs VALUES($p,$key,$guid)", "$key", "$guid");
        issue = Prepare("INSERT INTO issues VALUES($p,$key,$code)", "$key", "$code");
        folder = Prepare("INSERT INTO folders VALUES($p,$key,$parent,$bytes,$count)", "$key", "$parent", "$bytes", "$count");
    }

    SqliteCommand Prepare(string sql, params string[] keys)
    {
        var cmd = db.Command(sql);
        cmd.Transaction = transaction;
        if (sql.Contains("$p", StringComparison.Ordinal)) cmd.Parameters.AddWithValue("$p", project);
        foreach (var key in keys) cmd.Parameters.AddWithValue(key, DBNull.Value);
        cmd.Prepare();
        commands.Add(cmd);
        return cmd;
    }

    public bool Visit(string key, long bytes, long modified, bool rebuild = false)
    {
        seen.Parameters[0].Value = key;
        seen.ExecuteNonQuery();
        if (rebuild) return false;
        cached.Parameters[1].Value = key;
        cached.Parameters[2].Value = bytes;
        cached.Parameters[3].Value = modified;
        return cached.ExecuteScalar() != null;
    }

    public void Put(IndexEntry row, IReadOnlyCollection<string> references)
    {
        var p = file.Parameters;
        p[1].Value = row.Path;
        p[2].Value = row.Folder;
        p[3].Value = row.Name;
        p[4].Value = row.Extension;
        p[5].Value = row.Bytes;
        p[6].Value = row.ModifiedUtc;
        p[7].Value = (int)row.Kind;
        p[8].Value = (int)row.Origin;
        p[9].Value = (object?)row.Guid ?? DBNull.Value;
        p[10].Value = (object?)row.Hash ?? DBNull.Value;
        p[11].Value = (object?)row.ReadIssue ?? DBNull.Value;
        file.ExecuteNonQuery();
        clearLinks.Parameters[1].Value = row.Path;
        clearLinks.ExecuteNonQuery();
        links.Parameters[1].Value = row.Path;
        foreach (var id in references)
        {
            links.Parameters[2].Value = id;
            links.ExecuteNonQuery();
        }
    }

    public void Problem(ScanIssue record)
    {
        issue.Parameters[1].Value = record.Path;
        issue.Parameters[2].Value = record.Code;
        issue.ExecuteNonQuery();
    }

    public void Folder(Slice item)
    {
        folder.Parameters[1].Value = item.Key;
        folder.Parameters[2].Value = RelativePath.Parent(item.Key);
        folder.Parameters[3].Value = item.Bytes;
        folder.Parameters[4].Value = item.Count;
        folder.ExecuteNonQuery();
    }

    public ScanSummary Publish(ScanSummary summary, long latestModification, CancellationToken ct)
    {
        if (summary.ProjectId != project || complete) throw new InvalidOperationException();
        ct.ThrowIfCancellationRequested();
        using var registration = ct.Register(() => SQLitePCL.raw.sqlite3_interrupt(db.Handle));
        try
        {
            Prepare("DELETE FROM files WHERE project=$p AND path NOT IN (SELECT path FROM seen)").ExecuteNonQuery();
            Prepare("DELETE FROM findings WHERE project=$p").ExecuteNonQuery();
            Prepare("DELETE FROM checks WHERE project=$p").ExecuteNonQuery();
            var errors = (long)Prepare("""
                SELECT (SELECT COUNT(*) FROM issues WHERE project=$p) +
                (SELECT COUNT(*) FROM files WHERE project=$p AND issue IS NOT NULL AND issue NOT IN ('binary','unsupported'))
                """).ExecuteScalar()!;
            var snapshot = Prepare("""
                INSERT INTO scans(project,utc,bytes,files,generated,reused,elapsed,issues,categories,folders)
                VALUES($p,$utc,$bytes,$files,$generated,$reused,$elapsed,$issues,$categories,$folders) RETURNING id
                """, "$utc","$bytes","$files","$generated","$reused","$elapsed","$issues","$categories","$folders");
            var p = snapshot.Parameters;
            p[1].Value = summary.Utc;
            p[2].Value = summary.Bytes;
            p[3].Value = summary.Count;
            p[4].Value = summary.Generated;
            p[5].Value = summary.Reused;
            p[6].Value = summary.ElapsedMs;
            p[7].Value = errors;
            p[8].Value = JsonSerializer.Serialize(summary.Categories);
            p[9].Value = JsonSerializer.Serialize(summary.Folders);
            var id = (long)snapshot.ExecuteScalar()!;
            var update = Prepare("""
                UPDATE projects SET bytes=$bytes,files=$count,scanned=$utc,modified=$modified WHERE id=$p
                """, "$bytes", "$count", "$utc", "$modified");
            update.Parameters[1].Value = summary.Bytes;
            update.Parameters[2].Value = summary.Count;
            update.Parameters[3].Value = summary.Utc;
            update.Parameters[4].Value = latestModification;
            update.ExecuteNonQuery();
            ct.ThrowIfCancellationRequested();
            transaction.Commit();
            complete = true;
            return summary with { Id = id, Issues = errors };
        }
        catch (SqliteException) when (ct.IsCancellationRequested) { throw new OperationCanceledException(ct); }
    }

    public void Dispose()
    {
        foreach (var cmd in commands) cmd.Dispose();
        transaction.Dispose();
        db.Dispose();
    }
}
