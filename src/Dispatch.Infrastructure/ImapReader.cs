using System.Text.Json;
using Dispatch.Domain;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Security;

namespace Dispatch.Mail;

public sealed partial class ImapReader(MailServer server, string identity) : IMailReader
{
    const int PageSize = 20;
    const int InitialHistory = 50;
    record Cursor(uint Validity, uint LastUid, uint HistoricalThrough);
    record Checkpoint(Cursor? Inbox, Cursor? Sent);

    async Task<ImapClient> Connect(CancellationToken ct)
    {
        server.Check();
        var client = new ImapClient { Timeout = 30_000 };
        try
        {
            await client.ConnectAsync(server.Host, server.Port, SecureSocketOptions.SslOnConnect, ct);
            await client.AuthenticateAsync(server.Username, server.Password, ct);
            return client;
        }
        catch { client.Dispose(); throw; }
    }

    Task<IMailFolder> SentFolder(ImapClient client, CancellationToken ct)
    {
        if (server.SentFolder == "[Gmail]/Sent Mail" &&
            (client.Capabilities & (ImapCapabilities.SpecialUse | ImapCapabilities.XList)) != 0 &&
            client.GetFolder(SpecialFolder.Sent) is { } sent)
            return Task.FromResult(sent);
        return client.GetFolderAsync(server.SentFolder, ct);
    }

    public async Task<string> Identify(CancellationToken ct)
    {
        using var client = await Connect(ct);
        await client.Inbox.OpenAsync(FolderAccess.ReadOnly, ct);
        await client.DisconnectAsync(true, ct);
        // IMAP has no standard operation for discovering the address of an authenticated login.
        return Rules.Email(identity);
    }

    public async Task<MailPage> Poll(string? checkpoint, CancellationToken ct)
    {
        var cursors = string.IsNullOrEmpty(checkpoint) ? null : JsonSerializer.Deserialize<Checkpoint>(checkpoint);
        using var client = await Connect(ct);
        var messages = new List<Letter>();
        int? unread = null;
        try { await client.Inbox.StatusAsync(StatusItems.Unread, ct); unread = client.Inbox.Unread; }
        catch (ImapCommandException) { /* Some servers omit STATUS. */ }
        var (inbox, complete) = await Page(client.Inbox, false, cursors?.Inbox, messages, ct);
        var sent = cursors?.Sent;
        var sentVisible = false;
        if (!string.IsNullOrWhiteSpace(server.SentFolder))
        {
            try
            {
                var folder = await SentFolder(client, ct);
                var outbound = new List<Letter>();
                var page = await Page(folder, true, sent, outbound, ct);
                messages.AddRange(outbound);
                sent = page.Cursor;
                complete &= page.Complete;
                sentVisible = true;
            }
            catch (FolderNotFoundException) { /* Read-only inbox is still useful. */ }
            catch (ImapCommandException e) when (e.Response == ImapCommandResponse.No)
            {
                // Preserve the Sent cursor on a temporary access failure. Never report it healthy.
            }
        }
        await client.DisconnectAsync(true, ct);
        return new(messages.OrderBy(m => m.At).ToArray(), JsonSerializer.Serialize(new Checkpoint(inbox, sent)),
            complete, sentVisible, unread);
    }

    async Task<(Cursor Cursor, bool Complete)> Page(IMailFolder folder, bool sent, Cursor? saved,
        List<Letter> messages, CancellationToken ct)
    {
        await folder.OpenAsync(FolderAccess.ReadOnly, ct);
        uint validity = folder.UidValidity;
        if (validity == 0) throw new InvalidDataException("Missing IMAP UIDVALIDITY.");
        uint boundary = folder.UidNext is { } next ? next.Id - 1 : folder.Count == 0 ? 0 :
            (await folder.FetchAsync(folder.Count - 1, -1, MessageSummaryItems.UniqueId, ct)).Last().UniqueId.Id;
        if (saved?.Validity != validity)
        {
            // Freeze a per-folder replay boundary, including when the server replaced its UID epoch.
            var index = Math.Max(0, folder.Count - InitialHistory);
            uint start = folder.Count == 0 ? boundary :
                (await folder.FetchAsync(index, index, MessageSummaryItems.UniqueId, ct)).Single().UniqueId.Id - 1;
            saved = new(validity, start, boundary);
        }
        if (saved.LastUid >= boundary) return (saved, true);
        // Limit even the metadata read. Advance over gaps left by expunged messages.
        uint end = (uint)Math.Min(boundary, (long)saved.LastUid + 512);
        var range = new UniqueIdRange(new UniqueId(saved.LastUid + 1), new UniqueId(end));
        var summaries = await folder.FetchAsync(range, MessageSummaryItems.UniqueId | MessageSummaryItems.Size, ct);
        var batch = summaries.Where(m => m.UniqueId.Id > saved.LastUid && m.UniqueId.Id <= end)
            .OrderBy(m => m.UniqueId.Id).Take(PageSize + 1).ToArray();
        foreach (var item in batch.Take(PageSize))
        {
            var letter = await Read(folder, item, sent, ct);
            messages.Add(letter with { Historical = item.UniqueId.Id <= saved.HistoricalThrough });
        }
        uint last = batch.Length > PageSize ? batch[PageSize - 1].UniqueId.Id : end;
        return (saved with { LastUid = last }, last >= boundary);
    }

    async Task<Letter> Read(IMailFolder folder, IMessageSummary item, bool sent, CancellationToken ct)
    {
        var external = $"imap/{(sent ? "sent" : "inbox")}/{folder.UidValidity}/{item.UniqueId.Id}";
        if (item.Size is > 0 and <= MessageMime.MaxBytes)
        {
            try
            {
                using var mime = await folder.GetMessageAsync(item.UniqueId, ct);
                return MessageMime.Read(mime, identity, external, sent);
            }
            catch (FormatException) { /* Keep unreadable content out of automation. */ }
        }
        return new(external, $"skipped.{Rules.Hash(external)}@dispatch.invalid", "", "", "Open in webmail",
            "Message exceeds the import limit or is unreadable.", Rules.Now, sent, Safe: false);
    }

    public async Task<Letter?> Fetch(string external, CancellationToken ct)
    {
        var parts = external.Split('/');
        if (parts.Length != 4 || parts[0] != "imap" || parts[1] is not ("sent" or "inbox") ||
            !uint.TryParse(parts[2], out var validity) || !uint.TryParse(parts[3], out var uid) || uid == 0)
            return null;
        using var client = await Connect(ct);
        bool sent = parts[1] == "sent";
        var folder = sent ? await SentFolder(client, ct) : client.Inbox;
        await folder.OpenAsync(FolderAccess.ReadOnly, ct);
        if (folder.UidValidity != validity) return null;
        var items = await folder.FetchAsync(new[] { new UniqueId(uid) }, MessageSummaryItems.UniqueId | MessageSummaryItems.Size, ct);
        var item = items.FirstOrDefault(i => i.UniqueId.Id == uid);
        return item == null ? null : await Read(folder, item, sent, ct);
    }
}
