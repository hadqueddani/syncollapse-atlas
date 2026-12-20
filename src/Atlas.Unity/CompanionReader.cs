using System.Text;
using System.Text.Json;
using Atlas.Core;
using Atlas.Infrastructure;

namespace Atlas.Unity;

/// <summary>Bounded, opt-in reader. No incoming requests, socket or project-defined commands.</summary>
public sealed class CompanionReader
{
    public const string Location = "Library/SyncollapseAtlas/export-v1.ndjson";
    const int MaxLine = 4 * 1024 * 1024;

    public bool Available(Project project)
    {
        try { return File.Exists(SafeFileSystem.Child(SafeFileSystem.Root(project.Root),Location)); }
        catch (Exception ex) when (SafeFileSystem.Recoverable(ex)) { return false; }
    }

    public IEnumerable<EditorMessage> Read(Project project, CancellationToken ct)
    {
        string root = SafeFileSystem.Root(project.Root);
        string file = SafeFileSystem.Child(root,Location);
        using var stream = Streams.Read(file);
        if (stream.Length > 512 * Units.MiB) throw new InvalidDataException("Snapshot exceeds 512 MiB.");
        using var reader = new StreamReader(stream, new UTF8Encoding(false,true),false,65536);
        bool header = false, complete = false;
        int rows = 0;
        long edges = 0;
        foreach (var line in Lines(reader,ct))
        {
            ct.ThrowIfCancellationRequested();
            if (complete) throw new InvalidDataException("Unexpected snapshot content.");
            using var document = JsonDocument.Parse(line,new JsonDocumentOptions { MaxDepth=8 });
            var item = document.RootElement;
            var kind = Field(item,"kind",24);
            if (!header)
            {
                if (kind != "header" || Number(item,"version") != 1) throw new InvalidDataException("Unsupported companion version.");
                var workspace = Field(item,"root",32000);
                if (!Path.IsPathFullyQualified(workspace) || !Path.GetFullPath(workspace).Equals(root,RelativePath.Comparison))
                    throw new InvalidDataException("This snapshot belongs to another project.");
                string editor = Field(item,"editor",80);
                if (editor != project.Info.Version) throw new InvalidDataException("Editor version mismatch. Export a new snapshot.");
                long utc = Number(item,"utc");
                if (utc < DateTime.UnixEpoch.Ticks || utc > DateTime.UtcNow.AddMinutes(10).Ticks)
                    throw new InvalidDataException("Invalid export time.");
                var packages = Strings(item,"packages",10000,300);
                if (packages.Any(s => !s.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '.' or '@' or '_' or '+')))
                    throw new InvalidDataException("Unexpected package identifier.");
                bool importing = item.TryGetProperty("importing",out var status) && status.ValueKind == JsonValueKind.True;
                header = true;
                yield return new ExportHeader(root,utc,editor,Field(item,"pipeline",400),importing,
                    packages,Strings(item,"diagnostics",10000,4096));
            }
            else if (kind == "asset")
            {
                if (++rows > 1_500_000) throw new InvalidDataException("Too many assets.");
                string key = AssetPath(Field(item,"path",32000), false);
                string guid = Field(item,"guid",32).ToLowerInvariant();
                if (!AssetRules.IsGuid(guid)) throw new InvalidDataException("Invalid exported GUID.");
                var links = Strings(item,"dependencies",40000,32000).Select(s => AssetPath(s,true))
                    .Where(s => !s.Equals(key,RelativePath.Comparison)).Distinct(StringComparer.Ordinal).ToArray();
                if ((edges += links.Length) > 12_000_000) throw new InvalidDataException("Too many relationships.");
                yield return new EditorAsset(key,guid,Field(item,"type",512),Field(item,"importer",512),Field(item,"detail",1024),links);
            }
            else if (kind == "complete")
            {
                long failed = Number(item,"failed");
                if (Number(item,"count") != rows || failed < 0 || failed > rows)
                    throw new InvalidDataException("Snapshot counts do not match.");
                complete = true;
                yield return new ExportEnd(rows,(int)failed);
            }
            else throw new InvalidDataException("Unexpected snapshot record.");
        }
        if (!complete) throw new InvalidDataException("Incomplete export. Export a new snapshot from Unity.");
    }

    static string AssetPath(string input, bool dependency)
    {
        var key = RelativePath.Validate(input);
        if (key != input || !(key.StartsWith("Assets/",StringComparison.Ordinal) ||
            dependency && key.StartsWith("Packages/",StringComparison.Ordinal)))
            throw new InvalidDataException("Unexpected asset location.");
        return key;
    }

    static string Field(JsonElement doc, string name, int limit)
    {
        if (doc.ValueKind != JsonValueKind.Object || !doc.TryGetProperty(name,out var field) || field.ValueKind != JsonValueKind.String)
            throw new InvalidDataException("Missing snapshot field.");
        return CheckString(field.GetString(),limit);
    }

    static string CheckString(string? value, int limit)
    {
        if (value == null || value.Length > limit || value.Any(char.IsControl)) throw new InvalidDataException("Invalid text in snapshot.");
        return value;
    }

    static long Number(JsonElement doc, string name)
    {
        if (!doc.TryGetProperty(name,out var field) || field.ValueKind != JsonValueKind.Number || !field.TryGetInt64(out long n))
            throw new InvalidDataException("Invalid number in snapshot.");
        return n;
    }

    static string[] Strings(JsonElement doc, string name, int count, int limit)
    {
        if (!doc.TryGetProperty(name,out var field) || field.ValueKind != JsonValueKind.Array || field.GetArrayLength() > count)
            throw new InvalidDataException("Invalid list in snapshot.");
        return field.EnumerateArray().Select(x => CheckString(x.ValueKind == JsonValueKind.String ? x.GetString() : null,limit)).ToArray();
    }

    static IEnumerable<string> Lines(StreamReader source, CancellationToken ct)
    {
        var line = new StringBuilder();
        char[] buffer = new char[32768];
        int n;
        while ((n=source.Read(buffer,0,buffer.Length)) > 0)
        {
            ct.ThrowIfCancellationRequested();
            int start = 0;
            for (int i=0; i<n; i++)
            {
                if (buffer[i] != '\n') continue;
                line.Append(buffer,start,i-start);
                if (line.Length > MaxLine) throw new InvalidDataException("Oversized export record.");
                yield return line.ToString().TrimEnd('\r');
                line.Clear();
                start = i+1;
            }
            line.Append(buffer,start,n-start);
            if (line.Length > MaxLine) throw new InvalidDataException("Oversized export record.");
        }
        if (line.Length > 0) yield return line.ToString().TrimEnd('\r');
    }
}
