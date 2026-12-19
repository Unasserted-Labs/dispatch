using System.ComponentModel;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Dispatch.Domain;
using ModelContextProtocol.Server;

namespace Dispatch.Integrations;

public static class DispatchMcp
{
    public static object Capabilities()
    {
        var types = new[] { typeof(DispatchTools), typeof(OutreachTools), typeof(MailboxTools), typeof(CreatorTools) };
        var tools = types.SelectMany(t => t.GetMethods()).Where(m => m.IsDefined(typeof(McpServerToolAttribute), false))
            .Select(m => m.Name).Order().ToArray();
        var assembly = typeof(DispatchMcp).Assembly;
        return new { build = assembly.ManifestModule.ModuleVersionId, version = assembly.GetName().Version, count = tools.Length, tools };
    }

    public static async Task Run(string[] args)
    {
        var builder = Host.CreateApplicationBuilder(args.Where(a => a != "--mcp").ToArray());
        builder.Logging.ClearProviders(); builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);
        builder.Services.AddSingleton<AgentBridge>();
        builder.Services.AddMcpServer().WithStdioServerTransport().WithTools<DispatchTools>().WithTools<OutreachTools>().WithTools<MailboxTools>().WithTools<CreatorTools>();
        await builder.Build().RunAsync();
    }
}
public sealed class AgentBridge : IDisposable
{
    private readonly HttpClient _http;
    public AgentBridge()
    {
        var url = Environment.GetEnvironmentVariable("DISPATCH_URL") ?? "http://127.0.0.1:5288";
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Host != "127.0.0.1" || uri.Scheme != "http" || uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0) throw new InvalidOperationException("DISPATCH_URL must be a loopback HTTP address using 127.0.0.1.");
        var token = Environment.GetEnvironmentVariable("DISPATCH_AGENT_TOKEN");
        if (string.IsNullOrWhiteSpace(token)) throw new InvalidOperationException("Create a connection in DISPATCH Settings and set DISPATCH_AGENT_TOKEN.");
        _http = new(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = uri, Timeout = TimeSpan.FromSeconds(30) };
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }
    public async Task<string> Read(string path, CancellationToken ct)
    {
        using var response = await _http.GetAsync(path, ct); return await Result(response, ct);
    }
    public async Task<string> Perform(string operation, string inputJson, CancellationToken ct)
    {
        if (inputJson.Length > 100000) throw new ArgumentException("Summarize research before importing; input is limited to 100,000 characters.");
        using var data = JsonDocument.Parse(inputJson);
        if (data.RootElement.ValueKind != JsonValueKind.Object) throw new ArgumentException("inputJson must contain a JSON object.");
        using var request = new StringContent(JsonSerializer.Serialize(new { operation, input = data.RootElement }), Encoding.UTF8, "application/json");
        using var response = await _http.PostAsync("/agent/action", request, ct); return await Result(response, ct);
    }
    public Task<string> PerformObject(string operation, object input, CancellationToken ct) => Perform(operation,
        JsonSerializer.Serialize(input, new JsonSerializerOptions(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull }), ct);
    private static async Task<string> Result(HttpResponseMessage response, CancellationToken ct)
    {
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode) throw new InvalidOperationException($"DISPATCH rejected the request ({(int)response.StatusCode}): {body}");
        return body;
    }
    public void Dispose() => _http.Dispose();
}
[McpServerToolType]
public sealed class DispatchTools(AgentBridge bridge)
{
    [McpServerTool, Description("Discover this connection's workspace, allowed preparation operations, and input schemas. Never grants send or approval permission.")]
    public async Task<string> list_dispatch_actions(CancellationToken cancellationToken)
    {
        var data = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(await bridge.Read("/agent/catalog", cancellationToken))!;
        data["bridge"] = JsonSerializer.SerializeToElement(DispatchMcp.Capabilities());
        return JsonSerializer.Serialize(data);
    }

