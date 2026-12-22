using System.Text.Json;
using Dispatch.Domain;
using Microsoft.Data.Sqlite;
using static Dispatch.Domain.Rules;

namespace Dispatch.Persistence;

// The active mailbox has its own SQLite file, including settings, jobs, credentials and grants.
// Operations are serialized by the application, with no transaction held while waiting on a network.
public sealed class DispatchStore : IDisposable
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    readonly SqliteConnection db;
    SqliteTransaction? transaction;
    public string MailboxId { get; }
    public string Address { get; }
    public DispatchStore(string directory, string id, string? address = null)
    {
        if (!Guid.TryParseExact(id, "N", out _)) throw new DomainError("Invalid mailbox.");
        MailboxId = id;
        var path = Path.Combine(directory, id + ".sqlite");
        if (address == null && !File.Exists(path)) throw new DomainError("Mailbox not found.", 404);
        db = new(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        db.Open();
        Run("""
            PRAGMA journal_mode=WAL;
            PRAGMA secure_delete=ON;
            CREATE TABLE IF NOT EXISTS settings(key TEXT PRIMARY KEY, value TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS messages(
              id TEXT PRIMARY KEY, thread TEXT NOT NULL, external TEXT NOT NULL UNIQUE, mid TEXT,
              native TEXT, sender TEXT NOT NULL, recipient TEXT NOT NULL, subject TEXT NOT NULL, body TEXT NOT NULL,
              at INTEGER NOT NULL, direction TEXT NOT NULL, safe INTEGER NOT NULL, state TEXT NOT NULL,
              reference TEXT, imported INTEGER NOT NULL, author TEXT NOT NULL DEFAULT 'mail', parent TEXT);
            CREATE INDEX IF NOT EXISTS chronology ON messages(thread,at DESC);
            CREATE INDEX IF NOT EXISTS rfc ON messages(mid);
            CREATE INDEX IF NOT EXISTS nativeThreads ON messages(native);
            CREATE TABLE IF NOT EXISTS jobs(
                id TEXT PRIMARY KEY, thread TEXT, origin TEXT, requester TEXT, version INTEGER,
                instruction TEXT, due INTEGER, at INTEGER, status TEXT, result TEXT, canSend INTEGER,
                attempts INTEGER, anchor TEXT, mode INTEGER, eventKey TEXT UNIQUE, draft TEXT);
            CREATE INDEX IF NOT EXISTS dueJobs ON jobs(status,due);
            CREATE INDEX IF NOT EXISTS relatedJobs ON jobs(thread,status);
            CREATE TABLE IF NOT EXISTS usage(at INTEGER);
            CREATE TABLE IF NOT EXISTS grants(id TEXT PRIMARY KEY,name TEXT,hash TEXT UNIQUE,scopes TEXT,live INTEGER,revoked INTEGER);
            CREATE TABLE IF NOT EXISTS blocked(email TEXT PRIMARY KEY);
            CREATE TABLE IF NOT EXISTS contacts(email TEXT PRIMARY KEY,name TEXT,tags TEXT,notes TEXT);
            CREATE TABLE IF NOT EXISTS activity(id INTEGER PRIMARY KEY, at INTEGER, actor TEXT, action TEXT, detail TEXT, thread TEXT, task TEXT);
            """);
        Atomic(() =>
        {
            Run("UPDATE messages SET state='Unknown' WHERE state='Submitting'");
            Run("""
                UPDATE jobs SET status=(SELECT state FROM messages WHERE id=jobs.draft),
                    result='Recovered submission. Review the delivery state.',instruction=''
                WHERE status='Running' AND draft IN (SELECT id FROM messages WHERE direction='sent')
                """);
            Run("UPDATE jobs SET status='Cancelled',instruction='',result='Interrupted. Review the thread before assigning again.' WHERE status='Running'");
        });
        if (address != null) Set("address", Email(address));
        Address = Get("address", "");
    }
    public void Dispose() => db.Dispose();
    SqliteCommand Command(string sql, params object?[] values)
    {
        var cmd = db.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = sql;
        for (var i = 0; i < values.Length; i++) cmd.Parameters.AddWithValue("$" + i, values[i] ?? DBNull.Value);
        return cmd;
    }
    public int Run(string sql, params object?[] values)
    {
        using var cmd = Command(sql, values);
        return cmd.ExecuteNonQuery();
    }
    public object? Scalar(string sql, params object?[] values)
    {
        using var cmd = Command(sql, values);
        return cmd.ExecuteScalar();
    }
    public List<Dictionary<string, object?>> Rows(string sql, params object?[] values)
    {
        using var cmd = Command(sql, values);
        using var reader = cmd.ExecuteReader();
        List<Dictionary<string, object?>> rows = [];
        while (reader.Read())
        {
            var row = new Dictionary<string, object?>();
            for (int i = 0; i < reader.FieldCount; i++)
                row[reader.GetName(i)] = reader.IsDBNull(i) ? null : reader.GetValue(i);
            rows.Add(row);
        }
        return rows;
    }
    public void Atomic(Action work)
    {
        if (transaction != null) { work(); return; }
        using var tx = db.BeginTransaction();
        transaction = tx;
        try { work(); tx.Commit(); }
        finally { transaction = null; }
    }
    public T Get<T>(string key, T fallback) => Scalar("SELECT value FROM settings WHERE key=$0", key) is string data
        ? JsonSerializer.Deserialize<T>(data, Json)! : fallback;
    public void Set<T>(string key, T value) =>
        Run("INSERT OR REPLACE INTO settings VALUES($0,$1)", key, JsonSerializer.Serialize(value, Json));
    public void Log(string actor, string action, string detail, string? thread = null, string? task = null) =>
        Run("INSERT INTO activity(at,actor,action,detail,thread,task) VALUES($0,$1,$2,$3,$4,$5)", Now, actor, action, detail, thread, task);
}
