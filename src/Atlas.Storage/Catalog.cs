using Atlas.Core;
using Microsoft.Data.Sqlite;

namespace Atlas.Storage;

public sealed partial class AtlasDatabase
{
    const string Columns = "id,root,version,pipeline,git,modified,assets,settings,manifest,favorite,tags,archived,opened,bytes,files,scanned";

    static Project ReadProject(SqliteDataReader row) => new(row.GetInt64(0),
        new(row.GetString(1), row.GetString(2), row.GetString(3), row.GetBoolean(4), row.GetInt64(5),
            row.GetBoolean(6), row.GetBoolean(7), row.GetBoolean(8)),
        row.GetBoolean(9), row.GetString(10), row.GetBoolean(11), row.GetInt64(12), row.GetInt64(13),
        row.GetInt64(14), row.GetInt64(15));

    static (string, object?)[] Values(ProjectInfo info) =>
    [
        ("$root", info.Root), ("$norm", OperatingSystem.IsWindows() ? info.Root.ToUpperInvariant() : info.Root),
        ("$version",info.Version), ("$pipeline",info.Pipeline), ("$git",info.HasGit), ("$modified",info.ModifiedUtc),
        ("$assets",info.HasAssets), ("$settings",info.HasSettings), ("$manifest",info.HasManifest)
    ];

    public Project Register(ProjectInfo info)
    {
        using var db = Open();
        using var command = db.Command("""
            INSERT INTO projects(root,normalized,version,pipeline,git,modified,assets,settings,manifest)
            VALUES($root,$norm,$version,$pipeline,$git,$modified,$assets,$settings,$manifest)
            ON CONFLICT(normalized) DO UPDATE SET
                version=excluded.version,pipeline=excluded.pipeline,git=excluded.git,
                modified=max(projects.modified,excluded.modified),assets=excluded.assets,
                settings=excluded.settings,manifest=excluded.manifest
            RETURNING
            """ + " " + Columns, Values(info));
        using var reader = command.ExecuteReader();
        reader.Read();
        return ReadProject(reader);
    }

    public void Relocate(long id, ProjectInfo info)
    {
        using var db = Open();
        if (db.Execute("""
            UPDATE projects SET root=$root,normalized=$norm,version=$version,pipeline=$pipeline,git=$git,
              modified=$modified,assets=$assets,settings=$settings,manifest=$manifest WHERE id=$id
            """, [.. Values(info), ("$id", id)]) != 1) throw new InvalidOperationException("Unknown project.");
    }

    public Project? Get(long id)
    {
        using var db = Open();
        using var command = db.Command($"SELECT {Columns} FROM projects WHERE id=$id", ("$id", id));
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadProject(reader) : null;
    }

    public IReadOnlyList<Project> Projects(string search = "", ProjectOrder order = ProjectOrder.Recent,
        bool archived = false, bool favorites = false)
    {
        using var db = Open();
        using var command = db.Command($"SELECT {Columns} FROM projects WHERE archived=$a AND ($f=0 OR favorite=1)",
            ("$a", archived), ("$f", favorites));
        using var reader = command.ExecuteReader();
        var list = new List<Project>();
        while (reader.Read())
        {
            var project = ReadProject(reader);
            if (string.IsNullOrWhiteSpace(search) ||
                $"{project.Root} {project.Tags} {project.Info.Version} {project.Info.Pipeline}".Contains(search.Trim(), StringComparison.OrdinalIgnoreCase))
                list.Add(project);
        }
        return (order switch
        {
            ProjectOrder.Name => list.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase),
            ProjectOrder.Size => list.OrderByDescending(x => x.TotalBytes),
            ProjectOrder.Modified => list.OrderByDescending(x => x.ModifiedUtc),
            ProjectOrder.Version => list.OrderByDescending(x => x.Info.Version),
            _ => list.OrderByDescending(x => x.LastOpenedUtc)
        }).ThenByDescending(x => x.Favorite).ThenBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public void Organize(long id, bool favorite, string tags, bool archived)
    {
        var clean = string.Join(", ", tags.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.Length > 64 ? x[..64] : x).Distinct(StringComparer.OrdinalIgnoreCase).Take(32));
        using var db = Open();
        db.Execute("UPDATE projects SET favorite=$f,tags=$t,archived=$a WHERE id=$id",
            ("$f", favorite), ("$t", clean), ("$a", archived), ("$id", id));
    }

    public void RecordOpen(long id, long utc)
    {
        using var db = Open();
        db.Execute("UPDATE projects SET opened=$at WHERE id=$id", ("$at", utc), ("$id", id));
    }
}
