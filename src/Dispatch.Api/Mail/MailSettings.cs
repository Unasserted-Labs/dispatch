using Dispatch.Domain;

namespace Dispatch.Mail;

public sealed class MailSettings(IConfiguration configuration)
{
    public bool LiveSending => configuration.GetValue<bool>("Mail:LiveSendingEnabled");
    public bool ReceiveEnabled => configuration.GetValue<bool>("Mail:ReceiveEnabled");
    public string From => configuration["Mail:From"] ?? "capture@dispatch.local";
    public string SmtpHost => configuration["Mail:SmtpHost"] ?? "";
    public int SmtpPort => configuration.GetValue("Mail:SmtpPort", 465);
    public string ImapHost => configuration["Mail:ImapHost"] ?? "";
    public int ImapPort => configuration.GetValue("Mail:ImapPort", 993);
    public string Username => configuration["Mail:Username"] ?? "";
    public string Password => configuration["Mail:Password"] ?? "";
    public string Identity => Rules.Hash($"{(LiveSending ? "smtp" : "capture")}|{From}|{SmtpHost}|{SmtpPort}|{Username}");
    public object PublicStatus => new { mode = LiveSending ? "SMTP — real delivery" : "Capture — no external email", from = From, receiveEnabled = ReceiveEnabled,
        smtpConfigured = SmtpHost.Length > 0, imapConfigured = ImapHost.Length > 0,
        detail = "Live credentials are read only from environment variables or .NET user secrets. No plaintext password is returned to the browser or agents." };
    public void Validate()
    {
        Rules.Email(From);
        if (LiveSending && (SmtpHost.Length == 0 || Username.Length == 0 || Password.Length == 0)) throw new InvalidOperationException("Live SMTP requires Mail:SmtpHost, Username, Password and From.");
        if (ReceiveEnabled && (ImapHost.Length == 0 || Username.Length == 0 || Password.Length == 0)) throw new InvalidOperationException("IMAP receiving requires Mail:ImapHost, Username and Password.");
    }
}
