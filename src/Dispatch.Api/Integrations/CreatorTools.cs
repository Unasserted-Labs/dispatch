using System.ComponentModel;
using ModelContextProtocol.Server;

namespace Dispatch.Integrations;

public record CreatorInput(string Name, string? Email = null, string? ChannelUrl = null, string? Platform = null,
    string? Language = null, string? Region = null, string[]? Sources = null, string? Id = null, int? Version = null);
public record RouteInput(string ContactId, string Kind, string Destination, string Source, string Status = "Observed",
    string? Notes = null, int? Version = null);
public record PickInput(string ContactId, string Choice, string Reason, string[] Evidence);

[McpServerToolType]
public sealed class CreatorTools(AgentBridge bridge)
{
    [McpServerTool, Description("Suggest a workspace name and instructions using get_brief revision. Only the owner can apply them in Settings.")]
    public Task<string> propose_workspace(string name, string instructions, long revision, CancellationToken ct) =>
        bridge.PerformObject("propose_workspace", new { name, instructions, revision }, ct);

    [McpServerTool, Description("Create a new unapproved product from public store facts. Owner reviews it in Products.")]
    public Task<string> create_product_draft(string name, string storeUrl, string facts, string[] languages, string[] assets, CancellationToken ct) =>
        bridge.PerformObject("create_product_draft", new { name, storeUrl, facts, languages, assets }, ct);

    [McpServerTool, Description("Import up to 200 creators. Provide email or platform and canonical channelUrl. Supply id and version for edits.")]
    public Task<string> upsert_contacts(CreatorInput[] items, CancellationToken ct) =>
        bridge.PerformObject("upsert_contacts", new { items }, ct);

    [McpServerTool, Description("Record current Email or manual Form, WeChat, QQ, PlatformMessage, Agency or Other routes. Use Uncertain for unreachable sources. Never sends.")]
    public Task<string> save_contact_routes(RouteInput[] items, CancellationToken ct) =>
        bridge.PerformObject("save_contact_routes", new { items }, ct);

    [McpServerTool, Description("Record Selected, Reserve, Declined or Candidate with reason and evidence URLs under explicit campaign delegation.")]
    public Task<string> select_creators(string campaignId, int version, PickInput[] items, CancellationToken ct) =>
        bridge.PerformObject("select_creators", new { campaignId, version, items }, ct);

    [McpServerTool, Description("Summarize selection and exceptions. Optional 25-row pages by offset. Filter All, Email, Manual or Unresolved.")]
    public Task<string> campaign_decisions(string campaignId, bool includeRows = false, bool includeEvidence = false,
        int offset = 0, string route = "All", CancellationToken ct = default) =>
        bridge.PerformObject("campaign_decisions", new { campaignId, includeRows, includeEvidence, offset, route }, ct);

    [McpServerTool, Description("Preview planning campaign union and preserved instructions. Only the owner can apply the merge.")]
    public Task<string> preview_merge(string sourceId, string targetId, CancellationToken ct) =>
        bridge.PerformObject("preview_merge", new { sourceId, targetId }, ct);

    [McpServerTool, Description("Replace explicit candidate membership with the complete array. Does not override decisions. Omitted drafts detach.")]
    public Task<string> replace_campaign_contacts(string campaignId, int version, string[] contactIds, CancellationToken ct) =>
        bridge.PerformObject("replace_campaign_contacts", new { campaignId, version, contactIds }, ct);
}
