using System.Text.Json;
using Dispatch.Application;
using Dispatch.Domain;
using Dispatch.Persistence;
using Microsoft.AspNetCore.DataProtection;

namespace Dispatch.Mail;

// An owner can replace a mailbox at runtime. Serialize changes with sync and submission,
// and give each new connection its own (initially unhealthy) Inbox/Sent monitor.
public sealed class ConnectionSettings
{
    public sealed record Runtime(MailSettings Mail, InboxMonitor Inbox, MailTransport Transport,
        DispatchService Service, [property: System.Text.Json.Serialization.JsonIgnore] string? ApiKey,
        string Revision, bool LocalMail, bool LocalKey)
    {
        public override string ToString() => "Connection runtime (redacted)";
    }

    private sealed record Saved(MailSettings? Mail, string? Password, string? ApiKey, string Revision)
    {
        public override string ToString() => "Saved connections (redacted)";
    }
    private readonly DispatchStore store;
    private readonly IDataProtectionProvider protection;
    private readonly IDataProtector protector;
    private readonly IConfiguration host;
    private volatile Runtime current;
    public Runtime Current => current;
    internal SemaphoreSlim Gate { get; } = new(1, 1);
    internal SemaphoreSlim Wake { get; } = new(0, 1);

    public ConnectionSettings(DispatchStore store, IConfiguration host, IDataProtectionProvider protection)
    {
        this.store = store;
        this.host = host;
        this.protection = protection;
        protector = protection.CreateProtector("Dispatch.LocalConnections.v1");
        var encrypted = store.Get("connections-v1", "");
        var saved = encrypted == "" ? new Saved(null, null, null, "host") :
            JsonSerializer.Deserialize<Saved>(protector.Unprotect(encrypted), DispatchStore.Json)!;
        current = Build(saved);
    }

    private Runtime Build(Saved saved)
    {
        var mail = saved.Mail is null ? host.GetSection("Mail").Get<MailSettings>() ?? new() :
            saved.Mail with { Password = saved.Password ?? "" };
        mail = mail.Checked();
        var key = saved.ApiKey ?? host["OpenAI:ApiKey"] ?? Environment.GetEnvironmentVariable("OPENAI_API_KEY");
        return new(mail, new(store, mail), new(mail, store), new(store, mail, protection),
            string.IsNullOrEmpty(key) ? null : key, saved.Revision, saved.Mail != null, saved.ApiKey != null);
    }

    private static string Secret(JsonElement input, string name)
    {
        if (!input.TryGetProperty(name, out var value)) return "";
        if (value.ValueKind != JsonValueKind.String || value.GetString() is not { Length: <= 4096 } secret ||
            secret.Any(char.IsControl)) throw new DomainError("Invalid credential.");
        return secret;
    }

    private static MailSettings Candidate(JsonElement input, Runtime active)
    {
        var previous = active.Mail;
        var proposed = input.Deserialize<MailSettings>(DispatchStore.Json) ?? throw new DomainError("Mailbox required.");
        var password = Secret(input, "password");
        if (password.Length == 0 && !Rules.Flag(input, "clearPassword") && previous.Password.Length > 0)
        {
            if (previous.ImapHost != proposed.ImapHost || previous.SmtpHost != proposed.SmtpHost ||
                previous.Username != proposed.Username || previous.SmtpPort != proposed.SmtpPort ||
                previous.ImapPort != proposed.ImapPort || previous.ImplicitTls != proposed.ImplicitTls)
                throw new DomainError("Re-enter the password when changing the login, hosts, ports or TLS.");
            password = previous.Password;
        }
        return (proposed with { Password = password }).Checked();
    }

    public Task<object> Test(JsonElement? input, CancellationToken ct)
    {
        var snapshot = current;
        var probe = input.HasValue ? new InboxMonitor(store, Candidate(input.Value, snapshot)) : snapshot.Inbox;
        return probe.TestConnection(ct);
    }

    public async Task Save(JsonElement body, AppSettings app, CancellationToken ct)
    {
        await Gate.WaitAsync(ct);
        try
        {
            var active = current;
            if (body.TryGetProperty("revision", out _) && Rules.Text(body, "revision") != active.Revision)
                throw new DomainError("Settings changed. Reopen Settings before saving.", 409);
            if (store.List().Any(h => store.Read(h.Id).ReplyJobs.Any(j => j.State == "Running")))
                throw new DomainError("Wait for active drafting to finish before changing providers.", 409);
            var mail = body.TryGetProperty("mail", out var input) ? Candidate(input, active) : active.Mail;
            if (mail.LiveSending && app.MailboxWorkspace.Length == 0)
                throw new DomainError("Select the workspace for incoming mail before enabling live delivery.");
            if (mail.LiveSending && (!active.Mail.LiveSending || mail.Identity != active.Mail.Identity) && !Rules.Flag(body, "confirmLive"))
                throw new DomainError("Confirm live SMTP delivery before saving.");
            var key = Secret(body, "apiKey").Trim();
            if (key == "") key = Rules.Flag(body, "clearApiKey") ? "" : active.ApiKey ?? "";
            var localMail = active.LocalMail || mail != active.Mail;
            var localKey = active.LocalKey || key != (active.ApiKey ?? "");
            var saved = new Saved(localMail ? mail : null, localMail ? mail.Password : null,
                localKey ? key : null, Guid.NewGuid().ToString("N"));
            var next = Build(saved);
            store.SetMany(("app", app), ("ai-paused", ""),
                ("mail-status", mail.ReceiveEnabled ? "Waiting for Inbox and Sent sync." : "Inbox monitoring is off."),
                ("connections-v1", protector.Protect(JsonSerializer.Serialize(saved, DispatchStore.Json))));
            current = next;
            if (Wake.CurrentCount == 0) Wake.Release();
        }
        finally { Gate.Release(); }
    }
}
