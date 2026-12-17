using Dispatch.Application;
using Dispatch.Domain;
using Dispatch.Persistence;
using MailKit;
using MailKit.Net.Imap;

namespace Dispatch.Mail;

public sealed class InboxMonitor(DispatchStore store, MailSettings settings)
{
    private sealed class MailboxGapException : Exception { }
    private sealed record HealthySync(string Workspace, DateTimeOffset At);
    private volatile HealthySync? healthy;
    private int failures;
    private bool catchingUp;
    public TimeSpan PollDelay => TimeSpan.FromSeconds(catchingUp ? 2 :
        Math.Min(900, settings.PollSeconds * (1 << Math.Min(4, failures))) + Random.Shared.NextDouble());

    public bool CanSend(string workspaceId) => !settings.LiveSending ||
        (healthy is { } sync && sync.Workspace == workspaceId &&
         sync.At.AddSeconds(settings.PollSeconds * 2 + 10) > DateTimeOffset.UtcNow &&
         store.Get("app", new AppSettings()).MailboxWorkspace == workspaceId);

    internal static async Task<ImapClient> Connect(MailSettings settings, CancellationToken ct)
    {
        var imap = new ImapClient { Timeout = 30000 };
        try
        {
            await imap.ConnectAsync(settings.ImapHost, settings.ImapPort, settings.Tls(settings.ImapPort), ct);
            await imap.AuthenticateAsync(settings.Username, settings.Password, ct);
            return imap;
        }
        catch { imap.Dispose(); throw; }
    }

    public async Task<object> TestConnection(CancellationToken ct)
    {
        if (settings.Username.Length == 0 || settings.Password.Length == 0 ||
            settings.SmtpHost.Length == 0 || settings.ImapHost.Length == 0)
            throw new DomainError("Configure both mail hosts and the account credentials on the Dispatch host first.");
        var stage = "IMAP connection";
        try
        {
            using var imap = await Connect(settings, ct);
            stage = "Inbox and Sent folder access";
            var sent = await imap.GetFolderAsync(settings.SentFolder, ct);
            await imap.Inbox.OpenAsync(FolderAccess.ReadOnly, ct);
            var inboxCount = imap.Inbox.Count;
            await sent.OpenAsync(FolderAccess.ReadOnly, ct);
            var sentCount = sent.Count;
            await imap.DisconnectAsync(true, ct);
            stage = "SMTP authentication";
            using var smtp = new MailKit.Net.Smtp.SmtpClient { Timeout = 30000 };
            await smtp.ConnectAsync(settings.SmtpHost, settings.SmtpPort, settings.Tls(settings.SmtpPort), ct);
            await smtp.AuthenticateAsync(settings.Username, settings.Password, ct);
            await smtp.DisconnectAsync(true, ct);
            return new { detail = $"Connected over TLS. Inbox ({inboxCount}), {settings.SentFolder} ({sentCount}) and SMTP authentication verified. No message sent." };
        }
        catch (Exception error) when (!ct.IsCancellationRequested)
        {
            throw new DomainError($"Could not verify {stage} ({error.GetType().Name}). Check host settings.");
        }
    }

    public async Task Poll(CancellationToken ct)
    {
        healthy = null;
        catchingUp = false;
        if (!settings.ReceiveEnabled) return;
        var workspaceId = store.Get("app", new AppSettings()).MailboxWorkspace;
        if (workspaceId.Length == 0)
        {
            store.Set("mail-status", "Select the workspace for this mailbox in Settings. Live sending is paused.");
            return;
        }
        try
        {
            using var imap = await Connect(settings, ct);
            var sent = await imap.GetFolderAsync(settings.SentFolder, ct);
            // Record both boundaries before enabling delivery, even if one folder has a backlog.
            var complete = await SyncFolder(workspaceId, imap.Inbox, false, ct);
            complete &= await SyncFolder(workspaceId, sent, true, ct);
            await imap.DisconnectAsync(true, ct);
            if (!complete)
            {
                catchingUp = true;
                store.Set("mail-status", "Catching up on IMAP changes. Live sending is paused.");
                return;
            }
            failures = 0;
            var now = DateTimeOffset.UtcNow;
            store.Set("mail-status", "Last successful IMAP sync: " + now.ToString("u") + " (Inbox and Sent)");
            healthy = new HealthySync(workspaceId, now);
        }
        catch (MailboxGapException)
        {
            failures++;
            store.Set("mail-status", "UIDVALIDITY changed for a large folder. Review mailbox and adjust Mail:ReplayLimit before resuming. Live sending paused.");
        }
        catch { failures++; throw; }
    }

    private static string Address(string? value) =>
        value != null && MimeKit.MailboxAddress.TryParse(value, out var address) ? address.Address.ToLowerInvariant() : "";

