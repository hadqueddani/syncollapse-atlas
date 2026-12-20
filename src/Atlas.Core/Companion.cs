namespace Atlas.Core;

public abstract record EditorMessage;
public sealed record ExportHeader(string Root, long Utc, string Editor, string Pipeline, bool Importing,
    IReadOnlyList<string> Packages, IReadOnlyList<string> Diagnostics) : EditorMessage;
public sealed record EditorAsset(string Path, string Guid, string Type, string Importer, string Detail,
    IReadOnlyList<string> Dependencies) : EditorMessage;
public sealed record ExportEnd(int Count, int Failed) : EditorMessage;
public sealed record ExportSummary(long Utc, string Editor, string Pipeline, string[] Packages,
    string[] Diagnostics, int Assets, int Edges, bool Importing, int Failures);
