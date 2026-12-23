using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.IdentityModel.Tokens;
using System.Net;
using System.Text.Json;
using Dispatch.Agents;
using Dispatch.Domain;
using Dispatch.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;

public static class OpenAITests
{
    private sealed class Fixture(Func<HttpRequestMessage, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            return send(request);
        }
    }

    private static void Check(bool valid)
    {
        if (!valid) throw new InvalidOperationException("OpenAI adapter contract failed.");
    }

    private static string Event(object value) => "data: " + JsonSerializer.Serialize(value) + "\r\n\r\n";
    private static string Completed(string text) => Event(new
    {
        type = "response.completed",
        response = new
        {
            status = "completed",
            output = new[] { new { type = "message", content = new[] { new { type = "output_text", text } } } }
        }
    });

    private static async Task Exercise(string stream, bool plan, string? failure = null, int status = 200)
    {
        var credential = plan ? "plan-fixture" : "api-fixture";
        var fixture = new Fixture(async request =>
        {
            Check(request.Method == HttpMethod.Post && request.RequestUri!.AbsoluteUri == "https://api.openai.com/v1/responses");
            Check(request.Headers.Authorization?.ToString() == "Bearer " + credential);
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            var root = json.RootElement;
            Check(root.GetProperty("stream").GetBoolean() && !root.GetProperty("store").GetBoolean());
            Check(root.TryGetProperty("max_output_tokens", out _) != plan);
            Check(root.GetProperty("text").GetProperty("format").GetProperty("strict").GetBoolean());
            Check(root.GetProperty("input")[0].GetProperty("role").GetString() == "user");
            Check(!root.GetProperty("instructions").GetString()!.Contains("fixture-letter"));
            Check(!root.GetRawText().Contains(credential));
            return new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent(stream) };
        });
        using var http = new HttpClient(fixture);
        var provider = new OpenAIProvider(http, "controlled-model", credential, plan);
        try
        {
            var result = await provider.Propose(new("Be concise", "Draft an answer", "Question", "fixture-letter"), default);
            Check(failure is null && result == new Proposal("Draft", "Hello"));
        }
        catch (ProviderFailure e)
        {
            Check(failure != null && e.Message.Contains(failure, StringComparison.OrdinalIgnoreCase) && !e.Retryable);
            Check(e.Pause == (status == 401 || failure == "usage limit"));
            Check(!e.Message.Contains(credential) && !e.Message.Contains("fixture-letter"));
        }
        Check(fixture.Calls == 1);
    }

    private static async Task ExpiredSession()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            using var store = new DispatchStore(folder.FullName, Rules.Id(), "owner@example.invalid");
            var protection = new EphemeralDataProtectionProvider();
            using var signingKey = RSA.Create(2048);
            var key = new RsaSecurityKey(signingKey) { KeyId = "test-key" };
            var publicKey = signingKey.ExportParameters(false);
            const string origin = "http://127.0.0.1:5288";
            const string issuer = "https://auth.openai.com";
            const string client = "client-fixture";
            string nonce = "", challenge = "";
            var refreshes = 0;
            static HttpResponseMessage Json(object data) => new(HttpStatusCode.OK) { Content = JsonContent.Create(data) };
            var handler = new Fixture(async request =>
            {
                var uri = request.RequestUri!.AbsoluteUri;
                if (uri == issuer + "/.well-known/openid-configuration")
                    return Json(new { issuer, jwks_uri = issuer + "/keys" });
                if (uri == issuer + "/keys")
                    return Json(new { keys = new[] { new { kid = key.KeyId, kty = "RSA", use = "sig", alg = "RS256",
                        e = Base64UrlEncoder.Encode(publicKey.Exponent!), n = Base64UrlEncoder.Encode(publicKey.Modulus!) } } });
                Check(uri == issuer + "/api/accounts/oauth/token");
                var form = QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync());
                Check(form["client_id"] == client);
                if (form["grant_type"] == "authorization_code")
                {
                    Check(form["code"] == "fixture-code" && form["redirect_uri"] == origin + "/auth/callback");
                    Check(Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(form["code_verifier"].ToString()))) == challenge);
                    var id = new JwtSecurityToken(issuer, client,
                        [new Claim("sub", "subject"), new Claim("nonce", nonce)],
                        expires: DateTime.UtcNow.AddMinutes(2), signingCredentials: new SigningCredentials(key, SecurityAlgorithms.RsaSha256));
                    return Json(new { id_token = new JwtSecurityTokenHandler().WriteToken(id), access_token = "access-fixture",
                        refresh_token = "refresh-fixture", scope = "chatgpt.tokens.use.direct", expires_in = 1, token_type = "Bearer" });
                }
                Check(form["grant_type"] == "refresh_token" && form["refresh_token"] == "refresh-fixture");
                refreshes++;
                return new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("""{"error":"refresh_token_expired"}""") };
            });
            using var http = new HttpClient(handler);
            var session = new ChatGptSession(store, protection, http, origin);
            var browser = new DefaultHttpContext();
            var start = JsonSerializer.SerializeToElement(session.Begin(browser.Response, false));
            var parameters = QueryHelpers.ParseQuery(new Uri(start.GetProperty("url").GetString()!).Query);
            nonce = parameters["nonce"].ToString();
            challenge = parameters["code_challenge"].ToString();
            Check(parameters["client_id"] == "dynamic_agent_client" && nonce.Length > 0);
            browser.Request.Headers.Cookie = browser.Response.Headers.SetCookie.ToString().Split(';')[0];
            browser.Request.QueryString = new QueryString($"?state={parameters["state"]}&code=fixture-code&client_id={client}");
            await session.Complete(browser.Request, default);
            Check(session.PlanEnabled && !store.Get("chatgpt-auth", "").Contains("refresh-fixture"));
            try { await session.Complete(browser.Request, default); Check(false); }
            catch (DomainError e) { Check(e.Status == 401); }
            try { await session.AccessToken(default); Check(false); }
            catch (DomainError e) { Check(e.Status == 401); }
            Check(!session.PlanEnabled && refreshes == 1);
            var reopened = new ChatGptSession(store, protection, http, origin);
            Check(!reopened.PlanEnabled);
            var auth = JsonSerializer.SerializeToElement(reopened.Begin(new DefaultHttpContext().Response, false));
            var query = QueryHelpers.ParseQuery(new Uri(auth.GetProperty("url").GetString()!).Query);
            Check(query["client_id"] == "client-fixture" && query["code_challenge_method"] == "S256");
            Check(query["redirect_uri"] == origin + "/auth/callback");
            Check(!auth.GetRawText().Contains("refresh-fixture"));
        }
        finally { folder.Delete(true); }
    }

    public static async Task Run()
    {
        var partial = Event(new { type = "response.output_text.delta", delta = "untrusted partial output" });
        foreach (var plan in new[] { false, true })
            await Exercise(partial + Completed("""{"action":"Draft","body":"Hello"}"""), plan);
        await Exercise(partial, true, "before completion");
        await Exercise(Completed("""{"action":"Reply","body":"x","to":"new@example.invalid"}"""), true, "validation");
        await Exercise(Completed("""{"action":"Forward","body":"x"}"""), false, "validation");
        await Exercise(partial + Event(new { type = "response.failed", response = new { error = new { code = "subscription_sharing_usage_limit_exceeded" } } }), true, "usage limit");
        await Exercise("""{"error":{"code":"invalid_api_key","message":"api-fixture"}}""", false, "reconnect", 401);
        await Exercise(new string('x', 1_048_577), false, "size limit");
        await ExpiredSession();
        Console.WriteLine("PASS OpenAI structured proposals, billing isolation, stream failure, limits and expired ChatGPT session");
    }
}
