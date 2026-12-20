using Atlas.Core;
using Microsoft.Data.Sqlite;

namespace Atlas.Storage;

public sealed partial class AtlasDatabase : IOperations
{
    public void Record(OperationRecord record)
    {
        if (!Guid.TryParseExact(record.Key, "N", out _)) throw new InvalidDataException("Invalid operation ID.");
        using var db = Open();
        int count = db.Execute("""
            INSERT INTO operations(key,project,utc,type,location,status,bytes,count,detail)
            VALUES($key,$p,$utc,$type,$location,$status,$bytes,$count,$detail)
            ON CONFLICT(key) DO UPDATE SET status=excluded.status,bytes=excluded.bytes,count=excluded.count,
                detail=excluded.detail
            WHERE operations.project=excluded.project AND operations.location=excluded.location AND operations.type=excluded.type
            """, ("$key",record.Key), ("$p",record.Project), ("$utc",record.Utc), ("$type",record.Type),
            ("$location",record.Location), ("$status",record.Status), ("$bytes",record.Bytes), ("$count",record.Count),
            ("$detail",record.Detail));
        if (count != 1) throw new InvalidOperationException("Operation identity changed.");
    }

    public OperationRecord? Operation(string key)
    {
        using var db = Open();
        using var command = db.Command("SELECT * FROM operations WHERE key=$k", ("$k", key));
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadOperation(reader) : null;
    }

    public IReadOnlyList<OperationRecord> HistoryOf(long project, string[]? types = null, int offset = 0, int limit = 200)
    {
        using var db = Open();
        var args = new List<(string, object?)> { ("$p", project), ("$skip", Math.Max(0,offset)), ("$limit",Math.Clamp(limit,1,5000)) };
        string filter = "";
        if (types?.Length > 0)
        {
            filter = " AND type IN (" + string.Join(",", types.Select((_, i) => $"$type{i}")) + ")";
            for (int i = 0; i < types.Length; i++) args.Add(("$type" + i, types[i]));
        }
        using var command = db.Command($"SELECT * FROM operations WHERE project=$p{filter} ORDER BY utc DESC LIMIT $limit OFFSET $skip", args.ToArray());
        using var reader = command.ExecuteReader();
        var result = new List<OperationRecord>();
        while (reader.Read()) result.Add(ReadOperation(reader));
        return result;
    }

    static OperationRecord ReadOperation(SqliteDataReader r) => new(r.GetString(0), r.GetInt64(1), r.GetInt64(2),
        r.GetString(3), r.GetString(4), r.GetString(5), r.GetInt64(6), r.GetInt64(7), r.GetString(8));

    public int RecoverInterrupted()
    {
        using var db = Open();
        return db.Execute("UPDATE operations SET status='interrupted' WHERE status IN ('running','verifying','restoring','quarantining','purging')");
    }
}