    private async Task<bool> SyncFolder(string workspaceId, IMailFolder folder, bool outbound, CancellationToken ct)
    {
        await folder.OpenAsync(FolderAccess.ReadOnly, ct);
        var key = Rules.Hash($"{workspaceId}|{settings.MailboxId}|{folder.FullName}");
        var saved = store.Read(workspaceId).MailboxCursors.SingleOrDefault(c => c.Id == key);
        var validity = folder.UidValidity;
        if (validity == 0) throw new InvalidDataException("Missing IMAP UIDVALIDITY.");
        if (saved is null || saved.Validity != validity)
        {
            // Reconcile an epoch change by replaying the folder as historical mail. Never
            // silently skip an unbounded gap and never generate replies from old mail.
            if (saved is not null && folder.Count > settings.ReplayLimit)
            {
                throw new MailboxGapException();
            }
            var boundary = folder.UidNext is { } next ? next.Id - 1L : folder.Count == 0 ? 0 :
                (await folder.FetchAsync(folder.Count - 1, -1, MessageSummaryItems.UniqueId, ct)).Last().UniqueId.Id;
            long start = boundary;
            if (saved is not null) start = 0;
            else if (settings.HistoryCount > 0 && folder.Count > 0)
            {
                var index = Math.Max(0, folder.Count - settings.HistoryCount);
                start = (await folder.FetchAsync(index, index, MessageSummaryItems.UniqueId, ct)).Single().UniqueId.Id - 1L;
            }
            saved = store.Update(workspaceId, w => {
                var cursor = w.MailboxCursors.SingleOrDefault(x => x.Id == key);
                if (cursor is null)
                {
                    cursor = new() { Id = key, MailboxId = settings.MailboxId, Folder = folder.FullName };
                    w.MailboxCursors.Add(cursor);
                }
                else Rules.Audit(w, "imap", "folder_epoch_replay", key);
                cursor.Validity = validity;
                cursor.ReplayThrough = boundary;
                cursor.LastUid = start;
                cursor.Version++;
                return cursor;
            });
        }
        if (saved.LastUid >= uint.MaxValue) throw new InvalidOperationException("The IMAP UID range is exhausted.");
        var from = new UniqueId((uint)saved.LastUid + 1);
        var summaries = await folder.FetchAsync(new UniqueIdRange(from, UniqueId.MaxValue),
            MessageSummaryItems.UniqueId | MessageSummaryItems.Size, ct);
        // A UID N:* range can include the previous final UID when N > the current last UID.
        var pending = summaries.Where(s => s.UniqueId.Id > saved.LastUid).OrderBy(s => s.UniqueId.Id).Take(21).ToArray();
        var batch = new List<(uint Uid, InboxItem Item)>();
        foreach (var summary in pending.Take(20))
        {
            var uid = summary.UniqueId.Id;
            var occurrence = $"{key}:{validity}:{uid}";
            InboxItem item;
            if (summary.Size is null or > 1024 * 1024)
            {
                // Route the hold to a known sender without fetching an oversized body.
                var headers = await folder.GetHeadersAsync(summary.UniqueId, ct);
                item = new() {
                    From = Address(headers["From"]), To = Address(headers["To"]),
                    Subject = "Message skipped", Reason = "Size unknown or over 1 MiB. Inspect in webmail."
                };
            }
            else
            {
                using var message = await folder.GetMessageAsync(summary.UniqueId, ct);
                item = MailReader.Read(message, settings.From, outbound);
            }
            item.Direction = outbound ? "Outbound" : "Inbound";
            item.MailboxId = settings.MailboxId;
            item.ExternalId = occurrence;
            if (item.MessageId.Length == 0) item.MessageId = $"missing.{Rules.Hash(occurrence)}@dispatch.invalid";
            item.Historical = uid <= saved.ReplayThrough;
            batch.Add((uid, item));
        }
        if (batch.Count != 0)
        {
            store.Update(workspaceId, w => {
                var cursor = Rules.Find(w.MailboxCursors, key);
                if (cursor.Validity != validity || cursor.LastUid != saved.LastUid) throw new DomainError("Cursor changed.", 409);
                foreach (var (uid, item) in batch)
                {
                    if (!w.MailReceipts.Any(r => r.Id == item.ExternalId))
                    {
                        InboxRouting.Receive(w, item);
                        w.MailReceipts.Add(new() { Id = item.ExternalId, CursorId = key, Validity = validity, Uid = uid, MessageId = item.MessageId });
                    }
                    cursor.LastUid = uid;
                }
                cursor.CheckedAt = DateTimeOffset.UtcNow;
                cursor.Version++;
                return true;
            });
        }
        return pending.Length <= 20;
    }
}
