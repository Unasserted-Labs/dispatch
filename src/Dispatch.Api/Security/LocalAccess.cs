using System.Security.Cryptography;
using System.Text;
using Dispatch.Domain;
using Dispatch.Persistence;

namespace Dispatch.Security;

public sealed record ConnectionGrant(string Id, string Name, string WorkspaceId, bool CanWrite, string Token, string Warning);

public sealed class LocalAccess(DispatchStore store)
{
    private readonly object _gate = new();
    private string? _bootstrap = Token();
    private readonly string _session = Token();
    public string Bootstrap => _bootstrap ?? "";
    public static string Token() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    private static bool Same(string a, string b) => CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));
    public void Pair(string supplied, HttpResponse response)
    {
        lock (_gate)
        {
            if (_bootstrap is null || !Same(_bootstrap, supplied)) throw new DomainError("Invalid or already used pairing token.", 401);
            _bootstrap = null;
            response.Cookies.Append("dispatch-owner", _session, new CookieOptions { HttpOnly = true, SameSite = SameSiteMode.Strict, IsEssential = true, Path = "/" });
        }
    }
    public Access Owner(HttpRequest request)
    {
        if (!request.Cookies.TryGetValue("dispatch-owner", out var cookie) || !Same(cookie, _session)) throw new DomainError("Open the local launch link to pair this browser.", 401);
        return new("owner", null, true, true);
    }
    public Access Agent(HttpRequest request)
    {
        var bearer = request.Headers.Authorization.ToString();
        if (!bearer.StartsWith("Bearer ", StringComparison.Ordinal) || bearer.Length > 512) throw new DomainError("Agent authentication required.", 401);
        var hash = Rules.Hash(bearer[7..]);
        var grant = store.Get<List<Grant>>("grants", []).FirstOrDefault(g => !g.Revoked && Same(g.TokenHash, hash));
        return grant is null ? throw new DomainError("Agent connection is invalid or revoked.", 401) : new("agent:" + grant.Name, grant.WorkspaceId, false, grant.CanWrite, grant.Id);
    }
    public object ListGrants() => store.Get<List<Grant>>("grants", []).Select(g => new { g.Id, g.Name, g.WorkspaceId, g.CanWrite, g.Revoked }).ToArray();
    public ConnectionGrant CreateGrant(string workspace, string name, bool canWrite)
    {
        store.Read(workspace); if (string.IsNullOrWhiteSpace(name) || name.Length > 120) throw new DomainError("A connection name is required.");
        lock (_gate)
        {
            var token = Token(); var g = new Grant(Guid.NewGuid().ToString("N"), name.Trim(), workspace, Rules.Hash(token), canWrite, false);
            var grants = store.Get<List<Grant>>("grants", []); grants.Add(g); store.Set("grants", grants);
            return new(g.Id, g.Name, g.WorkspaceId, g.CanWrite, token, "Shown once. Keep this token in the MCP client's secret environment, not in a repository.");
        }
    }
    public void Revoke(string id)
    {
        lock (_gate)
        {
            var grants = store.Get<List<Grant>>("grants", []);
            var index = grants.FindIndex(g => g.Id == id); if (index < 0) throw new DomainError("Connection not found.", 404);
            grants[index] = grants[index] with { Revoked = true }; store.Set("grants", grants);
        }
    }
}
