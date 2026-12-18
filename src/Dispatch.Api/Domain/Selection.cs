namespace Dispatch.Domain;

public sealed partial class Workspace
{
    public List<SelectionDecision> SelectionHistory { get; set; } = [];
    public SelectionDecision? Decision(string campaign, string contact) =>
        SelectionHistory.LastOrDefault(x => x.CampaignId == campaign && x.ContactId == contact);
}

public sealed partial class Campaign
{
    public string? SelectionGrantId { get; set; }
}

// Append-only. A later decision (including a return to Candidate) replaces the current view.
public sealed class SelectionDecision : Record
{
    public string CampaignId { get; set; } = "";
    public string ContactId { get; set; } = "";
    public string Choice { get; set; } = "";
    public string Reason { get; set; } = "";
    public string[] Evidence { get; set; } = [];
    public string Actor { get; set; } = "";
    public string? GrantId { get; set; }
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
}
