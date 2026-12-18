using System.Text.Json.Serialization;
using Dispatch.Domain;
using MailKit.Security;

namespace Dispatch.Mail;

// One immutable snapshot per connection. Only the owner-facing DTO leaves the server.
public sealed record MailSettings
{
    [ConfigurationKeyName("LiveSendingEnabled")]
    public bool LiveSending { get; init; }
    public bool ReceiveEnabled { get; init; }
    public string From { get; init; } = "capture@dispatch.local";
    public string DisplayName { get; init; } = "";
    public string SmtpHost { get; init; } = "";
    public int SmtpPort { get; init; } = 465;
    public string ImapHost { get; init; } = "";
    public int ImapPort { get; init; } = 993;
    public string Username { get; init; } = "";
    [JsonIgnore] public string Password { get; init; } = "";
    public string SentFolder { get; init; } = "Sent";
    public bool AppendSent { get; init; }
    public int PollSeconds { get; init; } = 60;
    public int ReplayLimit { get; init; } = 200;
    public int HistoryCount { get; init; }
    public bool ImplicitTls { get; init; }
    public override string ToString() => "MailSettings (redacted)";
    public MailSettings Checked()
    {
        if (new[] { From, DisplayName, SmtpHost, ImapHost, Username, SentFolder }.Any(x => x == null || x.Length > 500 || x.Any(char.IsControl)))
            throw new DomainError("Enter a valid address, login, host and folder.");
        if (SmtpPort is < 1 or > 65535 || ImapPort is < 1 or > 65535)
            throw new DomainError("Ports must be between 1 and 65535.");
        if (PollSeconds is < 2 or > 300 || HistoryCount is < 0 or > 200 || ReplayLimit is < 1 or > 10000)
            throw new DomainError("Check the polling interval and history limits.");
        foreach (var host in new[] { SmtpHost, ImapHost })
            if (host.Length > 0 && Uri.CheckHostName(host) == UriHostNameType.Unknown)
                throw new DomainError("Enter a hostname without a URL scheme, path or port.");
        var result = this with { From = Rules.Email(From.Trim()), Username = Username.Trim(), SentFolder = SentFolder.Trim() };
        result.Validate();
        return result;
    }

    public SecureSocketOptions Tls(int port) => ImplicitTls || port is 465 or 993 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls;
    [JsonIgnore] public string MailboxId => Rules.Hash($"{ImapHost}|{ImapPort}|{From}|{Username}");
    [JsonIgnore] public string Identity => Rules.Hash($"{(LiveSending ? "smtp" : "capture")}|{MailboxId}|{SmtpHost}|{SmtpPort}|{DisplayName}|{SentFolder}|{AppendSent}");
    [JsonIgnore] public object PublicStatus => new {
        mode = LiveSending ? "SMTP — real delivery" : "Capture — no external email", from = From, receiveEnabled = ReceiveEnabled,
        smtpConfigured = SmtpHost.Length > 0, imapConfigured = ImapHost.Length > 0,
        sentFolder = SentFolder, appendSent = AppendSent, pollSeconds = PollSeconds,
        detail = "Live sending requires a healthy Inbox and Sent sync for the selected workspace. Credentials stay on the host."
    };
    public void Validate()
    {
        if (LiveSending && (!ReceiveEnabled || SmtpHost.Length == 0 || From.EndsWith("@dispatch.local", StringComparison.OrdinalIgnoreCase)))
            throw new DomainError("Live sending requires an SMTP host, real sender address and incoming sync.");
        if (ReceiveEnabled && (ImapHost.Length == 0 || Username.Length == 0 || Password.Length == 0 ||
            string.IsNullOrWhiteSpace(SentFolder) || SentFolder.Equals("INBOX", StringComparison.OrdinalIgnoreCase)))
            throw new DomainError("Incoming sync requires an IMAP host, username, password and separate Sent folder.");
    }
}
