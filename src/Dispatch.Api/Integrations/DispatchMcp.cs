using System.ComponentModel;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using ModelContextProtocol.Server;

namespace Dispatch.Integrations;

public static class DispatchMcp
{
    public static async Task Run(string[] args)
    {
        var builder = Host.CreateApplicationBuilder(args.Where(a => a != "--mcp").ToArray());
        builder.Logging.ClearProviders(); builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);
        builder.Services.AddSingleton<AgentBridge>();
        builder.Services.AddMcpServer().WithStdioServerTransport().WithTools<DispatchTools>();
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
    public Task<string> list_dispatch_actions(CancellationToken cancellationToken) => bridge.Read("/agent/catalog", cancellationToken);

    [McpServerTool, Description("Perform a read or preparation operation in the connection's workspace. Use summarized research plus source URLs, never a raw research corpus. Agents cannot approve, send, modify permission, or access credentials. Supply inputJson as a JSON object; use the catalog for fields and required versions.")]
    public Task<string> perform_dispatch_action(string operation, string inputJson, CancellationToken cancellationToken) => bridge.Perform(operation, inputJson, cancellationToken);
}
