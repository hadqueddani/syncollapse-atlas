using System.Text.Json;
using Atlas.Core;
using Atlas.Infrastructure;
using Microsoft.Data.Sqlite;

namespace Atlas.Storage;

public sealed partial class AtlasDatabase
{
    public ExportSummary ImportSnapshot(long project, IEnumerable<EditorMessage> data, CancellationToken ct,
        IProgress<WorkProgress>? progress = null)
    {
        var active = Get(project) ?? throw new InvalidOperationException("Project not registered.");
        var gate = new ProgressGate(progress);
        using var db = Open();
        using var tx = db.BeginTransaction();
        using var clear = db.Command("DELETE FROM exports WHERE project=$p", ("$p", project));
        clear.Transaction = tx;
        clear.ExecuteNonQuery();
        using var asset = db.Command("INSERT INTO editor_assets VALUES($p,$path,$guid,$type,$import,$detail)",
            ("$p",project),("$path",""),("$guid",""),("$type",""),("$import",""),("$detail",""));
        using var link = db.Command("INSERT INTO editor_links VALUES($p,$path,$target)",("$p",project),("$path",""),("$target",""));
        asset.Transaction = link.Transaction = tx;
        asset.Prepare(); link.Prepare();
        ExportHeader? header = null;
        ExportEnd? footer = null;
        int count = 0, edges = 0;
        foreach (var line in data)
        {
            ct.ThrowIfCancellationRequested();
            if (footer != null) throw new InvalidDataException("Trailing records in snapshot.");
            switch (line)
            {
                case ExportHeader h when header == null && active.Root == h.Root && active.Info.Version == h.Editor:
                    header = h;
                    using (var add = db.Command("INSERT INTO exports VALUES($p,$utc,$editor,$pipeline,$packages,'')",
                        ("$p",project),("$utc",h.Utc),("$editor",h.Editor),("$pipeline",h.Pipeline),("$packages",JsonSerializer.Serialize(h.Packages))))
                    {
                        add.Transaction = tx;
                        add.ExecuteNonQuery();
                    }
                    break;
                case EditorAsset row when header != null:
                    asset.Parameters[1].Value = row.Path;
                    asset.Parameters[2].Value = row.Guid;
                    asset.Parameters[3].Value = row.Type;
                    asset.Parameters[4].Value = row.Importer;
                    asset.Parameters[5].Value = row.Detail;
                    asset.ExecuteNonQuery();
                    link.Parameters[1].Value = row.Path;
                    foreach (var target in row.Dependencies)
                    {
                        ct.ThrowIfCancellationRequested();
                        link.Parameters[2].Value = target;
                        link.ExecuteNonQuery();
                        edges++;
                    }
                    gate.Report("import",++count,item:row.Path);
                    break;
                case ExportEnd end when header != null && end.Count == count: footer = end; break;
                default: throw new InvalidDataException("Unexpected snapshot record.");
            }
        }
        if (header == null || footer == null) throw new InvalidDataException("Truncated snapshot.");
        var summary = new ExportSummary(header.Utc,header.Editor,header.Pipeline,header.Packages.ToArray(),
            header.Diagnostics.ToArray(),count,edges,header.Importing,footer.Failed);
        using var update = db.Command("UPDATE exports SET diagnostics=$report WHERE project=$p",
            ("$report",JsonSerializer.Serialize(summary)),("$p",project));
        update.Transaction = tx;
        update.ExecuteNonQuery();
        ct.ThrowIfCancellationRequested();
        tx.Commit();
        return summary;
    }

    public ExportSummary? Export(long project)
    {
        using var db = Open();
        using var query = db.Command("SELECT diagnostics FROM exports WHERE project=$p",("$p",project));
        return query.ExecuteScalar() is string value ? JsonSerializer.Deserialize<ExportSummary>(value) : null;
    }

    public EditorAsset? EditorInfo(long project,string path)
    {
        using var db = Open();
        using var query = db.Command("SELECT guid,type,importer,detail FROM editor_assets WHERE project=$p AND path=$path",
            ("$p",project),("$path",path));
        using var reader = query.ExecuteReader();
        return reader.Read() ? new(path,reader.GetString(0),reader.GetString(1),reader.GetString(2),reader.GetString(3),[]) : null;
    }

