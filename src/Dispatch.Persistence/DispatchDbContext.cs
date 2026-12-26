using Microsoft.EntityFrameworkCore;

namespace Dispatch.Persistence;

public sealed record Account(string MailboxId, string Email, bool Active);
public sealed record Setting(string Key, string Value);
public sealed record Contact(string Email, string Name, string Tags, string Notes);
public sealed record BlockedAddress(string Email);
public sealed record AccessGrant(string Id, string Name, string Hash, string Scopes, bool Live, bool Revoked);
public sealed record MailItem(string Id, string Thread, string External, string? Mid, string? Native, string Sender,
    string Recipient, string Subject, string Body, long At, string Direction, bool Safe, string State,
    string? Reference, long Imported, string Author, string? Parent);
public sealed record JobEntry(string Id, string Thread, string Origin, string Requester, int Version, string Instruction,
    long Due, long At, string Status, string Result, bool CanSend, int Attempts, string Anchor, bool Mode,
    string? EventKey, string? Draft);
public sealed record Usage(long At);
public sealed record Audit(long At, string Actor, string Action, string Detail, string? Thread, string? Task)
{
    public long Id { get; init; }
}

public abstract class DispatchDbContext(DbContextOptions options) : DbContext(options)
{
    public string MailboxId { get; internal set; } = "";
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<Setting> Settings => Set<Setting>();
    public DbSet<Contact> Contacts => Set<Contact>();
    public DbSet<BlockedAddress> Blocked => Set<BlockedAddress>();
    public DbSet<AccessGrant> Grants => Set<AccessGrant>();
    public DbSet<MailItem> Messages => Set<MailItem>();
    public DbSet<JobEntry> Jobs => Set<JobEntry>();
    public DbSet<Usage> Usage => Set<Usage>();
    public DbSet<Audit> Activity => Set<Audit>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Account>().HasKey(x => x.MailboxId);
        Scoped<Setting>("Key");
        Scoped<Contact>("Email");
        Scoped<BlockedAddress>("Email");
        Scoped<AccessGrant>("Id", "Hash");
        Scoped<MailItem>("Id", "External");
        Scoped<JobEntry>("Id", "EventKey");
        Scoped<Usage>();
        Scoped<Audit>();
        model.Entity<MailItem>().HasIndex("MailboxId", "Thread", "At", "Sequence");
        model.Entity<MailItem>().HasIndex("MailboxId", "Mid");
        model.Entity<JobEntry>().HasIndex("MailboxId", "Status", "Due");
        model.Entity<JobEntry>().HasIndex("MailboxId", "Thread", "Status");

        void Scoped<T>(params string[] keys) where T : class
        {
            var entity = model.Entity<T>();
            entity.Property<string>("MailboxId").IsRequired();
            entity.HasOne<Account>().WithMany().HasForeignKey("MailboxId");
            entity.HasQueryFilter(x => EF.Property<string>(x, "MailboxId") == MailboxId);
            if (typeof(T) != typeof(Audit))
            {
                entity.Property<long>("Sequence").ValueGeneratedOnAdd();
                entity.HasKey("Sequence");
            }
            foreach (var key in keys) entity.HasIndex("MailboxId", key).IsUnique();
        }
    }
    public override int SaveChanges()
    {
        foreach (var entry in ChangeTracker.Entries().Where(e => e.State == EntityState.Added && e.Entity is not Account))
            entry.Property("MailboxId").CurrentValue = MailboxId;
        return base.SaveChanges();
    }
}

// Separate types keep provider-specific migration histories and snapshots independent.
public sealed class SqliteContext(DbContextOptions<SqliteContext> options) : DispatchDbContext(options);
public sealed class PostgresContext(DbContextOptions<PostgresContext> options) : DispatchDbContext(options);

public sealed record DatabaseSettings(string Provider, string ConnectionString) : IDbContextFactory<DispatchDbContext>
{
    public static DatabaseSettings Local(string root) => new("SQLite",
        new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = Path.Combine(root, "dispatch.sqlite"), Pooling = false }.ToString());

    public DispatchDbContext CreateDbContext() => CreateFactory()();

    // Reuse immutable provider options within one owner. Each operation still gets an
    // independent context with its own mailbox filter and transaction.
    internal Func<DispatchDbContext> CreateFactory()
    {
        switch (Provider.ToLowerInvariant())
        {
            case "sqlite":
                var sqlite = new DbContextOptionsBuilder<SqliteContext>().UseSqlite(ConnectionString).Options;
                return () => new SqliteContext(sqlite);
            case "postgresql":
                var postgres = new DbContextOptionsBuilder<PostgresContext>().UseNpgsql(ConnectionString).Options;
                return () => new PostgresContext(postgres);
            default: throw new InvalidOperationException("Database:Provider must be SQLite or PostgreSQL.");
        }
    }
}

public sealed class SqliteDesign : Microsoft.EntityFrameworkCore.Design.IDesignTimeDbContextFactory<SqliteContext>
{
    public SqliteContext CreateDbContext(string[] args) => (SqliteContext)DatabaseSettings.Local(".").CreateDbContext();
}
public sealed class PostgresDesign : Microsoft.EntityFrameworkCore.Design.IDesignTimeDbContextFactory<PostgresContext>
{
    public PostgresContext CreateDbContext(string[] args) => (PostgresContext)new DatabaseSettings("PostgreSQL", "Host=localhost;Database=dispatch").CreateDbContext();
}
