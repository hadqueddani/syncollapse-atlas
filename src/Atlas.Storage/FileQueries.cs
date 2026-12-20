using System.Text.Json;
using Atlas.Core;
using Microsoft.Data.Sqlite;

namespace Atlas.Storage;

public sealed partial class AtlasDatabase
{
    const string FileColumns = "path,bytes,modified,kind,origin,guid,hash,issue";
    static IndexEntry ReadFile(SqliteDataReader r) => new(r.GetString(0), r.GetInt64(1), r.GetInt64(2),
        (AssetKind)r.GetInt32(3), (Origin)r.GetInt32(4), r.Optional(5), r.Optional(6), r.Optional(7));

    public IndexEntry? FileAt(long project, string path)
    {
        using var db = Open();
        using var cmd = db.Command($"SELECT {FileColumns} FROM files WHERE project=$p AND path=$key", ("$p", project), ("$key", path));
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? ReadFile(reader) : null;
    }

    public Page<IndexEntry> Files(long project, FileQuery query, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: true);
        using var cancel = ct.Register(() => SQLitePCL.raw.sqlite3_interrupt(db.Handle));
        var where = new List<string> { "project=$p" };
        var args = new List<(string, object?)> { ("$p", project) };
        if (query.Folder.Length > 0 || !query.Recurse)
        {
            var folder = query.Folder.Length == 0 ? "" : RelativePath.Validate(query.Folder);
            if (query.Recurse)
            {
                where.Add("path >= $begin AND path < $end");
                args.Add(("$begin", folder + "/"));
                args.Add(("$end", folder + "0"));
            }
            else { where.Add("parent=$folder"); args.Add(("$folder", folder)); }
        }
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var search = query.Search.Trim();
            db.CreateFunction<string, bool>("matches", s => s.Contains(search, StringComparison.OrdinalIgnoreCase), isDeterministic: true);
            where.Add("matches(path)");
        }
        if (query.Kind != null) { where.Add("kind=$kind"); args.Add(("$kind", (int)query.Kind)); }
        if (query.HideMetadata && query.Kind != AssetKind.Metadata) where.Add($"kind!={(int)AssetKind.Metadata}");
        if (query.MinBytes > 0) { where.Add("bytes>=$min"); args.Add(("$min", query.MinBytes)); }
        if (query.Hash != null) { where.Add("hash=$hash"); args.Add(("$hash", query.Hash)); }
        switch (query.Scope)
        {
            case Scope.Assets: where.Add("path>='Assets/' AND path<'Assets0'"); break;
            case Scope.Generated: where.Add($"origin IN ({(int)Origin.Generated},{(int)Origin.Temporary})"); break;
            case Scope.Source: where.Add($"origin={(int)Origin.Source}"); break;
            case Scope.VersionControl: where.Add($"origin={(int)Origin.VersionControl}"); break;
            case Scope.Temporary: where.Add($"origin={(int)Origin.Temporary}"); break;
        }
        var order = query.Sort switch { FileOrder.Size => "bytes", FileOrder.Extension => "ext",
            FileOrder.Modified => "modified", _ => "name COLLATE NOCASE" };
        var direction = query.Descending ? "DESC" : "ASC";
        var filter = string.Join(" AND ", where);
        int limit = Math.Clamp(query.Limit, 1, 1000), offset = Math.Max(0, query.Offset);
        try
        {
            using var count = db.Command($"SELECT COUNT(*) FROM files WHERE {filter}", args.ToArray());
            count.Transaction = transaction;
            long rows = (long)count.ExecuteScalar()!;
            using var cmd = db.Command($"""
                SELECT {FileColumns} FROM files WHERE {filter}
                ORDER BY {order} {direction}, path LIMIT $limit OFFSET $offset
                """, [.. args, ("$limit", limit), ("$offset", offset)]);
            cmd.Transaction = transaction;
            using var reader = cmd.ExecuteReader();
            var result = new List<IndexEntry>(limit);
            while (reader.Read()) { ct.ThrowIfCancellationRequested(); result.Add(ReadFile(reader)); }
            ct.ThrowIfCancellationRequested();
            return new(result, rows, offset);
        }
        catch (SqliteException) when (ct.IsCancellationRequested) { throw new OperationCanceledException(ct); }
    }

    public IReadOnlyList<Slice> Folders(long project, string? parent = "", int limit = 1000, int offset = 0, bool sizeOrder = false)
    {
        using var db = Open();
        string filter = parent == null ? "" : " AND parent=$parent";
        string order = sizeOrder ? "bytes DESC, path" : "path COLLATE NOCASE";
        using var command = db.Command($"SELECT path,bytes,files FROM folders WHERE project=$p{filter} ORDER BY {order} LIMIT $limit OFFSET $skip",
            ("$p", project), ("$parent", parent), ("$limit", Math.Clamp(limit, 1, 10000)), ("$skip", Math.Max(offset, 0)));
        using var reader = command.ExecuteReader();
        var results = new List<Slice>();
        while (reader.Read()) results.Add(new(reader.GetString(0), reader.GetInt64(1), reader.GetInt64(2), reader.GetString(0)));
        return results;
    }

    public IReadOnlyList<ScanSummary> History(long project, int limit = 120, int offset = 0)
    {
        using var db = Open();
        using var cmd = db.Command("""
            SELECT id,project,utc,bytes,files,generated,reused,elapsed,issues,categories,folders
            FROM scans WHERE project=$p ORDER BY id DESC LIMIT $limit OFFSET $offset
            """, ("$p", project), ("$limit", Math.Clamp(limit, 1, 1000)), ("$offset", Math.Max(offset, 0)));
        using var r = cmd.ExecuteReader();
        var result = new List<ScanSummary>();
        while (r.Read()) result.Add(new(r.GetInt64(0), r.GetInt64(1), r.GetInt64(2), r.GetInt64(3), r.GetInt64(4),
            r.GetInt64(5), r.GetInt64(6), r.GetInt64(7), r.GetInt64(8),
            JsonSerializer.Deserialize<Slice[]>(r.GetString(9)) ?? [], JsonSerializer.Deserialize<Slice[]>(r.GetString(10)) ?? []));
        return result;
    }
}
