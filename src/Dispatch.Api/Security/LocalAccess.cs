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
    readonly Dictionary<string,DateTime> windows = new();
    public string IssueWindow()
    {
        lock(_gate)
        {
            foreach(var key in windows.Where(x=>x.Value<DateTime.UtcNow).Select(x=>x.Key).ToArray()) windows.Remove(key);
            var token=Token();
            windows[token]=DateTime.UtcNow.AddMinutes(1);
            return token;
        }
    }
    public void Pair(string supplied, HttpResponse response)
    {
        lock (_gate)
        {
            if (_bootstrap != null && Same(_bootstrap,supplied)) _bootstrap=null;
            else if(!windows.Remove(supplied,out var expiry) || expiry<DateTime.UtcNow) throw new DomainError("Invalid or already used pairing token.", 401);

            response.Cookies.Append("dispatch-mailbox-owner", _session, new CookieOptions { HttpOnly = true, SameSite = SameSiteMode.Strict, IsEssential = true, Path = "/" });
        }
    }
    public void Owner(HttpRequest request)
    {
        if (!request.Cookies.TryGetValue("dispatch-mailbox-owner", out var cookie) || !Same(cookie, _session)) throw new DomainError("Open the local launch link to pair this browser.", 401);
    }
}
