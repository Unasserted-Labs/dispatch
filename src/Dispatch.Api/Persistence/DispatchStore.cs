using System.Text.Json;
using Dispatch.Domain;
using Microsoft.Data.Sqlite;

namespace Dispatch.Persistence;

/// <summary>
/// Local v0 aggregate store. A workspace mutation and its durable jobs commit in one SQLite transaction.
/// State is deserialized for every operation: failed commands cannot leak partially modified objects.
/// One process owns the database, enforced by the application lock, not merely by this in-process gate.
/// </summary>
public sealed class DispatchStore : IDisposable
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly object _gate = new();
    private readonly string _connection;
    private readonly FileStream _processLock;
    public string DataDirectory { get; }

    public DispatchStore(string directory)
    {
        DataDirectory = Path.GetFullPath(directory);
        Directory.CreateDirectory(DataDirectory);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(DataDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        try { _processLock = new FileStream(Path.Combine(DataDirectory, "dispatch.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException) { throw new InvalidOperationException("Another DISPATCH process is using this data directory."); }
        _connection = new SqliteConnectionStringBuilder { DataSource = Path.Combine(DataDirectory, "dispatch.db"), ForeignKeys = true }.ToString();
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "PRAGMA journal_mode=WAL; PRAGMA synchronous=FULL; CREATE TABLE IF NOT EXISTS workspaces(id TEXT PRIMARY KEY, name TEXT NOT NULL, revision INTEGER NOT NULL, document TEXT NOT NULL); CREATE TABLE IF NOT EXISTS settings(key TEXT PRIMARY KEY, value TEXT NOT NULL); CREATE TABLE IF NOT EXISTS workspace_migrations(workspace_id TEXT NOT NULL, from_schema INTEGER NOT NULL, migrated_at TEXT NOT NULL, original_document TEXT NOT NULL, PRIMARY KEY(workspace_id,from_schema));";
        cmd.ExecuteNonQuery();
    }
    private SqliteConnection Open() { var db = new SqliteConnection(_connection); db.Open(); return db; }
    public List<WorkspaceHeader> List()
    {
        lock (_gate)
        {
            using var db = Open(); using var cmd = db.CreateCommand();
            cmd.CommandText = "SELECT id,name,revision FROM workspaces ORDER BY name";
            using var r = cmd.ExecuteReader(); var rows = new List<WorkspaceHeader>();
            while (r.Read()) rows.Add(new(r.GetString(0), r.GetString(1), r.GetInt64(2)));
            return rows;
        }
    }
    public Workspace Create(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 120) throw new DomainError("A workspace name of 1–120 characters is required.");
        lock (_gate)
        {
            var w = new Workspace { Name = name.Trim() };
            using var db = Open(); Write(db, w); return w;
        }
    }
    public Workspace Read(string id)
    {
        lock (_gate) { using var db = Open(); using var tx = db.BeginTransaction(); var workspace = Read(db, id, tx); tx.Commit(); return workspace; }
    }
    private static Workspace Read(SqliteConnection db, string id, SqliteTransaction? transaction = null)
    {
        using var cmd = db.CreateCommand(); cmd.Transaction = transaction; cmd.CommandText = "SELECT document FROM workspaces WHERE id=$id"; cmd.Parameters.AddWithValue("$id", id);
        var raw = cmd.ExecuteScalar() as string ?? throw new DomainError("Workspace not found.", 404);
        using var document = JsonDocument.Parse(raw);
        var version = document.RootElement.TryGetProperty("schemaVersion", out var schema) ? schema.GetInt32() : 1;
        if (version is < 1 or > WorkspaceMigrations.CurrentVersion) throw new InvalidDataException("This workspace needs a newer DISPATCH version. Its data was not changed.");
        var state = JsonSerializer.Deserialize<Workspace>(raw, Json) ?? throw new InvalidDataException("Invalid workspace data.");
        if (version < WorkspaceMigrations.CurrentVersion)
        {
            using var backup = db.CreateCommand(); backup.Transaction = transaction;
            backup.CommandText = "INSERT OR IGNORE INTO workspace_migrations(workspace_id,from_schema,migrated_at,original_document) VALUES($id,$version,$at,$raw)";
            backup.Parameters.AddWithValue("$id", id); backup.Parameters.AddWithValue("$version", version);
            backup.Parameters.AddWithValue("$at", DateTimeOffset.UtcNow.ToString("O")); backup.Parameters.AddWithValue("$raw", raw); backup.ExecuteNonQuery();
            WorkspaceMigrations.Upgrade(state, version); state.Revision++; Write(db, state, transaction);
        }
        return state;
    }
    public T Update<T>(string id, Func<Workspace,T> change)
    {
        lock (_gate)
        {
            using var db = Open(); using var tx = db.BeginTransaction();
            var w = Read(db, id, tx); var result = change(w); w.Revision++;
            Write(db, w, tx); tx.Commit(); return result;
        }
    }
    private static void Write(SqliteConnection db, Workspace w, SqliteTransaction? transaction = null)
    {
        using var cmd = db.CreateCommand(); cmd.Transaction = transaction;
        cmd.CommandText = "INSERT INTO workspaces(id,name,revision,document) VALUES($id,$name,$revision,$document) ON CONFLICT(id) DO UPDATE SET name=$name,revision=$revision,document=$document";
        cmd.Parameters.AddWithValue("$id", w.Id); cmd.Parameters.AddWithValue("$name", w.Name);
        cmd.Parameters.AddWithValue("$revision", w.Revision); cmd.Parameters.AddWithValue("$document", JsonSerializer.Serialize(w, Json)); cmd.ExecuteNonQuery();
    }
    public T Get<T>(string key, T fallback)
    {
        lock (_gate)
        {
            using var db = Open(); using var cmd = db.CreateCommand();
            cmd.CommandText = "SELECT value FROM settings WHERE key=$key"; cmd.Parameters.AddWithValue("$key", key);
            return cmd.ExecuteScalar() is string text ? JsonSerializer.Deserialize<T>(text, Json)! : fallback;
        }
    }
    public void Set<T>(string key, T value)
    {
        lock (_gate)
        {
            using var db = Open(); using var cmd = db.CreateCommand();
            cmd.CommandText = "INSERT INTO settings(key,value) VALUES($key,$value) ON CONFLICT(key) DO UPDATE SET value=$value";
            cmd.Parameters.AddWithValue("$key", key); cmd.Parameters.AddWithValue("$value", JsonSerializer.Serialize(value, Json)); cmd.ExecuteNonQuery();
        }
    }
    public void Dispose() => _processLock.Dispose();
}
