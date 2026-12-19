using System.Text.Json;
using Dispatch.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Dispatch.Persistence;

/// <summary>
/// One local process owns the database. Each command gets its own short-lived tracking
/// context. The caller mutates the domain graph, and only changed rows are persisted.
/// Network calls must remain outside Update.
/// </summary>
public sealed class DispatchStore : IDisposable
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly object _gate = new();
    private readonly DbContextOptions<DispatchDbContext> _options;
    private readonly FileStream _processLock;
    public string DataDirectory { get; }

    private void BackupBeforeUpgrade(DispatchDbContext db)
    {
        var folder = Path.Combine(DataDirectory, "backups");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"pre-upgrade-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.db");
        var temporary = path + ".partial";
        try
        {
            var source = (SqliteConnection)db.Database.GetDbConnection();
            using (var backup = new SqliteConnection(new SqliteConnectionStringBuilder {
                DataSource = temporary, Pooling = false
            }.ToString()))
            {
                backup.Open();
                source.BackupDatabase(backup);
                using var check = backup.CreateCommand();
                check.CommandText = "PRAGMA integrity_check";
                if (check.ExecuteScalar() as string != "ok") throw new InvalidDataException("Backup integrity check failed.");
                check.CommandText = "PRAGMA foreign_key_check";
                if (check.ExecuteScalar() != null) throw new InvalidDataException("Backup has broken references.");
            }
            File.Move(temporary, path);
        }
        catch (Exception error)
        {
            throw new InvalidOperationException("Could not verify the pre-upgrade backup. Migration stopped.", error);
        }
        finally { File.Delete(temporary); }
    }

    public DispatchStore(string directory)
    {
        DataDirectory = Path.GetFullPath(directory);
        Directory.CreateDirectory(DataDirectory);
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(DataDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        try
        {
            _processLock = new FileStream(Path.Combine(DataDirectory, "dispatch.lock"), FileMode.OpenOrCreate,
                FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException)
        {
            throw new InvalidOperationException("Another DISPATCH process is using this data directory.");
        }

        try
        {
            var connection = new SqliteConnectionStringBuilder {
                DataSource = Path.Combine(DataDirectory, "dispatch-v2.db"),
                ForeignKeys = true
            };
            _options = new DbContextOptionsBuilder<DispatchDbContext>()
                .UseSqlite(connection.ToString()).Options;
            using var db = Open();
            if (File.Exists(connection.DataSource) && new FileInfo(connection.DataSource).Length > 0 &&
                db.Database.GetPendingMigrations().Any())
                BackupBeforeUpgrade(db);
            db.Database.ExecuteSqlRaw("PRAGMA journal_mode=WAL");
            db.Database.Migrate();
        }
        catch
        {
            _processLock.Dispose();
            throw;
        }
    }

    private DispatchDbContext Open()
    {
        var db = new DispatchDbContext(_options);
        try
        {
            db.Database.OpenConnection();
            db.Database.ExecuteSqlRaw("PRAGMA synchronous=FULL");
            return db;
        }
        catch
        {
            db.Dispose();
            throw;
        }
    }

    public List<WorkspaceHeader> List() => Headers(_ => true);

    // Avoid materializing every contact and message on idle worker ticks. Claims and
    // eligibility are still rechecked inside Update when a queue has pending work.
    public List<WorkspaceHeader> WorkspacesWithQueuedDeliveries() =>
        Headers(w => w.Deliveries.Any(d => d.State == "Queued"));

    public List<WorkspaceHeader> WorkspacesWithPendingReplies() =>
        Headers(w => w.ReplyJobs.Any(j => j.State == "Pending"));

    private List<WorkspaceHeader> Headers(System.Linq.Expressions.Expression<Func<Workspace, bool>> filter)
    {
        lock (_gate)
        {
            using var db = Open();
            return db.Workspaces.Where(filter).OrderBy(w => w.Name)
                .Select(w => new WorkspaceHeader(w.Id, w.Name, w.Revision)).ToList();
        }
    }

    public Workspace Create(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 120)
            throw new DomainError("A workspace name of 1–120 characters is required.");
        lock (_gate)
        {
            var w = new Workspace { Name = name.Trim() };
            using var db = Open();
            db.Workspaces.Add(w);
            db.SaveChanges();
            return w;
        }
    }

    public Workspace Read(string id)
    {
        lock (_gate)
        {
            using var db = Open();
            return db.LoadWorkspace(id);
        }
    }

    public T Update<T>(string id, Func<Workspace,T> change)
    {
        lock (_gate)
        {
            using var db = Open();
            using var tx = db.Database.BeginTransaction();
            var workspace = db.LoadWorkspace(id);
            var result = change(workspace);
            workspace.Revision++;
            db.SyncRecipients(workspace);
            try
            {
                db.SaveChanges();
                tx.Commit();
            }
            catch (DbUpdateConcurrencyException)
            {
                throw new DomainError("A record was modified. Refresh and review your changes.", 409);
            }
            catch (DbUpdateException ex) when (ex.InnerException is SqliteException { SqliteErrorCode: 19 })
            {
                throw new DomainError("A duplicate or invalid relationship prevented the update.", 409);
            }
            return result;
        }
    }

    public T Get<T>(string key, T fallback)
    {
        lock (_gate)
        {
            using var db = Open();
            var setting = db.Settings.Find(key);
            return setting is null ? fallback : JsonSerializer.Deserialize<T>(setting.Value, Json)!;
        }
    }

    public void Set<T>(string key, T value) => SetMany((key, value!));

    public void SetMany(params (string Key, object Value)[] values)
    {
        lock (_gate)
        {
            using var db = Open();
            foreach (var (key, value) in values)
            {
                var setting = db.Settings.Find(key) ?? db.Settings.Add(new Setting { Key = key }).Entity;
                setting.Value = JsonSerializer.Serialize(value, Json);
            }
            db.SaveChanges();
        }
    }

    public void Dispose() => _processLock.Dispose();
}
