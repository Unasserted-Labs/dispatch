namespace Dispatch.Domain;

public sealed partial class Workspace
{
    public List<ReleaseReceipt> ReleaseReceipts { get; set; } = [];
    public List<MailPolicy> MailPolicies { get; set; } = [];
}

public sealed class ReleaseReceipt : Record
{
    public string RequestDigest { get; set; } = "";
    public string CampaignId { get; set; } = "";
    public string[] DeliveryIds { get; set; } = [];
    public string Actor { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class MailPolicy : Record
{
    public bool Paused { get; set; }
    public int DailyLimit { get; set; } = 25;
    public string ReplyMode { get; set; } = "Draft";
    public string ExactQuestion { get; set; } = "";
    public string ExactAnswer { get; set; } = "";
    public string? CampaignId { get; set; }
    public string Transport { get; set; } = "";
    public string ProductDigest { get; set; } = "";
    public string Footer { get; set; } = "";
}
