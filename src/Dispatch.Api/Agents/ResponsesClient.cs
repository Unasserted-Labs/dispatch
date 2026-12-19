using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Dispatch.Domain;
using Microsoft.Extensions.AI;

namespace Dispatch.Agents;

/// <summary>A stateless, streaming Responses adapter for Agent Framework. No send tools are exposed.</summary>
public sealed class ResponsesClient(HttpClient http, Func<CancellationToken,Task<string>> credential, string model) : IChatClient
{
    public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var list = messages.ToArray();
        var instructions = string.Join("\n\n", new[] { options?.Instructions }.Concat(list.Where(m => m.Role == ChatRole.System || m.Role.Value == "developer").Select(m => m.Text)).Where(s => !string.IsNullOrWhiteSpace(s)));
        var input = list.Where(m => m.Role == ChatRole.User || m.Role == ChatRole.Assistant).Select(m => new { role = m.Role == ChatRole.User ? "user" : "assistant", content = m.Text }).ToArray();
        var json = JsonSerializer.Serialize(new { model, instructions, input, store = false, stream = true });
        if (Encoding.UTF8.GetByteCount(json) > 150000) throw new DomainError("The scoped context exceeds the v0 request budget. Narrow or summarize the thread first.");
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.openai.com/v1/responses");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await credential(cancellationToken));
        request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        var requestId = response.Headers.TryGetValues("x-request-id", out var ids) ? SafeCode(ids.FirstOrDefault()) : null;
        if (!response.IsSuccessStatusCode)
        {
            string? code = null;
            try
            {
                using var failure = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
                code = ErrorCode(failure.RootElement);
            }
            catch (JsonException) { }
            throw Failure($"HTTP {(int)response.StatusCode}", code, requestId);
        }
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken); using var reader = new StreamReader(stream);
        var text = new StringBuilder(); var eventData = new StringBuilder(); var complete = false; string? responseId = null;
        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            if (line.StartsWith("data:", StringComparison.Ordinal)) { eventData.AppendLine(line[5..].TrimStart()); continue; }
            if (line.Length != 0 || eventData.Length == 0) continue;
            var payload = eventData.ToString().Trim(); eventData.Clear();
            if (payload == "[DONE]") continue;
            using var evt = JsonDocument.Parse(payload); var root = evt.RootElement;
            var type = root.TryGetProperty("type", out var kind) ? kind.GetString() : "";
            if (type == "response.output_text.delta" && root.TryGetProperty("delta", out var delta)) text.Append(delta.GetString());
            if (text.Length > 30000) throw new DomainError("The generated reply exceeded the v0 output limit.", 502);
            if (type is "response.failed" or "response.incomplete" or "error")
                throw Failure(type, ErrorCode(root.TryGetProperty("response", out var failed) ? failed : root), requestId);
            if (type == "response.completed")
            {
                var result = root.GetProperty("response");
                if (result.TryGetProperty("status", out var status) && status.GetString() != "completed") throw new DomainError("The model returned an incomplete response.", 502);
                responseId = result.TryGetProperty("id", out var id) ? id.GetString() : null;
                if (text.Length == 0 && result.TryGetProperty("output", out var output))
                    foreach (var item in output.EnumerateArray())
                        if (item.TryGetProperty("content", out var contents))
                            foreach (var content in contents.EnumerateArray())
                                if (content.TryGetProperty("type", out var t) && t.GetString() == "output_text" && content.TryGetProperty("text", out var value)) text.Append(value.GetString());
                complete = true; break;
            }
        }
        if (!complete || text.Length is < 1 or > 30000) throw new DomainError("The AI stream ended without a complete, usable reply. No draft was saved.", 502);
        return new ChatResponse(new ChatMessage(ChatRole.Assistant, text.ToString())) { ModelId = model, ResponseId = responseId };
    }
    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var response = await GetResponseAsync(messages, options, cancellationToken);
        yield return new ChatResponseUpdate { Role = ChatRole.Assistant, Contents = [new TextContent(response.Text)] };
    }
    public object? GetService(Type serviceType, object? serviceKey = null) => serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;
    public void Dispose() { }
    private static string? SafeCode(string? value) => value is { Length: > 0 and <= 120 } && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-') ? value : null;
    private static string? ErrorCode(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) return null;
        var source = root.TryGetProperty("error", out var error) ? error : root;
        if (source.ValueKind == JsonValueKind.String) return SafeCode(source.GetString());
        if (source.ValueKind == JsonValueKind.Object && source.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.String) return SafeCode(code.GetString());
        return null;
    }
    private static DomainError Failure(string status, string? code, string? requestId)
    {
        var detail = code switch {
            "insufficient_quota" or "rate_limit_exceeded" or "usage_limit_reached" => "Check this provider's usage allowance before resuming.",
            "invalid_api_key" or "invalid_token" or "token_expired" => "Reconnect the selected account or update its API key.",
            _ => "Check the selected account and model in Settings before resuming."
        };
        return new DomainError($"AI request did not complete ({status}{(code is null ? "" : "; " + code)}). {detail} No draft, automatic retry or billing fallback was attempted.{(requestId is null ? "" : " Request ID: " + requestId)}", 502);
    }
}
