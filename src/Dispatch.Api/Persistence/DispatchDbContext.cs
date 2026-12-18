using System.Text.Json;
using Dispatch.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Dispatch.Persistence;

internal sealed class Setting
{
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
}

internal sealed class CampaignRecipient
{
    public required string WorkspaceId { get; init; }
    public required string CampaignId { get; init; }
    public required string ContactId { get; init; }
    public int Position { get; set; }
}

internal sealed class DispatchDbContext(DbContextOptions<DispatchDbContext> options) : DbContext(options)
{
    public DbSet<Workspace> Workspaces => Set<Workspace>();
    public DbSet<Setting> Settings => Set<Setting>();
    private DbSet<CampaignRecipient> Recipients => Set<CampaignRecipient>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Setting>().HasKey(x => x.Key);
        var workspace = model.Entity<Workspace>();
        workspace.Property(x => x.Revision).IsConcurrencyToken();

        // RowId preserves creation order (including immutable audit and decision records).
        // All domain references include WorkspaceId, even when IDs are globally generated.
        foreach (var member in typeof(Workspace).GetProperties())
        {
            if (!member.PropertyType.IsGenericType || member.PropertyType.GetGenericTypeDefinition() != typeof(List<>))
                continue;
            var type = member.PropertyType.GenericTypeArguments[0];
            if (type == typeof(string)) continue;
            var entity = model.Entity(type);
            entity.ToTable(member.Name);
            entity.Property<long>("RowId").ValueGeneratedOnAdd();
            entity.HasKey("RowId");
            entity.Property<string>("WorkspaceId").IsRequired();
            entity.HasOne(typeof(Workspace)).WithMany(member.Name).HasForeignKey("WorkspaceId");
            entity.HasIndex("WorkspaceId", "RowId");
            if (typeof(Record).IsAssignableFrom(type))
            {
                entity.HasAlternateKey("WorkspaceId", "Id");
                entity.Property("Version").IsConcurrencyToken();
            }
        }

        void Link<T, TParent>(string property) where T : class where TParent : Record =>
            model.Entity<T>().HasOne<TParent>().WithMany()
                .HasForeignKey("WorkspaceId", property).HasPrincipalKey("WorkspaceId", "Id")
                .OnDelete(DeleteBehavior.Restrict);

        model.Entity<Contact>().Property(c => c.Email).UseCollation("NOCASE");
        model.Entity<Contact>().HasIndex("WorkspaceId", "Email").IsUnique().HasFilter("Email <> ''");
        Link<ContactRoute, Contact>("ContactId");
        model.Entity<ContactRoute>().HasIndex("WorkspaceId", "ContactId", "Kind", "Destination").IsUnique();
        model.Entity<ContactReviewDecision>().Property(x => x.Decision)
            .HasConversion(x => x.GetRawText(), x => JsonSerializer.Deserialize<JsonElement>(x, DispatchStore.Json));
        model.Ignore<ReviewEvidence>();
        var evidence = new ValueConverter<List<ReviewEvidence>, string>(
            x => JsonSerializer.Serialize(x, DispatchStore.Json),
            x => JsonSerializer.Deserialize<List<ReviewEvidence>>(x, DispatchStore.Json)!);
        var compare = new ValueComparer<List<ReviewEvidence>>(
            (x,y) => x!.SequenceEqual(y!),
            x => x.Aggregate(0, (h,v) => HashCode.Combine(h,v)),
            x => x.ToList());
        model.Entity<Contact>().Property(x => x.ReviewEvidence).HasConversion(evidence, compare);
        model.Entity<ContactReviewProposal>().Property(x => x.Evidence).HasConversion(evidence, compare);
        Link<ContactReviewDecision, Contact>("ContactId");
        Link<ContactReviewProposal, Contact>("ContactId");

        model.Entity<Campaign>().Ignore(c => c.ContactIds).Ignore(c => c.Audience);
        model.Entity<CampaignRecipient>().ToTable("CampaignRecipients")
            .HasKey(x => new { x.WorkspaceId, x.CampaignId, x.ContactId });
        Link<CampaignRecipient, Campaign>("CampaignId");
        Link<CampaignRecipient, Contact>("ContactId");
        Link<Campaign, CampaignFolder>("FolderId");
        Link<CampaignFolder, CampaignFolder>("ParentId");
        Link<SelectionDecision, Campaign>("CampaignId");
        Link<SelectionDecision, Contact>("ContactId");
        model.Entity<SelectionDecision>().HasIndex("WorkspaceId", "CampaignId", "ContactId", "RowId");
        Link<ReleaseReceipt, Campaign>("CampaignId");
        Link<MailPolicy, Campaign>("CampaignId");
        Link<Conversation, Contact>("ContactId");
        Link<Conversation, Campaign>("CampaignId");
        Link<Conversation, Conversation>("ParentThreadId");
        Link<Letter, Conversation>("ThreadId");
        Link<Draft, Conversation>("ThreadId");
        Link<Draft, Contact>("ContactId");
        Link<Draft, Campaign>("CampaignId");
        Link<ReplyJob, Conversation>("ThreadId");
        Link<Delivery, Draft>("DraftId");
        model.Entity<Delivery>().HasIndex("WorkspaceId", "DraftId", "DraftVersion")
            .IsUnique().HasFilter("State <> 'Cancelled'");
        model.Entity<Delivery>().HasIndex("WorkspaceId", "State", "DueAt");
        model.Entity<ReplyJob>().HasIndex("WorkspaceId", "State");
        model.Entity<MailboxCursor>().HasIndex("WorkspaceId", "MailboxId", "Folder").IsUnique();
        model.Entity<MailReceipt>().HasIndex("WorkspaceId", "CursorId", "Validity", "Uid").IsUnique();
        Link<MailReceipt, MailboxCursor>("CursorId");

