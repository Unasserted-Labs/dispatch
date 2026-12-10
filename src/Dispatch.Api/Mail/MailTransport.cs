using Dispatch.Domain;
using Dispatch.Persistence;
using MailKit.Security;
using MimeKit;

namespace Dispatch.Mail;

public sealed record OutboundEnvelope(string WorkspaceId, string DeliveryId, string DraftId, string ThreadId, string To, string Subject, string Body, string? InReplyTo, string[] References);
public sealed record SendReceipt(string State, string MessageId, string From, string Detail);

public sealed class MailTransport(MailSettings settings, DispatchStore store)
{
    public async Task<SendReceipt> Send(OutboundEnvelope envelope, CancellationToken ct)
    {
        var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse(Rules.Email(settings.From)));
        message.To.Add(MailboxAddress.Parse(Rules.Email(envelope.To)));
        message.Subject = Rules.Header(envelope.Subject);
        message.MessageId = "dispatch." + envelope.DeliveryId + "@dispatch.local";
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
        using var smtp = new MailKit.Net.Smtp.SmtpClient { Timeout = 30000 };
        await smtp.ConnectAsync(settings.SmtpHost, settings.SmtpPort, settings.SmtpPort == 465 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls, ct);
        await smtp.AuthenticateAsync(settings.Username, settings.Password, ct);
        await smtp.SendAsync(message, ct);
        // A successful SMTP acceptance is not proof of delivery to the recipient's inbox.
        try { await smtp.DisconnectAsync(true, ct); } catch (Exception ex) when (ex is IOException or OperationCanceledException) { }
        return new("Submitted", message.MessageId, settings.From, "Accepted by the SMTP server; final delivery is not confirmed.");
    }
}
