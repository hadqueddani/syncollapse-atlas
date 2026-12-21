using System.Text.Json;
using Atlas.Core;
using Atlas.Infrastructure;

namespace Atlas.Engineering;

internal interface IRecordCheck
{
    string Check(string kind, JsonElement json, CaptureHeader header);
    void Finish();
}

internal static class ReportImport
{
    public static Task<Capture> LoadAsync(EngineeringStore store, Project project, string path, EvidenceKind expected,
        IRecordCheck check, CancellationToken ct, IProgress<WorkProgress>? progress) => Task.Run(async () =>
    {
        ct.ThrowIfCancellationRequested();
        try
        {
            using var file = Streams.Read(SafeFileSystem.ExistingFile(path),true);
            Guard.Require(file.Length <= 1024 * Units.MiB, "largeReport");
            using var input = new Exchange.LimitedInput(file);
            var gate = new ProgressGate(progress);
            using var write = new EngineeringStore.Writer(store,project.Id);
            CaptureHeader? header = null;
            EndRecord? end = null;
            await foreach (var row in JsonSerializer.DeserializeAsyncEnumerable<JsonElement>(input,Exchange.Json,ct))
            {
                ct.ThrowIfCancellationRequested();
                Guard.Require(end==null && row.ValueKind==JsonValueKind.Object);
                if (!row.TryGetProperty("kind",out var type) || type.ValueKind != JsonValueKind.String)
                    throw new EngineeringException("invalid");
                string kind=type.GetString()!;
                if (header == null)
                {
                    header = Exchange.Decode<CaptureHeader>(row);
                    header.Check();
                    Guard.Require(header.Family==expected,"schema");
                    continue;
                }
                // A record may not silently downgrade the provenance declared by the producer.
                if (row.TryGetProperty("synthetic",out var synthetic))
                    Guard.Require(synthetic.ValueKind==JsonValueKind.False || synthetic.ValueKind==JsonValueKind.True && header.Synthetic,"schema");
                if (kind=="complete")
                {
                    end=Exchange.Decode<EndRecord>(row);
                    Guard.Require(end.Count==write.Count,"incomplete");
                    continue;
                }
                Guard.Require(kind!="header");
                write.Add(kind, check.Check(kind,row,header));
                gate.Report("import",file.Position,file.Length,Path.GetFileName(path),file.Position);
            }
            if (header==null || end==null || write.Count==0) throw new EngineeringException("incomplete");
            check.Finish();
            gate.Report("import",file.Length,file.Length,Path.GetFileName(path),file.Length,true);
            return write.Publish(header,end.Issues,ct);
        }
        catch (Exception ex) when (ex is JsonException or OverflowException or InvalidDataException or ArgumentException)
        {
            throw new EngineeringException("invalid",ex);
        }
    },ct);
}
