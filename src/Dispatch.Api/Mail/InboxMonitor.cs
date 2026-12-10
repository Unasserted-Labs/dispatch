using Dispatch.Application;
using Dispatch.Domain;
using Dispatch.Persistence;
using MailKit;
using MailKit.Security;

namespace Dispatch.Mail;

internal sealed record InboxCursor(uint Validity, uint LastUid);

public sealed class InboxMonitor(DispatchStore store, MailSettings settings)
{
    public async Task Poll(CancellationToken ct)
    {
        if (!settings.ReceiveEnabled) return;
        var workspaceId = store.Get("app", new AppSettings()).MailboxWorkspace;
        if (workspaceId.Length == 0) { store.Set("mail-status", "Select the workspace for this mailbox in Settings."); return; }
        store.Read(workspaceId);
        using var imap = new MailKit.Net.Imap.ImapClient { Timeout = 30000 };
        await imap.ConnectAsync(settings.ImapHost, settings.ImapPort, settings.ImapPort == 993 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls, ct);
        await imap.AuthenticateAsync(settings.Username, settings.Password, ct);
        var inbox = imap.Inbox; await inbox.OpenAsync(FolderAccess.ReadOnly, ct);
        var key = "imap-cursor-" + Rules.Hash(settings.ImapHost + "|" + settings.Username + "|" + workspaceId);
        var cursor = store.Get<InboxCursor?>(key, null);
        if (cursor is null || cursor.Validity != inbox.UidValidity)
        {
            // First connection starts at the current boundary. V0 never silently imports an entire historical inbox.
            var next = inbox.UidNext?.Id ?? 1u;
            store.Set(key, new InboxCursor(inbox.UidValidity, next > 0 ? next - 1 : 0));
            store.Set("mail-status", "IMAP connected. Monitoring new messages; existing mailbox history was not imported.");
            await imap.DisconnectAsync(true, ct); return;
        }
        if (cursor.LastUid == uint.MaxValue) throw new InvalidOperationException("The IMAP UID range is exhausted.");
        var summaries = await inbox.FetchAsync(new UniqueIdRange(new UniqueId(cursor.LastUid + 1), UniqueId.MaxValue), MessageSummaryItems.UniqueId | MessageSummaryItems.Size, ct);
        foreach (var summary in summaries.OrderBy(s => s.UniqueId.Id).Take(20))
        {
            var externalId = key + ":" + cursor.Validity + ":" + summary.UniqueId.Id;
            if (summary.Size > 1024 * 1024)
            {
                store.Update(workspaceId, w => {
                    if (!w.Quarantine.Any(q => q.ExternalId == externalId)) w.Quarantine.Add(new() { ExternalId = externalId, Subject = "Oversized incoming message", Reason = "Message exceeds the 1 MiB v0 limit; inspect it in your original mailbox. No body or attachment was downloaded." });
                    return true;
                });
            }
            else
            {
                var message = await inbox.GetMessageAsync(summary.UniqueId, ct);
                var senders = message.From.Mailboxes.ToArray();
                var from = senders.Length == 1 ? senders[0].Address.ToLowerInvariant() : "";
                var auto = message.Headers["Auto-Submitted"] is { } submitted && !submitted.Equals("no", StringComparison.OrdinalIgnoreCase);
                auto |= message.Headers["Precedence"]?.ToLowerInvariant() is "bulk" or "list" or "junk";
                auto |= message.Body?.ContentType.MimeType.Equals("multipart/report", StringComparison.OrdinalIgnoreCase) == true;
                var body = message.TextBody;
                var item = new InboxItem { ExternalId = externalId, MessageId = message.MessageId ?? externalId,
                    From = from, To = settings.From, Subject = (message.Subject ?? "(no subject)").Replace('\r', ' ').Replace('\n', ' '),
                    Body = body is null ? "[HTML-only email: inspect the original in your mailbox. V0 does not render HTML or load remote images.]" : body[..Math.Min(body.Length, 30000)],
                    InReplyTo = message.InReplyTo, References = message.References.TakeLast(50).ToArray(), Automatic = auto || body is null, At = DateTimeOffset.UtcNow };
                if (body?.Length > 30000) item.Automatic = true; // Incomplete text must not trigger an automatic AI interpretation.
                store.Update(workspaceId, w => InboxRouting.Receive(w, item));
            }
            cursor = cursor with { LastUid = summary.UniqueId.Id }; store.Set(key, cursor);
        }
        store.Set("mail-status", "Last successful IMAP sync: " + DateTimeOffset.UtcNow.ToString("u"));
        await imap.DisconnectAsync(true, ct);
    }
}
