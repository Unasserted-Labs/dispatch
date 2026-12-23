using Dispatch.Domain;
using Dispatch.Mail;
using Microsoft.AspNetCore.DataProtection;
using System.Text.Json;
using static Dispatch.Domain.Rules;

namespace Dispatch.Application;

public sealed partial class Mailbox
{
    bool Live => db.Get("live", false);
    bool Paused => db.Get("paused", false);
    int Days => db.Get("days", 30);
    string Reader => db.Get("reader", "none");
    string Sender => db.Get("sender", "none");
    IDataProtector Vault(string key) => protection.CreateProtector("connections", db.MailboxId, key);
    void Secret<T>(string key, T value) => db.Set(key, Vault(key).Protect(JsonSerializer.Serialize(value)));
    T Load<T>(string key) => JsonSerializer.Deserialize<T>(Vault(key).Unprotect(db.Get(key, "")))!;

    MailConnection Connection(string kind, string provider) => new(db.Address,
        providers.Get(kind, provider).Setup == "server" ? Load<MailServer>("server-" + kind) : null);
    IMailReader GetReader() => providers.Readers[providers.Get("reader", Reader).Id](Connection("reader", Reader));
    IMailSender GetSender() => providers.Senders[providers.Get("sender", Sender).Id](Connection("sender", Sender));
    // Migrate only the active mailbox, including when an older account is selected.
    void RetireGoogleConnection()
    {
        if (Reader != "gmail" && Sender != "gmail") return;
        db.Atomic(() =>
        {
            db.Use(c => c.Settings.Where(x => x.Key == "gmail-auth").ExecuteDelete());
            ClearMailSettings();
            ApplyMail("none", "none");
            db.Log("owner", "mail", "Gmail API retired. Reconnect with an app password in Settings.");
        });
    }
    void ClearMailSettings() =>
        db.Use(c => c.Settings.Where(x => x.Key == "server-reader" || x.Key == "server-sender" || x.Key == "checkpoint" || x.Key == "lastSync" || x.Key == "sentVisible").ExecuteDelete());
    void ApplyMail(string reader, string sender)
    {
        db.Use(c => c.Grants.ExecuteUpdate(u => u.SetProperty(x => x.Revoked, true)));
        SaveConfig("mail changed", Config with { Enabled = false, AutoSend = false });
        db.Set("transportVersion", Id());
        db.Set("reader", reader);
        db.Set("folders",Array.Empty<FolderInfo>());
        db.Set<int?>("unread",null);
        db.Set("sender", sender);
        db.Set("sync", "Not synced");
        db.Set("live", false);
        nextPoll = Now + 60000;
        db.Log(actor, "mail", "Connections changed. Local capture enabled.");
    }
    // Test the proposed credentials before touching a working account or its grants.
    async Task<object> ConnectMail(JsonElement input, CancellationToken ct)
    {
        if (Flag(input, "verify"))
        {
            if (db.Address == "local@example.invalid" || Required(input, "reader") != "imap" || Required(input, "sender") != "smtp")
                throw new DomainError("Choose a mailbox with IMAP and SMTP.");
            using var timer = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timer.CancelAfter(TimeSpan.FromSeconds(30));
            var stage = "IMAP";
            try
            {
                await new ImapReader(ParseServer(input, "imap", "reader"), db.Address).Identify(timer.Token);
                stage = "SMTP";
                await new SmtpSender(ParseServer(input, "smtp", "sender"), db.Address).Validate(db.Address, timer.Token);
            }
            catch (Exception ex) when (ex is not DomainError)
            {
                throw new DomainError($"{stage} login failed. Check the address, app password and network. Nothing changed.", 502);
            }
        }
        return ConfigureMail(input);
    }
    static MailServer ParseServer(JsonElement input, string key, string kind)
    {
        if (!input.TryGetProperty(key, out var raw)) throw new DomainError($"Configure {key} first.");
        var server = new MailServer(Required(raw, "host", 255), Number(raw, "port", 1, 65535, kind == "reader" ? 993 : 465),
            Required(raw, "username", 255), Required(raw, "password", 4096), Text(raw, "sentFolder", 200, "Sent"));
        server.Check();
        return server;
    }
    object ConfigureMail(JsonElement input)
    {
        var reader = Required(input, "reader");
        if (db.Address == "local@example.invalid") throw new DomainError("Create a mailbox with your email address first.");
        var sender = Required(input, "sender");
        db.Atomic(() =>
        {
            ClearMailSettings();
            foreach (var (kind, key) in new[] { ("reader", reader), ("sender", sender) })
            {
                if (key == "none") continue;
                var spec = providers.Get(kind, key);
                if (spec.Setup == "local") continue;
                if (spec.Setup != "server") throw new DomainError("Use the dedicated provider setup.", 409);
                Secret("server-" + kind, ParseServer(input, key, kind));
            }
            ApplyMail(reader, sender);
        });
        return Status();
    }
    object Delivery(JsonElement input)
    {
        var live = Flag(input, "live");
        if (live && (Sender == "none" || Text(input, "confirm") != db.Address))
            throw new DomainError("Connect a sender and confirm this account address.", 403);
        if (live != Live) SaveConfig("delivery changed", Config with { AutoSend = false });
        if (Live != live) db.Set("transportVersion", Id());
        db.Set("live", live);
        db.Log(actor, "delivery", live ? "Live delivery enabled" : "Local capture enabled");
        return Status();
    }
    object Pause(JsonElement input)
    {
        db.Set("paused", Flag(input, "paused", true));
        db.Log(actor, "delivery", Paused ? "All submissions paused" : "Submissions resumed");
        return Status();
    }
    object Retention(JsonElement input)
    {
        db.Set("days", Number(input, "days", 1, 365, 30));
        Expire();
        return Status();
    }
    void Expire()
    {
        var cutoff = Now - Days * 86400000L; db.Use(c => c.Messages.Where(x => x.Imported < cutoff && x.Direction != "drafts").ExecuteDelete());
        db.Use(c => c.Jobs.Where(x => x.At < cutoff && x.Status != "Queued" && x.Status != "Running").ExecuteDelete());
        db.Use(c => c.Activity.Where(x => x.At < cutoff).ExecuteDelete());
    }
    object Purge()
    {
        db.Atomic(() =>
        {
            db.Use(c => c.Messages.Where(x => x.Direction != "drafts").ExecuteDelete());
            db.Set("live", false);
            db.Set("paused", true);
            db.Use(c => c.Jobs.ExecuteDelete());
            db.Set("attention",Array.Empty<Work>());
            db.Log(actor, "retention", "History removed. Delivery paused.");
        });
        return Status();
    }

