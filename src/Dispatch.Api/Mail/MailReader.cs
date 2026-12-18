using Dispatch.Domain;
using MimeKit;
using MimeKit.Text;
using System.Text;

namespace Dispatch.Mail;

internal static class MailReader
{
    // Tokenize into plain text, never render original HTML or resolve external content.
    private static string Text(string html)
    {
        var result = new StringBuilder();
        using var input = new StringReader(html);
        var tokens = new HtmlTokenizer(input) { DecodeCharacterReferences = true };
        string? ignore = null;
        while (result.Length <= 30000 && tokens.ReadNextToken(out var token))
        {
            if (token is HtmlTagToken tag)
            {
                var name = tag.Name.ToLowerInvariant();
                if (tag.IsEndTag && name == ignore) ignore = null;
                else if (ignore is null && !tag.IsEndTag && name is "style" or "script" or "head") ignore = name;
                else if (name == "blockquote" && !tag.IsEndTag) break;
                else if (name is "p" or "div" or "br" or "li") result.AppendLine();
            }
            else if (ignore is null && token is HtmlDataToken data) result.Append(data.Data);
        }
        return result.ToString().Trim();
    }

    public static InboxItem Read(MimeMessage message, string mailbox, bool outbound)
    {
        var senders = message.From.Mailboxes.ToArray();
        var recipients = message.To.Mailboxes.ToArray();
        var replyTo = message.ReplyTo.Mailboxes.ToArray();
        var from = senders.Length == 1 ? senders[0].Address.ToLowerInvariant() : "";
        var to = recipients.Length == 1 ? recipients[0].Address.ToLowerInvariant() : "";
        var auto = message.Headers["Auto-Submitted"] is { } value && !value.Equals("no", StringComparison.OrdinalIgnoreCase);
        auto |= message.Headers["Precedence"]?.ToLowerInvariant() is "bulk" or "list" or "junk";
        auto |= message.Body?.ContentType.MimeType.Equals("multipart/report", StringComparison.OrdinalIgnoreCase) == true;
        var raw = message.TextBody ?? (message.HtmlBody is { } html ? Text(html) : "");
        var status = message.BodyParts.OfType<MessageDeliveryStatus>().FirstOrDefault();
        var failed = status?.StatusGroups.FirstOrDefault(g => g["Action"] == "failed" && g["Status"]?.StartsWith("5.") == true);
        var body = InventoryGuard.Redact(raw);
        var item = new InboxItem {
            MessageId = message.MessageId ?? "", From = from, To = to,
            Subject = InventoryGuard.Redact((message.Subject ?? "(no subject)").Replace('\r', ' ').Replace('\n', ' ')),
            Body = body[..Math.Min(body.Length, 30000)], InReplyTo = message.InReplyTo,
            References = message.References.TakeLast(50).ToArray(), ReplyTo = replyTo.FirstOrDefault()?.Address ?? "",
            Automatic = auto || body.Length > 30000 || string.IsNullOrWhiteSpace(body),
            At = message.Date == DateTimeOffset.MinValue ? DateTimeOffset.UtcNow : message.Date.ToUniversalTime(),
            AttachmentTypes = message.Attachments.Take(20).Select(a => a.ContentType.MimeType).ToArray(),
            BounceRecipient = failed?["Final-Recipient"]?.Split(';').Last().Trim().ToLowerInvariant() ?? ""
        };
        if (from == "" || to == "" || (outbound ? from : to) != mailbox || message.Cc.Count != 0 || message.Bcc.Count != 0)
            item.Reason = "Sender or recipient does not match a single mailbox conversation.";
        else if (!outbound && message.ReplyTo.Count > 0 &&
            (replyTo.Length != 1 || !item.ReplyTo.Equals(from, StringComparison.OrdinalIgnoreCase)))
            item.Reason = "Reply-To differs from the sender. Verify the recipient in webmail.";
        return item;
    }
}
