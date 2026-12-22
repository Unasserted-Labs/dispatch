using Microsoft.EntityFrameworkCore;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Dispatch.Domain;
using Dispatch.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;

namespace Dispatch.Mail;

// One instance per active mailbox. The application serializes OAuth, refresh, sync and delivery.
public sealed partial class GmailSession(DispatchStore store, IDataProtectionProvider protection,
    HttpClient http, string address) : IMailReader, IMailSender
{
    const string ReadScope = "https://www.googleapis.com/auth/gmail.readonly";
    const string SendScope = "https://www.googleapis.com/auth/gmail.send";
    const string Root = "https://gmail.googleapis.com/gmail/v1/users/me/";
    const string Cookie = "dispatch-gmail-state";
    const string Callback = "/auth/gmail";
    const string Key = "gmail-auth";
    readonly IDataProtector vault = protection.CreateProtector("Dispatch.Gmail", store.MailboxId);
    record Attempt(string State, string Verifier, string Client, string Secret, bool Send, long Expires);
    record Credentials(string Client, string Secret, string Refresh, string Access, bool Send, long Expires);

    Attempt? pending;
    Credentials? Saved => store.Get<string?>(Key, null) is string value
        ? JsonSerializer.Deserialize<Credentials>(vault.Unprotect(value)) : null;
    public bool Connected => Saved != null;
    public bool CanSend => Saved?.Send == true;

    public object Begin(HttpResponse response, string clientId, string clientSecret, bool send)
    {
        var saved = Saved;
        if (send && saved == null) throw new DomainError("Connect Gmail read access first.", 409);
        if (saved != null && send)
        {
            if (clientId.Length > 0 && clientId != saved.Client)
                throw new DomainError("Use the same desktop client or reconnect for read access first.");
            clientId = saved.Client;
            if (clientSecret.Length == 0) clientSecret = saved.Secret;
        }
        if (clientId.Length is 0 or > 512 || clientSecret.Length > 1024 ||
            clientId.Any(char.IsControl) || clientSecret.Any(char.IsControl))
            throw new DomainError("Enter your Google desktop client credentials.");
        var state = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var verifier = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(48));
        pending = new(state, verifier, clientId, clientSecret, send, Rules.Now + 600_000);
        response.Cookies.Append(Cookie, state, new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Lax,
            Path = Callback,
            MaxAge = TimeSpan.FromMinutes(10)
        });
        var url = QueryHelpers.AddQueryString("https://accounts.google.com/o/oauth2/v2/auth", new Dictionary<string, string?>
        {
            ["client_id"] = clientId,
            ["redirect_uri"] = address + Callback,
            ["response_type"] = "code",
            ["scope"] = send ? $"{ReadScope} {SendScope}" : ReadScope,
            ["login_hint"] = store.Address,
            ["access_type"] = "offline",
            ["prompt"] = "consent",
            ["state"] = state,
            ["code_challenge_method"] = "S256",
            ["code_challenge"] = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)))
        });
        return new { url };
    }

    public async Task Complete(HttpRequest request, CancellationToken ct)
    {
        var attempt = pending;
        if (attempt == null || attempt.Expires < Rules.Now || attempt.State != request.Cookies[Cookie] ||
            attempt.State != request.Query["state"].ToString())
            throw new DomainError("Gmail sign-in expired or did not match this browser. Start again.", 401);
        pending = null;
        request.HttpContext.Response.Cookies.Delete(Cookie, new CookieOptions { Path = Callback });
        var code = request.Query["code"].ToString();
        if (request.Query.ContainsKey("error") || code.Length is 0 or > 8192)
            throw new DomainError("Gmail authorization was declined.", 403);
        await Exchange(attempt.Client, attempt.Secret, attempt.Send, new()
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = address + Callback,
            ["code_verifier"] = attempt.Verifier
        }, ct);
    }

    public void Disconnect()
    {
        pending = null;
        store.Use(c=>c.Settings.Where(x=>x.Key==Key).ExecuteDelete());
    }

    async Task<Credentials> Exchange(string client, string secret, bool send, Dictionary<string, string> fields,
        CancellationToken ct)
    {
        fields["client_id"] = client;
        if (secret != "") fields["client_secret"] = secret;
        var refreshing = fields.TryGetValue("refresh_token", out var previous);
        using var body = new FormUrlEncodedContent(fields);
        using var response = await http.PostAsync("https://oauth2.googleapis.com/token", body, ct);
        if (!response.IsSuccessStatusCode)
        {
            if (refreshing && response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized)
                Disconnect();
            throw new DomainError("Could not authorize Gmail. Reconnect in Settings.", 401);
        }
        var token = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        var scopes = token.TryGetProperty("scope", out var scope) ? scope.GetString()?.Split(' ') : null;
        if ((!refreshing || scopes != null) && (scopes == null || !scopes.Contains(ReadScope) || (send && !scopes.Contains(SendScope))))
        {
            if (refreshing) Disconnect();
            throw new DomainError("Google did not grant the requested permissions.", 403);
        }
        var access = token.GetProperty("access_token").GetString();
        var refresh = token.TryGetProperty("refresh_token", out var next) ? next.GetString() : previous;
        if (string.IsNullOrEmpty(access) || string.IsNullOrEmpty(refresh))
            throw new DomainError("Gmail offline access was not granted. Reconnect in Settings.", 403);
        var credentials = new Credentials(client, secret, refresh, access, send,
            Rules.Now + token.GetProperty("expires_in").GetInt32() * 1000L);
        // Never replace a working connection until the new credentials prove the mailbox identity.
        await Profile(credentials, ct);
        store.Set(Key, vault.Protect(JsonSerializer.Serialize(credentials)));
        return credentials;
    }

    async Task<Credentials> Access(CancellationToken ct)
    {
        var saved = Saved ?? throw new DomainError("Connect Gmail in Settings.", 409);
        if (saved.Expires > Rules.Now + 60_000) return saved;
        return await Exchange(saved.Client, saved.Secret, saved.Send, new()
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = saved.Refresh
        }, ct);
    }

    async Task<JsonElement?> Get(Credentials auth, string route, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Root + route);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auth.Access);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new DomainError("Gmail access denied. Check permissions or reconnect.", 403);
        if (!response.IsSuccessStatusCode) throw new DomainError("Gmail is unavailable. Try again later.", 502);
        await response.Content.LoadIntoBufferAsync(2 * MessageMime.MaxBytes, ct);
        return await response.Content.ReadFromJsonAsync<JsonElement>(ct);
    }

    async Task<string> Profile(Credentials auth, CancellationToken ct)
    {
        var data = await Get(auth, "profile", ct);
        if (data == null || !store.Address.Equals(data.Value.GetProperty("emailAddress").GetString(), StringComparison.OrdinalIgnoreCase))
            throw new DomainError("Google account does not match the selected mailbox.", 403);
        return data.Value.GetProperty("historyId").GetString()!;
    }

    public async Task<string> Identify(CancellationToken ct)
    {
        await Profile(await Access(ct), ct);
        return store.Address;
    }

    public async Task Validate(string identity, CancellationToken ct)
    {
        if (!CanSend || identity != store.Address || await Identify(ct) != identity)
            throw new DomainError("Authorize Gmail sending for this mailbox in Settings.", 403);
    }
}