    [McpServerTool, Description("Perform a read or preparation operation in the connection's workspace. Use summarized research plus source URLs, never a raw research corpus. Agents cannot approve, send, modify permission, or access credentials. Supply inputJson as a JSON object; use the catalog for fields and required versions.")]
    public Task<string> perform_dispatch_action(string operation, string inputJson, CancellationToken cancellationToken) => bridge.Perform(operation, inputJson, cancellationToken);

    [McpServerTool, Description("Search contacts in this connection's workspace using an optional saved filter, text and composite tags. Preparation includes unreviewed people; a public address is not outreach authorization. Returns a bounded page with total and nextOffset.")]
    public Task<string> search_contacts(string? query = null, string? filterId = null, string[]? tagsAll = null, string[]? tagsAny = null,
        string[]? tagsNone = null, string[]? regions = null, string[]? languages = null, string[]? outreachAuthorizations = null,
        int offset = 0, int limit = 100, CancellationToken cancellationToken = default) => bridge.PerformObject("search_contacts",
            new { query, filterId, tagsAll, tagsAny, tagsNone, regions, languages, outreachAuthorizations, offset, limit }, cancellationToken);

    [McpServerTool, Description("Propose evidence about a contact address, submission preferences and restrictions for human review. Never changes owner authorization, suppression, approved facts or contact notes. Requires the current contact version. Address values: Unverified, Verified, Invalid. Preference values: Unknown, OpenToPitches, OptInOnly, NoPitches.")]
    public Task<string> propose_contact_review(string contactId, int version, string addressStatus, string submissionPreference,
        ReviewEvidence[] evidence, string summary, string submissionRestrictions = "", CancellationToken cancellationToken = default) =>
        bridge.PerformObject("propose_contact_review", new { contactId, version, addressStatus, submissionPreference, evidence, summary, submissionRestrictions }, cancellationToken);

    [McpServerTool, Description("Add explicit contacts to an unreleased campaign, including unreviewed candidates. Requires the current campaign version. Does not approve contacts, create sends or alter existing personalized drafts.")]
    public Task<string> add_campaign_contacts(string campaignId, int version, string[] contactIds, CancellationToken cancellationToken) =>
        bridge.PerformObject("add_campaign_contacts", new { campaignId, version, contactIds }, cancellationToken);

    [McpServerTool, Description("Remove explicit contacts from an unreleased campaign. Existing drafts and notes are preserved and detached. Released audiences and conversations with protected history cannot be reassigned.")]
    public Task<string> remove_campaign_contacts(string campaignId, int version, string[] contactIds, CancellationToken cancellationToken) =>
        bridge.PerformObject("remove_campaign_contacts", new { campaignId, version, contactIds }, cancellationToken);

    [McpServerTool, Description("Prepare or explicitly attach personalized drafts to an unreleased campaign in one atomic batch. Existing attachments require id, version and matching contactId. Omit content fields to preserve original text and approval. New entries use contactId and optional subject/body. Never infer an unassigned draft from a contact name. No provider or sending is involved.")]
    public Task<string> upsert_campaign_drafts(string campaignId, int version, CampaignDraftInput[] items, CancellationToken cancellationToken) =>
        bridge.PerformObject("upsert_campaign_drafts", new { campaignId, version, items }, cancellationToken);

    [McpServerTool, Description("Read campaign membership, review and content blockers, draft states, delivery status and concrete next steps. Only a human owner can authorize contacts, approve drafts and explicitly release selected versions.")]
    public Task<string> get_campaign_status(string campaignId, CancellationToken cancellationToken) =>
        bridge.PerformObject("get_campaign_status", new { campaignId }, cancellationToken);

    [McpServerTool, Description("Get one contact's profile, original notes, owner review, evidence proposals, related drafts and campaign summaries. Does not include other contacts. Request get_context for one thread when original correspondence is needed.")]
    public Task<string> get_contact_context(string contactId, CancellationToken cancellationToken) =>
        bridge.PerformObject("get_contact_context", new { contactId }, cancellationToken);
}

public sealed record CampaignDraftInput(string ContactId, string? Id = null, int? Version = null, string? Subject = null, string? Body = null, DateTimeOffset? NotBefore = null);
