using Dispatch.Domain;
using MailKit.Security;

namespace Dispatch.Mail;

// Snapshot the transport at startup. A settings reload must never change the
// account between approval validation and SMTP submission.
public sealed class MailSettings(IConfiguration configuration)
{
    public bool LiveSending { get; } = configuration.GetValue<bool>("Mail:LiveSendingEnabled");
    public bool ReceiveEnabled { get; } = configuration.GetValue<bool>("Mail:ReceiveEnabled");
    public string From { get; } = Rules.Email(configuration["Mail:From"] ?? "capture@dispatch.local");
    public string DisplayName { get; } = Rules.Header(configuration["Mail:DisplayName"] ?? "");
    public string SmtpHost { get; } = configuration["Mail:SmtpHost"] ?? "";
    public int SmtpPort { get; } = configuration.GetValue("Mail:SmtpPort", 465);
    public string ImapHost { get; } = configuration["Mail:ImapHost"] ?? "";
    public int ImapPort { get; } = configuration.GetValue("Mail:ImapPort", 993);
    public string Username { get; } = configuration["Mail:Username"] ?? "";
    public string Password { get; } = configuration["Mail:Password"] ?? "";
    public string SentFolder { get; } = configuration["Mail:SentFolder"] ?? "Sent";
    public bool AppendSent { get; } = configuration.GetValue<bool>("Mail:AppendSent");
    public int PollSeconds { get; } = Math.Clamp(configuration.GetValue("Mail:PollSeconds", 60), 2, 300);
    public int ReplayLimit { get; } = Math.Clamp(configuration.GetValue("Mail:ReplayLimit", 200), 1, 10000);
    public int HistoryCount { get; } = Math.Clamp(configuration.GetValue("Mail:HistoryCount", 0), 0, 200);
    private readonly bool implicitTls = configuration.GetValue<bool>("Mail:ImplicitTls");
    public SecureSocketOptions Tls(int port) => implicitTls || port is 465 or 993 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls;
    public string MailboxId => Rules.Hash($"{ImapHost}|{ImapPort}|{From}|{Username}");
    public string Identity => Rules.Hash($"{(LiveSending ? "smtp" : "capture")}|{MailboxId}|{SmtpHost}|{SmtpPort}|{DisplayName}|{SentFolder}|{AppendSent}");
    public object PublicStatus => new {
        mode = LiveSending ? "SMTP — real delivery" : "Capture — no external email", from = From, receiveEnabled = ReceiveEnabled,
        smtpConfigured = SmtpHost.Length > 0, imapConfigured = ImapHost.Length > 0,
        sentFolder = SentFolder, appendSent = AppendSent, pollSeconds = PollSeconds,
        detail = "Live sending requires a healthy Inbox and Sent sync for the selected workspace. Credentials stay on the host."
    };
    public void Validate()
    {
        if (LiveSending && (!ReceiveEnabled || SmtpHost.Length == 0 || From.EndsWith("@dispatch.local", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Live SMTP requires Mail:SmtpHost, From and ReceiveEnabled.");
        if (ReceiveEnabled && (ImapHost.Length == 0 || Username.Length == 0 || Password.Length == 0 ||
            string.IsNullOrWhiteSpace(SentFolder) || SentFolder.Equals("INBOX", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("IMAP requires Mail:ImapHost, Username, Password and a separate Sent folder.");
    }
}