    async Task<object> TestMail(CancellationToken ct)
    {
        if (Reader == "none" && Sender == "none") throw new DomainError("No mail connections to test.", 409);
        using var timer = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timer.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            if (Reader != "none" && await GetReader().Identify(timer.Token) != db.Address) throw new DomainError("Mailbox mismatch.", 403);
            if (Sender != "none") await GetSender().Validate(db.Address, timer.Token);
            return new { ok = true };
        }
        catch (Exception ex) when (ex is not DomainError) { throw new DomainError("Mail connection failed. Check server, TLS and credentials.", 502); }
    }

    async Task<object> Sync(CancellationToken ct)
    {
        var reader = GetReader();
        using var timer = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timer.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            var page = await reader.Poll(db.Get<string?>("checkpoint", null), timer.Token);
            var added = 0;
            db.Atomic(() =>
            {
                foreach (var letter in page.Messages.OrderBy(m => m.At))
                    if (Import(letter) != null) added++;
                db.Set("checkpoint", page.Checkpoint);
                db.Set("lastSync", Now);
                db.Set("unread",page.Unread);
                db.Set("sentVisible", page.SentVisible);
                db.Set("sync", !page.CaughtUp ? "Catching up" : page.SentVisible ? "Up to date" : "Inbox only");
                Expire();
            });
            return new { added, page.CaughtUp, page.SentVisible };
        }
        catch (Exception ex)
        {
            db.Set("sync", "Sync failed");
            db.Log("mail", "sync", "Sync failed. Check the connection.");
            if (ex is DomainError) throw;
            throw new DomainError("Sync failed. Check server, TLS and credentials.", 502);
        }
    }
}
