namespace Atlas.Core;

public sealed record OperationRecord(string Key, long Project, long Utc, string Type, string Location, string Status,
    long Bytes = 0, long Count = 0, string Detail = "")
{
    public bool CanVerify => Type is "full" or "incremental" or "external" && Status is "verified" or "damaged" or "interrupted" or "failed" or "cancelled";
}

public interface IOperations
{
    void Record(OperationRecord record);
    OperationRecord? Operation(string key);
    IReadOnlyList<OperationRecord> HistoryOf(long project, string[]? types = null, int offset = 0, int limit = 200);
    int RecoverInterrupted();
}

public static class RecoveryRules
{
    public static bool Eligible(string path)
    {
        if (path.EndsWith(".meta", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("Temp/UnityLockfile", StringComparison.OrdinalIgnoreCase)) return false;
        return path.StartsWith("Temp/", StringComparison.Ordinal) ||
            path.StartsWith("Logs/", StringComparison.Ordinal) ||
            path.StartsWith("Library/ShaderCache/", StringComparison.Ordinal) ||
            path.StartsWith("obj/", StringComparison.Ordinal);
    }

    public static string TitleForOrigin(string path) => path.StartsWith("Library/ShaderCache/", StringComparison.Ordinal)
        ? "Library/ShaderCache" : path.Split('/')[0];
}