        Link<InventoryBatch, Product>("ProductId");
        Link<InventoryAsset, InventoryBatch>("BatchId");
        Link<InventoryAsset, Draft>("DraftId");
        model.Entity<InventoryAsset>().HasIndex("WorkspaceId", "Fingerprint").IsUnique();
        model.Entity<InventoryAsset>().HasIndex("WorkspaceId", "DraftId").IsUnique();

        Link<ProductRevision, Product>("ProductId");
        Link<Campaign, Product>("ProductId");
        Link<Draft, Product>("ProductId");
        Link<Draft, ContentSample>("ContentId");
        Link<CreatorChannel, Contact>("ContactId");
        Link<ContentSample, CreatorChannel>("ChannelId");
        Link<Observation, ContentSample>("ContentId");
        Link<PreparationRun, Campaign>("CampaignId");
        Link<CoverageRecord, Contact>("ContactId");
        Link<CoverageRecord, Campaign>("CampaignId");
        Link<AttributionImport, Campaign>("CampaignId");
        model.Entity<PreparationRun>().HasIndex("WorkspaceId", "RequestId").IsUnique();
        model.Entity<CreatorChannel>().HasIndex("WorkspaceId", "Url").IsUnique();
        model.Entity<ContentSample>().HasIndex("WorkspaceId", "ChannelId", "Url").IsUnique();
        model.Entity<ProductRevision>().HasIndex("WorkspaceId", "ProductId", "Number").IsUnique();
        model.Entity<AttributionImport>().HasIndex("WorkspaceId", "CampaignId", "Day").IsUnique();
        model.Entity<CoverageRecord>().HasIndex("WorkspaceId", "Url").IsUnique();
    }

    private readonly Dictionary<(string Campaign, string Contact), CampaignRecipient> _members = [];

    public Workspace LoadWorkspace(string id)
    {
        var w = Workspaces.SingleOrDefault(x => x.Id == id) ?? throw new DomainError("Workspace not found.", 404);
        foreach (var collection in Entry(w).Collections)
        {
            // Loading through the navigation binds the query to this workspace.
            collection.Query().Cast<object>().OrderBy(x => EF.Property<long>(x, "RowId")).Load();
        }
        foreach (var link in Recipients.Where(x => x.WorkspaceId == id).OrderBy(x => x.Position))
            _members.Add((link.CampaignId, link.ContactId), link);
        var byCampaign = _members.Values.ToLookup(x => x.CampaignId, x => x.ContactId);
        foreach (var campaign in w.Campaigns)
        {
            campaign.ContactIds = byCampaign[campaign.Id].ToArray();
            campaign.Audience = [.. campaign.ContactIds];
        }
        foreach (var route in w.ContactRoutes.Where(r => r.Kind == "Email" && r.Status != "Observed"))
        {
            var contact = w.Contacts.FirstOrDefault(c => c.Id == route.ContactId && c.Email == route.Destination);
            if (contact != null) contact.RouteHold = true;
        }
        foreach (var proposal in w.ContactReviewProposals.Where(p => p.Status == "Pending" && p.Restrictive))
        {
            var contact = w.Contacts.FirstOrDefault(c => c.Id == proposal.ContactId && c.Email == proposal.Email);
            if (contact != null) contact.EvidenceHold = true;
        }
        return w;
    }

    public void SyncRecipients(Workspace workspace)
    {
        foreach (var campaign in workspace.Campaigns)
        {
            for (int i = 0; i < campaign.ContactIds.Length; i++)
            {
                var id = campaign.ContactIds[i];
                if (_members.Remove((campaign.Id, id), out var existing)) existing.Position = i;
                else Recipients.Add(new() {
                    WorkspaceId = workspace.Id, CampaignId = campaign.Id, ContactId = id, Position = i
                });
            }
        }
        Recipients.RemoveRange(_members.Values);
    }
}

// The migration tooling must not run Program, open an owner session or start workers.
internal sealed class DispatchDesignTimeFactory : Microsoft.EntityFrameworkCore.Design.IDesignTimeDbContextFactory<DispatchDbContext>
{
    public DispatchDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<DispatchDbContext>().UseSqlite("Data Source=:memory:").Options);
}
