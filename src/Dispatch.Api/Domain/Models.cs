namespace Dispatch.Domain;

public sealed class Workspace
{
    public int SchemaVersion { get; set; } = 1;
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "My workspace";
    public string Instructions { get; set; } = "";
    public long Revision { get; set; }
    public List<Contact> Contacts { get; set; } = [];
    public List<ContactGroup> Groups { get; set; } = [];
    public List<Campaign> Campaigns { get; set; } = [];
    public List<Conversation> Threads { get; set; } = [];
    public List<Letter> Messages { get; set; } = [];
    public List<Draft> Drafts { get; set; } = [];
    public List<Delivery> Deliveries { get; set; } = [];
    public List<InboxItem> Quarantine { get; set; } = [];
    public List<ReplyJob> ReplyJobs { get; set; } = [];
    public List<AuditEntry> Audit { get; set; } = [];
}
public abstract class Record
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public int Version { get; set; } = 1;
}
public sealed class Contact : Record
{
    public string Name { get; set; } = "";
    public string Email { get; set; } = "";
    public string Language { get; set; } = "en";
    public string Region { get; set; } = "";
    public string[] Tags { get; set; } = [];
    public string[] Genres { get; set; } = [];
    public string Summary { get; set; } = "";
    public string RelationshipNotes { get; set; } = "";
    public string[] Sources { get; set; } = [];
    public string ContactBasis { get; set; } = "Unknown";
    public string BasisNote { get; set; } = "";
    public bool Suppressed { get; set; }
}
public sealed class ContactGroup : Record
{
    public string Name { get; set; } = "";
    public string Region { get; set; } = "";
    public string Language { get; set; } = "";
    public string[] Tags { get; set; } = [];
    public string[] Genres { get; set; } = [];
    public string[] ContactIds { get; set; } = [];
}
public sealed class Campaign : Record
{
    public string Name { get; set; } = "";
    public string Instructions { get; set; } = "";
    public string GroupId { get; set; } = "";
    public string SubjectTemplate { get; set; } = "";
    public string BodyTemplate { get; set; } = "";
    public string[] Audience { get; set; } = [];
    public string State { get; set; } = "Planning";
}
public sealed class Conversation : Record
{
    public string ContactId { get; set; } = "";
    public string? CampaignId { get; set; }
    public string? ParentThreadId { get; set; }
    public string Subject { get; set; } = "";
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
public sealed class Letter : Record
{
    public string ThreadId { get; set; } = "";
    public string Direction { get; set; } = "Inbound";
    public string Subject { get; set; } = "";
    public string Body { get; set; } = "";
    public string From { get; set; } = "";
    public string To { get; set; } = "";
    public string MessageId { get; set; } = "";
    public string? InReplyTo { get; set; }
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
    public bool Automatic { get; set; }
    public bool Simulated { get; set; }
}
public sealed class Draft : Record
{
    public string ThreadId { get; set; } = "";
    public string ContactId { get; set; } = "";
    public string? CampaignId { get; set; }
    public string To { get; set; } = "";
    public string Subject { get; set; } = "";
    public string Body { get; set; } = "";
    public string Origin { get; set; } = "Manual";
    public string State { get; set; } = "Draft";
    public int ContextVersion { get; set; }
    public string? ApprovedHash { get; set; }
    public string? ApprovedBy { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public DateTimeOffset? NotBefore { get; set; }
}
public sealed class Delivery : Record
{
    public string DraftId { get; set; } = "";
    public int DraftVersion { get; set; }
    public string ApprovedHash { get; set; } = "";
    public string State { get; set; } = "Queued";
    public DateTimeOffset DueAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? CompletedAt { get; set; }
    public string Detail { get; set; } = "";
}
public sealed class InboxItem : Record
{
    public string ExternalId { get; set; } = "";
    public string MessageId { get; set; } = "";
    public string From { get; set; } = "";
    public string To { get; set; } = "";
    public string Subject { get; set; } = "";
    public string Body { get; set; } = "";
    public string? InReplyTo { get; set; }
    public string[] References { get; set; } = [];
    public bool Automatic { get; set; }
    public bool Simulated { get; set; }
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
    public string Reason { get; set; } = "";
}
public sealed class ReplyJob : Record
{
    public string ThreadId { get; set; } = "";
    public int ContextVersion { get; set; }
    public string State { get; set; } = "Pending";
    public string Detail { get; set; } = "";
}
public sealed record AuditEntry(DateTimeOffset At, string Actor, string Action, string EntityId);
public sealed record WorkspaceHeader(string Id, string Name, long Revision);
public sealed record Access(string Actor, string? WorkspaceId, bool Owner, bool CanWrite);
public sealed record Grant(string Id, string Name, string WorkspaceId, string TokenHash, bool CanWrite, bool Revoked);
public sealed record AppSettings(string AiProvider = "Demo", string Model = "", string MailboxWorkspace = "");
public sealed class DomainError(string message, int status = 400) : Exception(message)
{
    public int Status { get; } = status;
}
