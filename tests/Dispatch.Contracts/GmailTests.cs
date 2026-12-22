using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Dispatch.Domain;
using Dispatch.Mail;
using Dispatch.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using MimeKit;

public static class GmailTests
{
    const string Local = "http://127.0.0.1:5288";
    const string Owner = "owner@example.invalid";
    const string Peer = "reader@example.invalid";
    const string Read = "https://www.googleapis.com/auth/gmail.readonly";
    const string Send = "https://www.googleapis.com/auth/gmail.send";

    static void Check(bool pass, string what)
    {
        if (!pass) throw new Exception("Gmail: " + what);
    }

    static async Task Denied(Func<Task> action, int status)
    {
        try { await action(); }
        catch (DomainError error) when (error.Status == status) { return; }
        throw new Exception($"Expected Gmail rejection {status}.");
    }

    sealed class Google : HttpMessageHandler
    {
        public string Account = Owner, Challenge = "", Scope = Read;
        public int Sends, Refreshes;
        public bool Expired, RejectRefresh;
        public HttpStatusCode Submission = HttpStatusCode.OK;
        static HttpResponseMessage Json(object data) => new(HttpStatusCode.OK) { Content = JsonContent.Create(data) };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var uri = request.RequestUri!;
            var query = QueryHelpers.ParseQuery(uri.Query);
            if (uri.AbsoluteUri == "https://oauth2.googleapis.com/token")
            {
                var fields = QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync(ct));
                Check(fields["client_id"] == "desktop" && fields["client_secret"] == "test-secret", "desktop credentials");
                if (fields["grant_type"] == "refresh_token")
                {
                    Refreshes++;
                    Check(fields["refresh_token"] == "test-refresh", "protected refresh token");
                    if (RejectRefresh) return new(HttpStatusCode.BadRequest);
                    return Json(new { access_token = "test-access", expires_in = 3600 });
                }
                var verifier = fields["code_verifier"].ToString();
                Check(WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))) == Challenge, "PKCE");
                Check(fields["redirect_uri"] == Local + "/auth/gmail" && fields["code"] == "test-code", "exchange");
                return Json(new { access_token = "test-access", expires_in = Expired ? 1 : 3600,
                    refresh_token = "test-refresh", scope = Scope });
            }
            const string root = "https://gmail.googleapis.com/gmail/v1/users/me/";
            Check(uri.AbsoluteUri.StartsWith(root) && request.Headers.Authorization?.ToString() == "Bearer test-access",
                "fixed Gmail endpoint and bearer token");
            var route = uri.GetLeftPart(UriPartial.Path)[root.Length..];
            if (route == "profile") return Json(new { emailAddress = Account, historyId = "100" });
            if (route == "messages")
            {
                Check(query["maxResults"] == "10", "bounded folder import");
                string id = query["labelIds"] == "INBOX" ? "in" : "out";
                return Json(new { messages = new[] { new { id } } });
            }
            if (route == "history")
            {
                if (query["startHistoryId"] == "101") return new(HttpStatusCode.NotFound);
                Check(query["startHistoryId"] == "100" && query["historyTypes"] == "messageAdded", "incremental start");
                if (query.TryGetValue("pageToken", out var pageToken) && pageToken == "second") return Json(new { historyId = "101" });
                var added = Enumerable.Range(1, 21).Select(i => new { message = new { id = "new" + i } });
                return Json(new { historyId = "101", nextPageToken = "second",
                    history = new[] { new { messagesAdded = added } } });
            }
            if (route == "messages/send")
            {
                Sends++;
                var content = await request.Content!.ReadFromJsonAsync<JsonElement>(ct);
                Check(content.GetProperty("threadId").GetString() == "conversation", "native reply");
                using var stream = new MemoryStream(WebEncoders.Base64UrlDecode(content.GetProperty("raw").GetString()!));
                using var mime = await MimeMessage.LoadAsync(stream, ct);
                Check(mime.From.Mailboxes.Single().Address == Owner && mime.To.Mailboxes.Single().Address == Peer &&
                      mime.InReplyTo == "in@example.invalid" && mime.References.Contains("in@example.invalid") &&
                      mime.Subject == "Hours" && mime.Headers["Auto-Submitted"] == "auto-replied", "reply headers");
                return Submission == HttpStatusCode.OK ? Json(new { id = "receipt" }) : new(Submission);
            }
            var key = route["messages/".Length..];
            var sent = key == "out";
            if (query["format"] == "metadata")
                return Json(new { id = key, labelIds = new[] { sent ? "SENT" : "INBOX" }, threadId = "conversation",
                    internalDate = "1730000000000", sizeEstimate = key == "big" ? 10_000_000 : 200 });
            Check(query["format"] == "raw" && key != "big", "check size before raw download");
            var text = $"From: {(sent ? Owner : Peer)}\r\nTo: {(sent ? Peer : Owner)}\r\nSubject: Hours\r\n" +
                       $"Message-ID: <{key}@example.invalid>\r\n\r\nWhen do you open?";
            return Json(new { raw = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(text)) });
        }
    }

    static HttpRequest Start(GmailSession session, Google google, bool send = false)
    {
        var browser = new DefaultHttpContext();
        var result = session.Begin(browser.Response, "desktop", "test-secret", send);
        var uri = new Uri(JsonSerializer.SerializeToElement(result).GetProperty("url").GetString()!);
        var query = QueryHelpers.ParseQuery(uri.Query);
        Check(uri.Host == "accounts.google.com" && !uri.Query.Contains("test-secret") &&
              query["scope"] == (send ? Read + " " + Send : Read) && query["code_challenge_method"] == "S256" &&
              query["redirect_uri"] == Local + "/auth/gmail", "consent scope and redirect");
        google.Challenge = query["code_challenge"].ToString();
        var callback = new DefaultHttpContext().Request;
        callback.QueryString = new QueryString("?state=" + query["state"] + "&code=test-code");
        callback.Headers.Cookie = browser.Response.Headers.SetCookie.ToString().Split(';')[0];
        return callback;
    }

    public static async Task Run()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var ct = CancellationToken.None;
            using var store = new DispatchStore(dir.FullName, Rules.Id(), Owner);
            var keys = new EphemeralDataProtectionProvider();
            var google = new Google();
            using var http = new HttpClient(google);
            var gmail = new GmailSession(store, keys, http, Local);
            var reply = new Envelope(Owner, Peer, "Hours", "Open at noon.", "reply@example.invalid",
                "in@example.invalid", "conversation", true);
            await Denied(() => Task.FromResult(Start(gmail, google, true)), 409);
            var invalid = Start(gmail, google);
            invalid.Headers.Cookie = "";
            await Denied(() => gmail.Complete(invalid, ct), 401);
            google.Account = Peer;
            await Denied(() => gmail.Complete(Start(gmail, google), ct), 403);
            Check(!gmail.Connected, "reject different mailbox");
            google.Account = Owner;
            google.Expired = true;
            var callback = Start(gmail, google);
            await gmail.Complete(callback, ct);
            await Denied(() => gmail.Complete(callback, ct), 401);
            Check(gmail.Connected && !gmail.CanSend, "read only");
            Check((await gmail.Submit(reply, ct)).State == Outcome.Failed && google.Sends == 0, "no implicit send");
            gmail = new GmailSession(store, keys, http, Local);
            Check(await gmail.Identify(ct) == Owner && google.Refreshes == 1, "refresh after restart");
            Check(!store.Get("gmail-auth", "").Contains("test-refresh"), "protected storage");
            var first = await gmail.Poll(null, ct);
            Check(first.Messages.Count == 2 && first.Messages.All(m => m.Historical && m.NativeThread == "conversation") &&
                first.Messages.Count(m => m.Outbound) == 1, "recent Inbox/Sent");
            var next = await gmail.Poll(first.Checkpoint, ct);
            Check(next.Messages.Count == 20 && !next.CaughtUp && next.Messages.All(m => !m.Historical), "bounded incremental sync");
            next = await gmail.Poll(next.Checkpoint, ct);
            Check(next.Messages.Count == 1 && !next.CaughtUp, "overflow");
            next = await gmail.Poll(next.Checkpoint, ct);
            Check(next.CaughtUp && next.Messages.Count == 0, "end of pages");
            var recovery = await gmail.Poll(next.Checkpoint, ct);
            Check(recovery.Messages.Count == 2 && recovery.Messages.All(m => m.Historical), "expired history resync");
            Check(await gmail.Fetch("gmail/big", ct) is { Safe: false }, "oversized message");

            await Denied(() => gmail.Complete(Start(gmail, google, true), ct), 403);
            Check(gmail.Connected && !gmail.CanSend, "declined send upgrade");
            google.Scope = Read + " " + Send;
            await gmail.Complete(Start(gmail, google, true), ct);
            await gmail.Validate(Owner, ct);
            Check(gmail.CanSend && await gmail.Submit(reply, ct) is { State: Outcome.Accepted, Reference: "receipt" }, "acceptance");
            google.Submission = HttpStatusCode.Forbidden;
            Check((await gmail.Submit(reply, ct)).State == Outcome.Failed, "definitive refusal");
            google.Submission = HttpStatusCode.BadGateway;
            Check((await gmail.Submit(reply, ct)).State == Outcome.Unknown && google.Sends == 3, "no retry on ambiguity");

            await gmail.Complete(Start(gmail, google, true), ct);
            google.RejectRefresh = true;
            await Denied(() => gmail.Identify(ct), 401);
            Check(!gmail.Connected && !gmail.CanSend, "expired credentials");
            var pending = Start(gmail, google);
            gmail.Disconnect();
            await Denied(() => gmail.Complete(pending, ct), 401);
            Console.WriteLine("PASS Gmail simulated OAuth, scope, refresh, history, thread replies and outcomes");
        }
        finally { dir.Delete(true); }
    }
}
