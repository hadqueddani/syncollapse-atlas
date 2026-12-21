using Atlas.Core;

namespace Atlas.Storage;

public sealed record IndexedAsset(IndexEntry File,string Guid,long MetaModified,long MetaSize,bool Referenced,bool EditorReferenced);

public sealed partial class AtlasDatabase
{
    // One ordered pass. Existence probes use ix_refs_guid and ix_editor_reverse, avoiding one connection per asset.
    public IEnumerable<IndexedAsset> IndexedAssets(long project, CancellationToken ct)
    {
        using var db=Open();
        using var cmd=db.Command("""
            SELECT f.path,f.bytes,f.modified,f.kind,f.origin,f.guid,f.hash,f.issue,m.guid,m.modified,m.bytes,
              EXISTS(SELECT 1 FROM refs r WHERE r.project=f.project AND r.guid=m.guid AND r.path<>f.path),
              EXISTS(SELECT 1 FROM editor_links e WHERE e.project=f.project AND e.target=f.path AND e.path<>f.path)
            FROM files f LEFT JOIN files m ON m.project=f.project AND m.path=f.path||'.meta'
            WHERE f.project=$id AND f.path>='Assets/' AND f.path<'Assets0' AND f.kind<>$meta
            ORDER BY f.path
            """,("$id",project),("$meta",(int)AssetKind.Metadata));
        using var reader=cmd.ExecuteReader();
        while (reader.Read())
        {
            ct.ThrowIfCancellationRequested();
            yield return new(ReadFile(reader),reader.Optional(8)??"",reader.IsDBNull(9)?0:reader.GetInt64(9),
                reader.IsDBNull(10)?0:reader.GetInt64(10),reader.GetBoolean(11),reader.GetBoolean(12));
        }
    }

    // The graph inspector resolves confidence. Here we only need possible inbound paths for impact review.
    public IEnumerable<(string Target,string Owner)> ReferencePaths(long project,CancellationToken ct)
    {
        using var db=Open();
        using var query=db.Command("""
            SELECT substr(m.path,1,length(m.path)-5),r.path
            FROM refs r JOIN files m ON m.project=r.project AND m.guid=r.guid
            WHERE r.project=$p AND m.path LIKE '%.meta'
            UNION ALL
            SELECT target,path FROM editor_links WHERE project=$p AND path<>target
            """,("$p",project));
        using var reader=query.ExecuteReader();
        while(reader.Read())
        {
            ct.ThrowIfCancellationRequested();
            yield return (reader.GetString(0),reader.GetString(1));
        }
    }

    public IEnumerable<IndexEntry> GeneratedFiles(long project,CancellationToken ct)
    {
        using var db=Open();
        using var query=db.Command($"""
            SELECT {FileColumns} FROM files WHERE project=$id AND
            (path GLOB 'Library/ShaderCache/*' OR path GLOB 'Temp/*' OR path GLOB 'Logs/*' OR path GLOB 'obj/*')
            ORDER BY path
            """,("$id",project));
        using var reader=query.ExecuteReader();
        while (reader.Read())
        {
            ct.ThrowIfCancellationRequested();
            var file=ReadFile(reader);
            if (RecoveryRules.Eligible(file.Path) && file.ReadIssue==null) yield return file;
        }
    }

    public IEnumerable<Finding> ReadFindings(long project,string topic,CancellationToken ct)
    {
        using var db=Open();
        using var cmd=db.Command("""
            SELECT code,path,severity,confidence,detail,bytes,recoverable FROM findings WHERE project=$p AND topic=$t
            ORDER BY severity DESC,bytes DESC
            """,("$p",project),("$t",topic));
        using var reader=cmd.ExecuteReader();
        while (reader.Read())
        {
            ct.ThrowIfCancellationRequested();
            yield return new(reader.GetString(0),reader.GetString(1),(Severity)reader.GetInt32(2),
                (Confidence)reader.GetInt32(3),reader.GetString(4),reader.GetInt64(5),reader.GetInt64(6));
        }
    }
}
