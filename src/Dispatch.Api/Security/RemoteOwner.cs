using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Dispatch.Domain;

namespace Dispatch.Security;

// Optional second listener, one owner. Neither forwarded headers nor the Host header
// can turn an external connection into the local desktop or stdio MCP connection.
public sealed class RemoteOwner
{
    const string Cookie = "__Host-dispatch-owner";
    public required Uri Origin { get; init; }
    public required X509Certificate2 Certificate { get; init; }
    readonly byte[] key;
    readonly Dictionary<string,DateTime> sessions = [];
    readonly Queue<DateTime> attempts = new();
    RemoteOwner(byte[] key) => this.key = key;

    public static RemoteOwner? Read(IConfiguration config, int localPort)
    {
        if (config["Server:Origin"] is not string origin) return null;
        if (!Uri.TryCreate(origin,UriKind.Absolute,out var uri) || uri.Scheme!="https" ||
            uri.UserInfo!="" || uri.GetLeftPart(UriPartial.Authority)!=origin || uri.Port==localPort)
            throw new InvalidOperationException("Server:Origin must be an HTTPS origin on a separate port.");
        var secret=File.ReadAllText(config["Server:KeyFile"] ?? throw new InvalidOperationException("Server:KeyFile required.")).Trim();
        if (secret.Length!=64 || !secret.All(Uri.IsHexDigit)) throw new InvalidOperationException("Generate a 32-byte random hex owner key.");
        var path=config["Server:Certificate"] ?? throw new InvalidOperationException("Server:Certificate required.");
        return new RemoteOwner(Convert.FromHexString(secret)){
            Origin=uri, Certificate=X509CertificateLoader.LoadPkcs12FromFile(path,config["Server:CertificatePassword"])
        };
    }

    public void Validate(HttpContext context)
    {
        var request = context.Request;
        if (!request.IsHttps || request.Host.Value!=Origin.Authority ||
            (request.Method!="GET" && request.Headers.Origin.ToString()!=Origin.GetLeftPart(UriPartial.Authority)))
            throw new DomainError("Untrusted server request.",403);
        if (request.Path.StartsWithSegments("/agent") || request.Path.StartsWithSegments("/auth"))
            throw new DomainError("Local operation only.",403);
        context.Response.Headers.StrictTransportSecurity="max-age=86400";
    }

    public void Login(string supplied,HttpResponse response)
    {
        lock(sessions)
        {
            var now=DateTime.UtcNow;
            while(attempts.TryPeek(out var at) && at<now.AddMinutes(-1)) attempts.Dequeue();
            if(attempts.Count>=10) throw new DomainError("Too many attempts. Try again in a minute.",429);
            if(supplied.Length!=64 || !supplied.All(Uri.IsHexDigit) ||
                !CryptographicOperations.FixedTimeEquals(key,Convert.FromHexString(supplied)))
            {
                attempts.Enqueue(now);
                throw new DomainError("Invalid owner key.",401);
            }
            var token=LocalAccess.Token();
            if(sessions.Count>=32) sessions.Remove(sessions.MinBy(p=>p.Value).Key);
            sessions[token]=now.AddHours(8);
            response.Cookies.Append(Cookie,token,new CookieOptions {
                HttpOnly=true,Secure=true,SameSite=SameSiteMode.Strict,Path="/",MaxAge=TimeSpan.FromHours(8)
            });
        }
    }
    public void Authorize(HttpRequest request,string operation)
    {
        lock(sessions)
        {
            if(!request.Cookies.TryGetValue(Cookie,out var token)||!sessions.TryGetValue(token,out var expires)||expires<=DateTime.UtcNow)
                throw new DomainError("Sign in with your Dispatch owner key.",401);
        }
        if(operation is "gmail_start" or "chatgpt_start" or "create_grant")
            throw new DomainError("Set up OAuth and local MCP grants on the host.",403);
    }
    public void Logout(HttpContext context)
    {
        if(context.Request.Cookies.TryGetValue(Cookie,out var token)) lock(sessions) sessions.Remove(token);
        context.Response.Cookies.Delete(Cookie,new CookieOptions{Secure=true,Path="/"});
    }
}
