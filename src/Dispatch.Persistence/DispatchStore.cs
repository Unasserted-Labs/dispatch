using System.Text.Json;
using Dispatch.Domain;
using Microsoft.EntityFrameworkCore;
using static Dispatch.Domain.Rules;

namespace Dispatch.Persistence;

// Mailbox serializes operations. Only synchronous groups of writes share a transaction.
// Never keep a DbContext alive across a model call or a mail provider request.
public sealed class DispatchStore : IDisposable
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    readonly Func<DispatchDbContext> createContext;
    DispatchDbContext? current;
    public string MailboxId { get; }
    public string Address { get; }
    public bool CreatedAccount { get; }

    public DispatchStore(string directory, string id, string address) : this(DatabaseSettings.Local(directory), id, address) { }
    public DispatchStore(DatabaseSettings settings, string? id = null, string? address = null, bool activate = true)
        : this(settings.CreateFactory(), id, address, activate, migrate: true) { }

    // The owner has already migrated this exact database under its exclusive lease.
    // Independent owners and subsequent launches still run the migration check.
    public DispatchStore OpenAccount(string id, string? address = null, bool activate = true) =>
        new(createContext, id, address, activate, migrate: false);

    DispatchStore(Func<DispatchDbContext> createContext, string? id, string? address, bool activate, bool migrate)
    {
        this.createContext = createContext;
        using var db = createContext();
        if (migrate) db.Database.Migrate();
        using var tx = db.Database.BeginTransaction();
        var account = id == null ? db.Accounts.SingleOrDefault(x => x.Active) : db.Accounts.SingleOrDefault(x => x.MailboxId == id);
        if (account is null && id != null && address == null) throw new DomainError("Mailbox not found.", 404);
        if (account is null || (activate && !account.Active))
        {
            db.Accounts.Where(x => x.Active).ExecuteUpdate(s => s.SetProperty(x => x.Active, false));
            if (account == null)
            {
                CreatedAccount = true;
                account = new Account(id ?? Id(), Email(address ?? "local@example.invalid"), true);
                db.Add(account);
                db.SaveChanges();
            }
            else db.Accounts.Where(x => x.MailboxId == account.MailboxId).ExecuteUpdate(s => s.SetProperty(x => x.Active, true));
        }
        MailboxId = db.MailboxId = account.MailboxId;
        Address = account.Email;
        if (!CreatedAccount) Recover(db);
        tx.Commit();
    }

    static void Recover(DispatchDbContext db)
    {
        db.Messages.Where(x => x.State == "Submitting").ExecuteUpdate(s => s.SetProperty(x => x.State, "Unknown"));
        foreach (var job in db.Jobs.Where(x => x.Status == "Running").ToArray())
        {
            var delivery = db.Messages.SingleOrDefault(x => x.Id == job.Draft && x.Direction == "sent");
            db.Jobs.Where(x => x.Id == job.Id).ExecuteUpdate(s => s.SetProperty(x => x.Status, delivery == null ? "Cancelled" : delivery.State)
                .SetProperty(x => x.Result, "Interrupted. Review the conversation and delivery state.").SetProperty(x => x.Instruction, ""));
        }
    }

    public void Activate() => Atomic(() =>
    {
        Use(c => c.Accounts.Where(a => a.Active).ExecuteUpdate(s => s.SetProperty(a=>a.Active,false)));
        Use(c => c.Accounts.Where(a => a.MailboxId==MailboxId).ExecuteUpdate(s => s.SetProperty(a=>a.Active,true)));
    });

    public void Dispose() => current?.Dispose();

    public T Use<T>(Func<DispatchDbContext, T> action)
    {
        if (current != null) return action(current);
        using var db = createContext();
        db.MailboxId = MailboxId;
        return action(db);
    }

    public void Atomic(Action work)
    {
        if (current != null) { work(); return; }
        Use(db =>
        {
            using var tx = db.Database.BeginTransaction();
            current = db;
            try { work(); tx.Commit(); }
            finally { current = null; }
            return true;
        });
    }

    public void Insert<T>(T item) where T : class => Use(db =>
    {
        db.Add(item);
        var count = db.SaveChanges();
        db.ChangeTracker.Clear();
        return count;
    });

    public T Get<T>(string key, T fallback) => Use(db => db.Settings.SingleOrDefault(s => s.Key == key)) is { } row
        ? JsonSerializer.Deserialize<T>(row.Value, Json)! : fallback;
    public void Set<T>(string key, T value)
    {
        var data = JsonSerializer.Serialize(value, Json);
        if (Use(db => db.Settings.Where(s => s.Key == key).ExecuteUpdate(u => u.SetProperty(s => s.Value, data))) == 0)
            Insert(new Setting(key, data));
    }
    public void Log(string actor, string action, string detail, string? thread = null, string? task = null) =>
        Insert(new Audit(Now, actor, action, detail, thread, task));
}
