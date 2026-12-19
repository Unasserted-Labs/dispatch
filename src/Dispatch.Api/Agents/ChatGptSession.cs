using System.Collections.Concurrent;
using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Dispatch.Domain;
using Dispatch.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Dispatch.Agents;

internal sealed record SavedAuth(string ClientId, string Subject, string? Email, string? AccessToken, string? RefreshToken, string[] Scopes, DateTimeOffset ExpiresAt);
internal sealed record AuthAttempt(string State, string Nonce, string Verifier, string? ClientId, string? Subject, DateTimeOffset ExpiresAt, int Generation);

/// <summary>Official public-client Sign in with ChatGPT. No Codex cookies, private endpoints, or API-billing fallback.</summary>
public sealed class ChatGptSession
{
    private const string Issuer = "https://auth.openai.com";
    private const string Resource = "https://api.openai.com/v1";
    private const string UsageScope = "chatgpt.tokens.use.direct";
    private readonly DispatchStore _store;
    private readonly HttpClient _http;
    private readonly IDataProtector _protector;
    private readonly ConfigurationManager<OpenIdConnectConfiguration> _oidc;
    private readonly ConcurrentDictionary<string, AuthAttempt> _attempts = new();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly string _hostId;
    private SavedAuth? _auth;
    private int _generation;
    private CancellationTokenSource _lifetime = new();
    public CancellationToken Lifetime => _lifetime.Token;
    public string Callback { get; }
    public string UiUrl { get; }
    public object Status => new { connected = _auth?.AccessToken is not null, email = _auth?.Email,
        planEnabled = _auth?.AccessToken is not null && _auth.Scopes.Contains(UsageScope),
        detail = "Account eligibility and plan limits are controlled by OpenAI. Identity-only sign-in does not authorize inference. API billing is never selected automatically." };

