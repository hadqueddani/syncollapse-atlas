using Atlas.Core;

namespace Atlas.Storage;

public sealed record SourceAsset(IndexEntry File, string Guid, long MetaModified, long MetaBytes, string? EditorType=null);
public sealed record SourceLink(string Owner,string Value,bool Editor,bool Stale);

public sealed partial class AtlasDatabase
{
    // Unlike the paged inspector, cross-project comparisons and reachability need one ordered pass
    // over the whole source set. Reuse the catalog's own indexes including the File/Meta join.
    public IEnumerable<SourceAsset> Sources(long project,CancellationToken ct)
    {
        using var db=Open();
        using var q=db.Command("""
            SELECT f.path,f.bytes,f.modified,f.kind,f.origin,f.guid,f.hash,f.issue,
                m.guid,m.modified,m.bytes,e.type
            FROM files f
            LEFT JOIN files m ON m.project=f.project AND m.path=f.path||'.meta'
            LEFT JOIN editor_assets e ON e.project=f.project AND e.path=f.path AND e.guid=m.guid
            WHERE f.project=$p AND f.origin=0 AND f.kind<>$meta ORDER BY f.path
            """,("$p",project),("$meta",(int)AssetKind.Metadata));
        using var reader=q.ExecuteReader();
        while(reader.Read())
        {
            ct.ThrowIfCancellationRequested();
            yield return new(ReadFile(reader),reader.Optional(8)??"",reader.IsDBNull(9)?0:reader.GetInt64(9),
                reader.IsDBNull(10)?0:reader.GetInt64(10),reader.Optional(11));
        }
    }

    public IEnumerable<SourceLink> SourceLinks(long project,CancellationToken ct)
    {
        using var db=Open();
        using var q=db.Command("""
            SELECT path,guid,0,0 FROM refs WHERE project=$p
            UNION ALL
            SELECT e.path,e.target,1,
              CASE WHEN s.path IS NULL OR s.modified>x.utc OR sm.modified>x.utc OR t.modified>x.utc
                OR sm.guid IS NULL OR a.guid<>sm.guid OR tm.modified>x.utc
                OR (e.target LIKE 'Assets/%' AND (tm.guid IS NULL OR (ta.guid IS NOT NULL AND ta.guid<>tm.guid)))
                OR (e.target LIKE 'Assets/%' AND t.path IS NULL) THEN 1 ELSE 0 END
            FROM editor_links e JOIN exports x ON x.project=e.project
            JOIN editor_assets a ON a.project=e.project AND a.path=e.path
            LEFT JOIN files s ON s.project=e.project AND s.path=e.path
            LEFT JOIN files sm ON sm.project=e.project AND sm.path=e.path||'.meta'
            LEFT JOIN files t ON t.project=e.project AND t.path=e.target
            LEFT JOIN files tm ON tm.project=e.project AND tm.path=e.target||'.meta'
            LEFT JOIN editor_assets ta ON ta.project=e.project AND ta.path=e.target
            WHERE e.project=$p AND e.path<>e.target
            """,("$p",project));
        using var reader=q.ExecuteReader();
        while(reader.Read())
        {
            ct.ThrowIfCancellationRequested();
            yield return new(reader.GetString(0),reader.GetString(1),reader.GetBoolean(2),reader.GetBoolean(3));
        }
    }

    public IEnumerable<(string Guid,string Path)> AllGuids(long project,CancellationToken ct)
    {
        using var db=Open();
        using var q=db.Command("SELECT guid,path FROM files WHERE project=$p AND guid IS NOT NULL",("$p",project));
        using var r=q.ExecuteReader();
        while(r.Read()){ct.ThrowIfCancellationRequested();yield return (r.GetString(0),r.GetString(1));}
    }

    public int IncompleteSources(long project)
    {
        using var db=Open();
        using var q=db.Command("""
            SELECT COUNT(*) FROM issues WHERE project=$p AND
                (path LIKE 'Assets/%' OR path LIKE 'Packages/%' OR path LIKE 'ProjectSettings/%'
                OR path IN ('Assets','Packages','ProjectSettings',''))
            """,("$p",project));
        return Convert.ToInt32(q.ExecuteScalar());
    }
}
