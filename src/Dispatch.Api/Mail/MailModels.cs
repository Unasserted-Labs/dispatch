namespace Dispatch.Domain;

public sealed partial class Workspace
{
    public List<MailboxCursor> MailboxCursors { get; set; } = [];
    public List<MailReceipt> MailReceipts { get; set; } = [];
}

// The record IDs are deterministic from account, folder and (for receipts) validity and UID.
public sealed class MailboxCursor : Record
{
    public string MailboxId { get; set; } = "";
    public string Folder { get; set; } = "";
    public long Validity { get; set; }
    public long LastUid { get; set; }
    public long ReplayThrough { get; set; }
    public DateTimeOffset CheckedAt { get; set; }
}
public sealed class MailReceipt : Record
{
    public string CursorId { get; set; } = "";
    public long Validity { get; set; }
    public long Uid { get; set; }
    public string MessageId { get; set; } = "";
    public DateTimeOffset ImportedAt { get; set; } = DateTimeOffset.UtcNow;
}
public sealed partial class InboxItem
{
    public string Direction { get; set; } = "Inbound";
    public string MailboxId { get; set; } = "";
    public string ReplyTo { get; set; } = "";
    public string[] AttachmentTypes { get; set; } = [];
    public bool Historical { get; set; }
    public string BounceRecipient { get; set; } = "";
}
public sealed partial class Letter
{
    public string MailboxId { get; set; } = "";
    public string[] References { get; set; } = [];
    public string[] AttachmentTypes { get; set; } = [];
    public DateTimeOffset ImportedAt { get; set; } = DateTimeOffset.UtcNow;
    public bool NeedsDecision { get; set; }
    public string Intent { get; set; } = "";
}
