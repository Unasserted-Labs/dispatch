using System.Security.Cryptography;
using System.Text;
using Dispatch.Domain;
using Dispatch.Persistence;

namespace Dispatch.Security;


public sealed class LocalAccess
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
            response.Cookies.Append("dispatch-mailbox-owner", _session, new CookieOptions { HttpOnly = true, SameSite = SameSiteMode.Strict, IsEssential = true, Path = "/" });
        }
    }
    public void Owner(HttpRequest request)
    {
        if (!request.Cookies.TryGetValue("dispatch-mailbox-owner", out var cookie) || !Same(cookie, _session)) throw new DomainError("Open the local launch link to pair this browser.", 401);
    }
}
