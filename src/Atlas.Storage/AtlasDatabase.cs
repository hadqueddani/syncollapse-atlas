using System.Text.Json;
using Atlas.Core;
using Atlas.Infrastructure;
using Microsoft.Data.Sqlite;

namespace Atlas.Storage;

public sealed partial class AtlasDatabase : ISettings, IProjectCatalog
{
    readonly string connectionString;
    public string FilePath { get; }
    public AtlasDatabase(LocalState state)
    {
        FilePath = state.Database;
        connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = FilePath, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false,
            ForeignKeys = true, DefaultTimeout = 5
        }.ToString();
        using var db = Open();
        using var version = db.Command("PRAGMA user_version");
        long current = (long)version.ExecuteScalar()!;
        if (current > 2) throw new InvalidDataException("This database requires a newer version of Atlas.");
        if (current < 2)
        {
            db.Execute("PRAGMA journal_mode=WAL");
            using var tx = db.BeginTransaction();
            using var schema = db.Command(Schema);
            schema.Transaction = tx;
            schema.ExecuteNonQuery();
            tx.Commit();
        }
    }

    internal SqliteConnection Open()
    {
        var connection = new SqliteConnection(connectionString);
        try
        {
            connection.Open();
            connection.Execute("PRAGMA trusted_schema=OFF; PRAGMA synchronous=NORMAL; PRAGMA cache_size=-8192;");
            return connection;
        }
        catch { connection.Dispose(); throw; }
    }

    public Preferences Load()
    {
        using var db = Open();
        using var query = db.Command("SELECT json FROM settings WHERE key='preferences'");
        if (query.ExecuteScalar() is not string raw) return new();
        try { return (JsonSerializer.Deserialize<Preferences>(raw) ?? new()).Validated(); }
        catch (JsonException) { return new(); }
    }

    public void Save(Preferences preferences)
    {
        using var db = Open();
        db.Execute("INSERT INTO settings VALUES('preferences',$v) ON CONFLICT(key) DO UPDATE SET json=excluded.json",
            ("$v", JsonSerializer.Serialize(preferences.Validated())));
    }

    const string Schema = """
        CREATE TABLE IF NOT EXISTS settings(key TEXT PRIMARY KEY, json TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS projects(
           id INTEGER PRIMARY KEY, root TEXT NOT NULL, normalized TEXT NOT NULL UNIQUE, version TEXT, pipeline TEXT, git INTEGER,
           modified INTEGER, assets INTEGER, settings INTEGER, manifest INTEGER, favorite INTEGER DEFAULT 0,
           tags TEXT DEFAULT '', archived INTEGER DEFAULT 0, opened INTEGER DEFAULT 0, bytes INTEGER DEFAULT 0,
           files INTEGER DEFAULT 0, scanned INTEGER DEFAULT 0);
        CREATE TABLE IF NOT EXISTS scans(
           id INTEGER PRIMARY KEY, project INTEGER NOT NULL REFERENCES projects(id) ON DELETE CASCADE,
           utc INTEGER NOT NULL, bytes INTEGER NOT NULL, files INTEGER NOT NULL, generated INTEGER NOT NULL,
           reused INTEGER NOT NULL, elapsed INTEGER NOT NULL, issues INTEGER NOT NULL, categories TEXT, folders TEXT);
        CREATE INDEX IF NOT EXISTS ix_scans_project ON scans(project,id DESC);
        CREATE TABLE IF NOT EXISTS files(
           project INTEGER NOT NULL REFERENCES projects(id) ON DELETE CASCADE, path TEXT NOT NULL, parent TEXT NOT NULL,
           name TEXT NOT NULL, ext TEXT NOT NULL, bytes INTEGER NOT NULL, modified INTEGER NOT NULL,
           kind INTEGER NOT NULL, origin INTEGER NOT NULL, guid TEXT, hash TEXT, issue TEXT, PRIMARY KEY(project,path)) WITHOUT ROWID;
        CREATE INDEX IF NOT EXISTS ix_files_parent ON files(project,parent,name COLLATE NOCASE);
        CREATE INDEX IF NOT EXISTS ix_files_size ON files(project,bytes DESC);
        CREATE INDEX IF NOT EXISTS ix_files_kind ON files(project,kind);
        CREATE INDEX IF NOT EXISTS ix_files_guid ON files(project,guid) WHERE guid IS NOT NULL;
        CREATE INDEX IF NOT EXISTS ix_files_hash ON files(project,hash) WHERE hash IS NOT NULL;
        CREATE TABLE IF NOT EXISTS folders(
           project INTEGER NOT NULL REFERENCES projects(id) ON DELETE CASCADE, path TEXT NOT NULL, parent TEXT NOT NULL,
           bytes INTEGER NOT NULL, files INTEGER NOT NULL, PRIMARY KEY(project,path)) WITHOUT ROWID;
        CREATE INDEX IF NOT EXISTS ix_folders_parent ON folders(project,parent);
        CREATE TABLE IF NOT EXISTS refs(
           project INTEGER NOT NULL, path TEXT NOT NULL, guid TEXT NOT NULL, PRIMARY KEY(project,path,guid),
           FOREIGN KEY(project,path) REFERENCES files(project,path) ON DELETE CASCADE) WITHOUT ROWID;
        CREATE INDEX IF NOT EXISTS ix_refs_guid ON refs(project,guid);
        CREATE TABLE IF NOT EXISTS issues(
           project INTEGER NOT NULL REFERENCES projects(id) ON DELETE CASCADE, path TEXT NOT NULL, code TEXT NOT NULL);
        CREATE INDEX IF NOT EXISTS ix_issues_project ON issues(project);
        CREATE TABLE IF NOT EXISTS exports(
           project INTEGER PRIMARY KEY REFERENCES projects(id) ON DELETE CASCADE, utc INTEGER NOT NULL, editor TEXT NOT NULL,
           pipeline TEXT NOT NULL, packages TEXT NOT NULL, diagnostics TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS editor_assets(
           project INTEGER NOT NULL REFERENCES exports(project) ON DELETE CASCADE, path TEXT NOT NULL, guid TEXT, type TEXT,
           importer TEXT, detail TEXT, PRIMARY KEY(project,path)) WITHOUT ROWID;
        CREATE TABLE IF NOT EXISTS editor_links(
           project INTEGER NOT NULL REFERENCES exports(project) ON DELETE CASCADE, path TEXT NOT NULL, target TEXT NOT NULL,
           PRIMARY KEY(project,path,target)) WITHOUT ROWID;
        CREATE INDEX IF NOT EXISTS ix_editor_reverse ON editor_links(project,target);
        CREATE TABLE IF NOT EXISTS operations(
           key TEXT PRIMARY KEY, project INTEGER NOT NULL, utc INTEGER, type TEXT NOT NULL, location TEXT NOT NULL,
           status TEXT NOT NULL, bytes INTEGER, count INTEGER, detail TEXT);
        CREATE INDEX IF NOT EXISTS ix_operations_project ON operations(project,utc DESC);
        CREATE TABLE IF NOT EXISTS findings(
           project INTEGER NOT NULL REFERENCES projects(id) ON DELETE CASCADE, topic TEXT NOT NULL, code TEXT NOT NULL,
           path TEXT NOT NULL, severity INTEGER NOT NULL, confidence INTEGER NOT NULL, detail TEXT NOT NULL,
           bytes INTEGER NOT NULL, recoverable INTEGER NOT NULL);
        CREATE INDEX IF NOT EXISTS ix_recommendations ON findings(project,topic,severity DESC,bytes DESC);
        CREATE TABLE IF NOT EXISTS checks(
           project INTEGER NOT NULL REFERENCES projects(id) ON DELETE CASCADE, topic TEXT NOT NULL, utc INTEGER NOT NULL,
           scanned INTEGER NOT NULL, PRIMARY KEY(project,topic)) WITHOUT ROWID;
        PRAGMA user_version=2;
        """;
}

internal static class Sql
{
    public static SqliteCommand Command(this SqliteConnection db, string sql, params (string Key, object? Value)[] values)
    {
        var command = db.CreateCommand();
        command.CommandText = sql;
        foreach (var (key, value) in values) command.Parameters.AddWithValue(key, value ?? DBNull.Value);
        return command;
    }

    public static int Execute(this SqliteConnection db, string sql, params (string Key, object? Value)[] values)
    {
        using var command = db.Command(sql, values);
        return command.ExecuteNonQuery();
    }

    public static string? Optional(this SqliteDataReader reader, int index) =>
        reader.IsDBNull(index) ? null : reader.GetString(index);
}
