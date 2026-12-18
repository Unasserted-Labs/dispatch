using Dispatch.Domain;
using Dispatch.Persistence;
using MailKit;
using MailKit.Net.Smtp;
using MimeKit;

namespace Dispatch.Mail;

public sealed record OutboundEnvelope(string WorkspaceId, string DeliveryId, string DraftId, string ThreadId, string To, string Subject, string Body, string? InReplyTo, string[] References);
public sealed record SendReceipt(string State, string MessageId, string From, string Detail);

public sealed class MailRejectedException(string message, bool transient) : Exception(message)
{
    public bool IsTransient { get; } = transient;
}

public sealed class MailTransport(MailSettings settings, DispatchStore store)
{
    public async Task<SendReceipt> Send(OutboundEnvelope envelope, CancellationToken ct)
    {
        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(settings.DisplayName, settings.From));
        message.ReplyTo.AddRange(message.From);
        message.To.Add(MailboxAddress.Parse(Rules.Email(envelope.To)));
        message.Subject = Rules.Header(envelope.Subject);
        message.MessageId = "dispatch." + envelope.DeliveryId + settings.From[settings.From.LastIndexOf('@')..];
        message.Date = DateTimeOffset.UtcNow;
        if (!string.IsNullOrEmpty(envelope.InReplyTo)) message.InReplyTo = envelope.InReplyTo;
        foreach (var reference in envelope.References.TakeLast(30)) message.References.Add(reference);
        message.Headers.Add("X-Dispatch-Delivery", envelope.DeliveryId);
        message.Body = new TextPart("plain") { Text = envelope.Body };
        if (!settings.LiveSending)
        {
            var directory = Path.Combine(store.DataDirectory, "captured-mail"); Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, envelope.DeliveryId + ".eml");
            if (!File.Exists(path))
            {
                await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                await message.WriteToAsync(file, ct); await file.FlushAsync(ct);
            }
            return new("Captured", message.MessageId, settings.From, "Saved locally as .eml. No external email was sent.");
        }
        if (envelope.Body.Contains("[DEMO DRAFT", StringComparison.Ordinal)) throw new InvalidOperationException("Replace the demo placeholder before using real delivery.");
        using var smtp = new SmtpClient { Timeout = 30000 };
        try
        {
            await smtp.ConnectAsync(settings.SmtpHost, settings.SmtpPort, settings.Tls(settings.SmtpPort), ct);
            await smtp.AuthenticateAsync(settings.Username, settings.Password, ct);
            await smtp.SendAsync(message, ct);
        }
        catch (SmtpCommandException error) when ((int)error.StatusCode is >= 400 and < 600)
        {
            throw new MailRejectedException($"SMTP refused submission with status {(int)error.StatusCode}.", (int)error.StatusCode < 500);
        }

        // No exception after acceptance may turn filing the sent copy into a retry of SMTP.
        var detail = "Accepted by the SMTP server. Final delivery is not confirmed.";
        try { await smtp.DisconnectAsync(true, ct); } catch (Exception) { /* Accepted. */ }
        if (settings.AppendSent)
        {
            try
            {
                using var imap = await InboxMonitor.Connect(settings, ct);
                var sent = await imap.GetFolderAsync(settings.SentFolder, ct);
                await sent.AppendAsync(message, MessageFlags.Seen, ct);
                await imap.DisconnectAsync(true, ct);
            }
            catch (Exception)
            {
                detail += " Could not confirm Sent filing. Check the provider. Do not resend.";
            }
        }
        return new("Submitted", message.MessageId, settings.From, detail);
    }
}