    public ChatGptSession(DispatchStore store, IHttpClientFactory factory, IDataProtectionProvider protection, IConfiguration config)
    {
        _store = store; _http = factory.CreateClient("openai"); _protector = protection.CreateProtector("Dispatch.ChatGPT.v1");
        Callback = $"http://127.0.0.1:{config.GetValue("Dispatch:Port", 5288)}/auth/callback";
        UiUrl = config["Dispatch:UiOrigin"] ?? $"http://127.0.0.1:{config.GetValue("Dispatch:Port", 5288)}";
        if (!Uri.TryCreate(UiUrl, UriKind.Absolute, out var ui) || ui.Host != "127.0.0.1" || ui.Scheme != "http" || ui.AbsolutePath != "/" || ui.Query.Length > 0 || ui.Fragment.Length > 0) throw new InvalidOperationException("Dispatch:UiOrigin must be a loopback HTTP origin using 127.0.0.1.");
        _hostId = store.Get("chatgpt-host", "urn:uuid:" + Guid.NewGuid()); store.Set("chatgpt-host", _hostId);
        var ciphertext = store.Get<string?>("chatgpt-auth", null);
        _auth = ciphertext is null ? null : JsonSerializer.Deserialize<SavedAuth>(_protector.Unprotect(ciphertext));
        _oidc = new(Issuer + "/.well-known/openid-configuration", new OpenIdConnectConfigurationRetriever(), new HttpDocumentRetriever(_http) { RequireHttps = true });
    }
    public object Begin(HttpResponse response, bool switchAccount)
    {
        foreach (var item in _attempts.Where(x => x.Value.ExpiresAt < DateTimeOffset.UtcNow)) _attempts.TryRemove(item.Key, out _);
        if (_attempts.Count >= 5) throw new DomainError("Finish an existing sign-in or wait ten minutes.", 429);
        var previous = switchAccount ? null : _auth;
        var state = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));
        var nonce = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));
        var verifier = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(64));
        _attempts[state] = new(state, nonce, verifier, previous?.ClientId, previous?.Subject, DateTimeOffset.UtcNow.AddMinutes(10), Volatile.Read(ref _generation));
        var parameters = new Dictionary<string,string?> {
            ["client_id"] = previous?.ClientId ?? "dynamic_agent_client", ["ext_agent_host_id"] = _hostId,
            ["response_type"] = "code", ["redirect_uri"] = Callback,
            ["scope"] = "openid profile email offline_access resource.invoke chatgpt.tokens.use.direct", ["resource"] = Resource,
            ["state"] = state, ["nonce"] = nonce, ["code_challenge_method"] = "S256",
            ["code_challenge"] = Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)))
        };
        if (previous is null) parameters["agent_name_hint"] = "DISPATCH";
        else if (previous.AccessToken is not null && !previous.Scopes.Contains(UsageScope)) parameters["prompt"] = "consent";
        response.Cookies.Append("dispatch-auth-state", state, new CookieOptions { HttpOnly = true, SameSite = SameSiteMode.Lax, MaxAge = TimeSpan.FromMinutes(10), Path = "/auth" });
        return new { url = QueryHelpers.AddQueryString(Issuer + "/api/accounts/authorize", parameters) };
    }
    public async Task Complete(HttpRequest request, CancellationToken ct)
    {
        var state = request.Query["state"].ToString();
        if (!request.Cookies.TryGetValue("dispatch-auth-state", out var cookie) || !Fixed(state, cookie) || !_attempts.TryRemove(state, out var attempt) || attempt.ExpiresAt < DateTimeOffset.UtcNow) throw new DomainError("Sign-in expired or did not match this browser. Start again.", 401);
        if (request.Query.ContainsKey("error")) throw new DomainError("Sign-in or plan usage was declined.", 401);
        var code = request.Query["code"].ToString(); var suppliedClient = request.Query["client_id"].ToString();
        var client = attempt.ClientId ?? suppliedClient;
        if (code.Length is < 1 or > 8192 || client.Length is < 1 or > 512 || client == "dynamic_agent_client" || (attempt.ClientId is not null && suppliedClient.Length > 0 && suppliedClient != attempt.ClientId)) throw new DomainError("Invalid authorization response.", 401);
        await _gate.WaitAsync(ct);
        try
        {
            if (attempt.Generation != _generation) throw new DomainError("This sign-in was cancelled. Start again.", 401);
            using var tokens = await Exchange(new() { ["grant_type"] = "authorization_code", ["client_id"] = client, ["code"] = code,
                ["code_verifier"] = attempt.Verifier, ["redirect_uri"] = Callback, ["resource"] = Resource }, ct);
            var discovery = await _oidc.GetConfigurationAsync(ct);
            if (discovery.Issuer != Issuer) throw new DomainError("Unexpected identity issuer.", 401);
            var handler = new JwtSecurityTokenHandler { MapInboundClaims = false };
            var principal = handler.ValidateToken(Required(tokens.RootElement, "id_token"), new TokenValidationParameters {
                ValidateIssuerSigningKey = true, IssuerSigningKeys = discovery.SigningKeys,
                ValidateIssuer = true, ValidIssuer = Issuer, ValidateAudience = true, ValidAudience = client,
                RequireSignedTokens = true, RequireExpirationTime = true, ValidateLifetime = true,
                ClockSkew = TimeSpan.FromSeconds(60), ValidAlgorithms = [SecurityAlgorithms.RsaSha256]
            }, out _);
            var subject = principal.FindFirst("sub")?.Value; var nonce = principal.FindFirst("nonce")?.Value;
            if (string.IsNullOrWhiteSpace(subject) || nonce is null || !Fixed(nonce, attempt.Nonce) || (attempt.Subject is not null && !Fixed(subject, attempt.Subject))) throw new DomainError("The identity did not match this sign-in attempt.", 401);
            _auth = FromToken(tokens.RootElement, client, subject, principal.FindFirst("email")?.Value, null); Save();
            _lifetime.Cancel(); _lifetime = new();
        }
        catch (SecurityTokenException) { _oidc.RequestRefresh(); throw new DomainError("The identity token could not be verified. Start sign-in again.", 401); }
        finally { _gate.Release(); }
    }
    public async Task<string> AccessToken(CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var a = _auth;
            if (a?.AccessToken is null) throw new DomainError("Connect ChatGPT in Settings before requesting an AI draft.", 409);
            if (!a.Scopes.Contains(UsageScope)) throw new DomainError("This account did not grant eligible plan usage.", 403);
            if (a.ExpiresAt > DateTimeOffset.UtcNow.AddMinutes(2)) return a.AccessToken;
            if (a.RefreshToken is null) throw new DomainError("ChatGPT sign-in expired. Connect again.", 401);
            using var tokens = await Exchange(new() { ["grant_type"] = "refresh_token", ["client_id"] = a.ClientId, ["refresh_token"] = a.RefreshToken, ["resource"] = Resource }, ct);
            _auth = FromToken(tokens.RootElement, a.ClientId, a.Subject, a.Email, a); Save();
            if (!_auth.Scopes.Contains(UsageScope)) throw new DomainError("ChatGPT plan permission was removed. Connect again.", 403);
            return _auth.AccessToken!;
        }
        finally { _gate.Release(); }
    }
    public async Task<object> Models(CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, Resource + "/models"); req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await AccessToken(ct));
        using var res = await _http.SendAsync(req, ct);
        if (!res.IsSuccessStatusCode) throw new DomainError("The account model catalog could not be retrieved.", 502);
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
        if (!doc.RootElement.TryGetProperty("models", out var models) || models.ValueKind != JsonValueKind.Array) throw new DomainError("Unexpected account model catalog.", 502);
        return models.EnumerateArray().Where(x => x.TryGetProperty("visibility", out var v) && v.GetString() == "list").Select(x => new { id = Required(x, "slug"), name = x.TryGetProperty("display_name", out var n) ? n.GetString() : Required(x, "slug") }).ToArray();
    }
    public async Task<object> Disconnect(CancellationToken ct)
    {
        _lifetime.Cancel(); await _gate.WaitAsync(ct); var remoteRevoked = false;
        try
        {
            Interlocked.Increment(ref _generation); _lifetime.Cancel();
            if (_auth?.RefreshToken is string refresh)
            {
                try
                {
                    var discovery = await _oidc.GetConfigurationAsync(ct);
                    if (Uri.TryCreate(discovery.RevocationEndpoint, UriKind.Absolute, out var endpoint) && endpoint.Scheme == "https" && endpoint.Host == "auth.openai.com")
                    {
                        using var res = await _http.PostAsync(endpoint, new FormUrlEncodedContent(new Dictionary<string,string> { ["token"] = refresh, ["token_type_hint"] = "refresh_token", ["client_id"] = _auth.ClientId }), ct);
                        remoteRevoked = res.IsSuccessStatusCode;
                    }
                }
                catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or InvalidOperationException) { }
            }
            else remoteRevoked = true;
            if (_auth is not null) _auth = _auth with { AccessToken = null, RefreshToken = null, Scopes = [], ExpiresAt = DateTimeOffset.MinValue };
            _attempts.Clear(); Save();
            return new { remoteRevoked, detail = remoteRevoked ? "Signed out and local credentials cleared." : "Signed out locally. Remote revocation was not confirmed; disconnect DISPATCH in ChatGPT Settings." };
        }
        finally { _gate.Release(); }
    }
    private async Task<JsonDocument> Exchange(Dictionary<string,string> fields, CancellationToken ct)
    {
        using var response = await _http.PostAsync(Issuer + "/api/accounts/oauth/token", new FormUrlEncodedContent(fields), ct);
        if (!response.IsSuccessStatusCode)
        {
            string? code = null;
            try
            {
                using var failure = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
                if (failure.RootElement.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String) code = error.GetString();
            }
            catch (JsonException) { }
            var terminal = fields.GetValueOrDefault("grant_type") == "refresh_token" && code is "invalid_grant" or "invalid_client";
            if (terminal && _auth is not null)
            {
                _auth = _auth with { AccessToken = null, RefreshToken = null, Scopes = [], ExpiresAt = DateTimeOffset.MinValue };
                _lifetime.Cancel(); Save();
            }
            throw new DomainError(terminal ? "ChatGPT authorization expired or was revoked. Reconnect this account." : "ChatGPT authorization is temporarily unavailable or was rejected. Try connecting again; no API billing fallback was attempted.", terminal ? 401 : 502);
        }
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
    }
    private static SavedAuth FromToken(JsonElement token, string client, string subject, string? email, SavedAuth? prior)
    {
        if (!Required(token, "token_type").Equals("Bearer", StringComparison.OrdinalIgnoreCase)) throw new DomainError("Unsupported authorization token type.", 401);
        var ttl = token.TryGetProperty("expires_in", out var v) && v.TryGetInt32(out var seconds) ? seconds : 3600;
        if (ttl is < 1 or > 86400) throw new DomainError("Invalid authorization lifetime.", 401);
        return new(client, subject, email, Required(token, "access_token"), token.TryGetProperty("refresh_token", out var r) ? r.GetString() : prior?.RefreshToken,
            token.TryGetProperty("scope", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString()!.Split(' ', StringSplitOptions.RemoveEmptyEntries) : prior?.Scopes ?? [], DateTimeOffset.UtcNow.AddSeconds(ttl));
    }
    private void Save() => _store.Set("chatgpt-auth", _auth is null ? null : _protector.Protect(JsonSerializer.Serialize(_auth)));
    private static string Required(JsonElement e, string key) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(v.GetString()) ? v.GetString()! : throw new DomainError("Incomplete authorization response.", 502);
    private static bool Fixed(string a, string b) => CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));
}
