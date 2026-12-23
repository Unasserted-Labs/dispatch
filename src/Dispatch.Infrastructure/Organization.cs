using Dispatch.Domain;
using MailKit;
using MailKit.Net.Imap;

namespace Dispatch.Mail;

public record FolderInfo(string Name, bool Labels, bool Move, bool Destination);
public interface IMailOrganizer
{
    Task<FolderInfo[]> Folders(string? create, CancellationToken ct);
    Task<object[]> Browse(string name, int offset, CancellationToken ct);
    Task Apply(string external, string? mid, string action, string destination, CancellationToken ct);
}

public sealed partial class ImapReader : IMailOrganizer
{
    static bool Destination(IMailFolder f) =>
        (f.Attributes & (FolderAttributes.NoSelect | FolderAttributes.Trash | FolderAttributes.Junk |
            FolderAttributes.Drafts | FolderAttributes.Sent | FolderAttributes.Inbox)) == 0 &&
        !new[]{"trash","spam","junk","deleted items","inbox"}.Contains(f.Name,StringComparer.OrdinalIgnoreCase);

    public async Task<FolderInfo[]> Folders(string? create, CancellationToken ct)
    {
        using var client = await Connect(ct);
        var ns = client.PersonalNamespaces.First();
        if (create != null) await client.GetFolder(ns).CreateAsync(Rules.Header(create),true,ct);
        var folders = await client.GetFoldersAsync(ns,StatusItems.None,false,ct);
        return folders.Where(f=>!f.Attributes.HasFlag(FolderAttributes.NoSelect))
            .Select(f=>new FolderInfo(f.FullName,client.Capabilities.HasFlag(ImapCapabilities.GMailExt1),
                client.Capabilities.HasFlag(ImapCapabilities.Move),Destination(f))).ToArray();
    }

    // Only fetch headers on demand. Browsing another label must never trigger ingestion.
    public async Task<object[]> Browse(string name, int offset, CancellationToken ct)
    {
        using var client = await Connect(ct);
        var folder = await client.GetFolderAsync(name,ct);
        await folder.OpenAsync(FolderAccess.ReadOnly,ct);
        int last = folder.Count - offset - 1;
        if (last < 0) return [];
        var rows = await folder.FetchAsync(Math.Max(0,last-24),last,
            MessageSummaryItems.Envelope | MessageSummaryItems.Flags,ct);
        return rows.Where(x=>x.Envelope!=null).Reverse().Select(x=>(object)new {
            subject=x.Envelope!.Subject, sender=x.Envelope.From.ToString(), mid=x.Envelope.MessageId,
            read=x.Flags?.HasFlag(MessageFlags.Seen)==true
        }).ToArray();
    }

    public async Task Apply(string external,string? mid,string action,string destination,CancellationToken ct)
    {
        string[] parts = external.Split('/');
        if (parts.Length!=4 || parts[0]!="imap" || parts[1]!="inbox" ||
            !uint.TryParse(parts[2],out var validity) || !uint.TryParse(parts[3],out var uid) || uid==0)
            throw new DomainError("Select a synchronized inbox message.");
        using var client = await Connect(ct);
        var inbox = client.Inbox;
        var target = action switch {
            "Trash" => client.GetFolder(SpecialFolder.Trash),
            "Archive" => client.GetFolder(SpecialFolder.Archive) ?? client.GetFolder(SpecialFolder.All),
            "Move" or "Label" => await client.GetFolderAsync(destination,ct),
            _ => null
        };
        await inbox.OpenAsync(FolderAccess.ReadWrite,ct);
        if (inbox.UidValidity!=validity || inbox.Access!=FolderAccess.ReadWrite) throw new DomainError("Inbox changed or is read only.",409);
        var id = new UniqueId(uid);
        var match = (await inbox.FetchAsync(new[]{id},MessageSummaryItems.UniqueId | MessageSummaryItems.Envelope,ct))
            .SingleOrDefault(x=>x.UniqueId==id);
        if (match==null || string.IsNullOrEmpty(mid) || match.Envelope?.MessageId!=mid)
            throw new DomainError("Message changed. Check webmail.",409);
        switch (action)
        {
            case "Read": await inbox.AddFlagsAsync(id,MessageFlags.Seen,true,ct); break;
            case "Unread": await inbox.RemoveFlagsAsync(id,MessageFlags.Seen,true,ct); break;
            case "Label" when target!=null && Destination(target) && client.Capabilities.HasFlag(ImapCapabilities.GMailExt1):
                await inbox.AddLabelsAsync(id,[target.FullName],true,ct); break;
            case "Trash" when target!=null && target.Attributes.HasFlag(FolderAttributes.Trash) && client.Capabilities.HasFlag(ImapCapabilities.Move):
            case "Move" or "Archive" when target!=null && Destination(target) && client.Capabilities.HasFlag(ImapCapabilities.Move):
                await inbox.MoveToAsync(id,target,ct); break;
            default: throw new DomainError("Operation unavailable for this provider or folder.",409);
        }
    }
}
