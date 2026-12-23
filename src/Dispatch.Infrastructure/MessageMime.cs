using System.Text;
using Dispatch.Domain;
using MimeKit;
using MimeKit.Text;

namespace Dispatch.Mail;

public static class MessageMime
{
    public const int MaxBytes = 1_048_576;
    const int MaxBody = 30_000;

    // Convert to text locally. Never render provider HTML or resolve remote content.
    static string Text(string html)
    {
        var result = new StringBuilder();
        using var input = new StringReader(html);
        var tokens = new HtmlTokenizer(input) { DecodeCharacterReferences = true };
        string? ignore = null;
        while (result.Length <= MaxBody && tokens.ReadNextToken(out var token))
        {
            if (token is HtmlTagToken tag)
            {
                var name = tag.Name.ToLowerInvariant();
                if (tag.IsEndTag && name == ignore) ignore = null;
                else if (ignore is null && !tag.IsEndTag && name is "style" or "script" or "head") ignore = name;
                else if (name is "p" or "div" or "br" or "li") result.AppendLine();
            }
            else if (ignore is null && token is HtmlDataToken data) result.Append(data.Data);
        }
        return result.ToString().Trim();
    }

    static string One(InternetAddressList addresses) =>
        addresses.Count == 1 && addresses[0] is MailboxAddress address &&
        address.Address.Length <= 254 && !address.Address.Any(char.IsControl)
            ? address.Address.ToLowerInvariant() : "";

    public static Letter Read(MimeMessage message, string identity, string external, bool outbound)
    {
        var from = One(message.From);
        var to = One(message.To);
        var auto = message.Headers["Auto-Submitted"] is { } value && !value.Equals("no", StringComparison.OrdinalIgnoreCase);
        auto |= message.Headers["Precedence"]?.ToLowerInvariant() is "bulk" or "list" or "junk";
        auto |= message.Headers.Contains("List-Id") || message.Headers["Return-Path"]?.Trim() == "<>";
        auto |= message.Body?.ContentType.MimeType.Equals("multipart/report", StringComparison.OrdinalIgnoreCase) == true;
        auto |= from.StartsWith("mailer-daemon@") || from.StartsWith("postmaster@");
        var status = message.BodyParts.OfType<MessageDeliveryStatus>().FirstOrDefault();
        var failed = status?.StatusGroups.FirstOrDefault(g => g["Action"] == "failed" && g["Status"]?.StartsWith("5.") == true);
        var bounce = failed?["Final-Recipient"]?.Split(';').Last().Trim().ToLowerInvariant();
        var body = message.TextBody ?? (message.HtmlBody is { } html ? Text(html) : "");
        var subject = new string((message.Subject ?? "(no subject)").Where(c => !char.IsControl(c)).Take(500).ToArray());
        var safe = !outbound && !auto && status == null && !message.Attachments.Any() &&
            !string.IsNullOrWhiteSpace(body) && body.Length <= MaxBody &&
            from != "" && from != identity && to == identity && message.Cc.Count == 0 && message.Bcc.Count == 0 &&
            (message.ReplyTo.Count == 0 || One(message.ReplyTo) == from) &&
            !string.IsNullOrWhiteSpace(message.MessageId);
        var at = message.Date == DateTimeOffset.MinValue ? Rules.Now : message.Date.ToUnixTimeMilliseconds();
        return new(external, message.MessageId ?? $"missing.{Rules.Hash(external)}@dispatch.invalid", from, to,
            subject, body[..Math.Min(body.Length, MaxBody)], at, outbound, safe,
            message.InReplyTo ?? message.References.LastOrDefault(), Bounce: bounce);
    }

    public static MimeMessage Compose(Envelope envelope)
    {
        var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse(Rules.Email(envelope.From)));
        message.To.Add(MailboxAddress.Parse(Rules.Email(envelope.To)));
        message.Subject = Rules.Header(envelope.Subject);
        message.MessageId = Rules.Header(envelope.MessageId);
        message.Date = DateTimeOffset.UtcNow;
        if (!string.IsNullOrEmpty(envelope.InReplyTo))
        {
            message.InReplyTo = Rules.Header(envelope.InReplyTo);
            message.References.Add(message.InReplyTo);
        }
        if (envelope.Automatic) message.Headers.Add("Auto-Submitted", "auto-replied");
        message.Body = new TextPart("plain") { Text = envelope.Body };
        return message;
    }
}