    public Neighborhood Graph(long project, string key, CancellationToken ct, AssetKind? kind = null, int limit = 60,
        int outOffset = 0, int inOffset = 0, bool useEditor = true)
    {
        key = RelativePath.Validate(key);
        ct.ThrowIfCancellationRequested();
        using var db = Open();
        using var tx = db.BeginTransaction(deferred:true);
        using var registration = ct.Register(() => SQLitePCL.raw.sqlite3_interrupt(db.Handle));
        db.CreateFunction<string?,int>("kindof", path => path == null ? -1 : (int)AssetRules.Classify(path), isDeterministic:true);

        (List<Link> Rows,int Total) Read(bool outgoing, int skip)
        {
            string yamlFilter = outgoing ? "r.path=$key" :
                "r.guid=(SELECT guid FROM files WHERE project=$p AND path=$key||'.meta') AND m.path=$key||'.meta'";
            string editorFilter = outgoing ? "e.path=$key" : "e.target=$key";
            string filter = kind == null ? "" : outgoing ? "WHERE dst IS NOT NULL AND kindof(dst)=$kind" : "WHERE kindof(src)=$kind";
            // Higher priority wins. Stale editor edges are explicitly uncertain, even if a file at the same path exists.
            string sql = $"""
                WITH candidates(src,dst,guid,priority) AS (
                    SELECT r.path, COALESCE(f.path,d.path), r.guid,
                    CASE WHEN f.path IS NULL AND d.path IS NULL THEN 4
                         WHEN (SELECT COUNT(*) FROM files g WHERE g.project=$p AND g.guid=r.guid)>1 THEN 3 ELSE 1 END
                    FROM refs r
                    LEFT JOIN files m ON m.project=r.project AND m.guid=r.guid
                    LEFT JOIN files f ON f.project=m.project AND f.path=substr(m.path,1,length(m.path)-5)
                    LEFT JOIN folders d ON d.project=m.project AND d.path=substr(m.path,1,length(m.path)-5)
                    WHERE r.project=$p AND {yamlFilter}
                    UNION ALL
                    SELECT e.path, e.target, NULL,
                      CASE WHEN s.path IS NULL OR s.modified>x.utc OR sm.modified>x.utc OR t.modified>x.utc
                        OR sm.guid IS NULL OR a.guid<>sm.guid OR tm.modified>x.utc
                        OR (e.target LIKE 'Assets/%' AND (tm.guid IS NULL OR (ta.guid IS NOT NULL AND ta.guid<>tm.guid)))
                        OR (e.target LIKE 'Assets/%' AND t.path IS NULL) THEN 2 ELSE 0 END
                    FROM editor_links e JOIN exports x ON x.project=e.project
                    JOIN editor_assets a ON a.project=e.project AND a.path=e.path
                    LEFT JOIN files s ON s.project=e.project AND s.path=e.path
                    LEFT JOIN files sm ON sm.project=e.project AND sm.path=e.path||'.meta'
                    LEFT JOIN files t ON t.project=e.project AND t.path=e.target
                    LEFT JOIN files tm ON tm.project=e.project AND tm.path=e.target||'.meta'
                    LEFT JOIN editor_assets ta ON ta.project=e.project AND ta.path=e.target
                    WHERE $include=1 AND e.project=$p AND {editorFilter}
                ), dedup AS (
                    SELECT src,dst,max(guid) AS guid,min(priority) AS priority
                    FROM candidates {filter} GROUP BY src,coalesce(dst,guid)
                )
                SELECT src,dst,guid,priority,count(*) OVER() FROM dedup ORDER BY priority,src,dst,guid LIMIT $n OFFSET $offset
                """;
            using var command = db.Command(sql,("$p",project),("$key",key),("$kind",kind == null ? -1 : (int)kind),
                ("$n",Math.Clamp(limit,1,1000)),("$offset",Math.Max(skip,0)),("$include",useEditor));
            command.Transaction = tx;
            using var reader = command.ExecuteReader();
            int total = 0;
            var rows = new List<Link>();
            while (reader.Read())
            {
                ct.ThrowIfCancellationRequested();
                int priority = reader.GetInt32(3);
                total = reader.GetInt32(4);
                rows.Add(new(reader.GetString(0),reader.Optional(1),reader.Optional(2),
                    priority switch { 0 => Confidence.Confirmed, 1 => Confidence.Inferred, _ => Confidence.Uncertain },
                    priority switch { 0 => "AssetDatabase", 1 => "YAML", 2 => "stale", 3 => "ambiguous", _ => "unresolved" }));
            }
            return (rows,total);
        }
        try
        {
            var forward = Read(true,outOffset);
            var reverse = Read(false,inOffset);
            return new(key,forward.Rows,reverse.Rows,forward.Total,reverse.Total);
        }
        catch (SqliteException) when (ct.IsCancellationRequested) { throw new OperationCanceledException(ct); }
    }
}
