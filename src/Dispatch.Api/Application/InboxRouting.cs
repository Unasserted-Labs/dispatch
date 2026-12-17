using Dispatch.Domain;

namespace Dispatch.Application;

public static class InboxRouting
{
    private const string Unknown = "Unknown sender. Add or verify a contact before importing this message into a relationship.";

    internal static bool PendingFor(Workspace w, string address) => w.Quarantine.Any(item =>
        (item.Direction == "Outbound" ? item.To : item.From) == address);

    // A contact can be created after an opt-out arrived. Preserve that hold even
    // when an agent imports the address before its original message is routed.
    internal static bool PendingOptOut(Workspace w, string address) => w.Quarantine.Any(item =>
        item.Direction == "Inbound" && item.From == address && Classify(item) is "OptOut" or "PossibleOptOut");

    public static object Receive(Workspace w, InboxItem item)
    {
        item.Body = InventoryGuard.Redact(item.Body);
        item.Subject = InventoryGuard.Redact(item.Subject);
        var sent = item.Direction == "Outbound";
        if (w.Quarantine.Any(q => q.ExternalId == item.ExternalId ||
            q.MailboxId == item.MailboxId && q.MessageId == item.MessageId && q.From == item.From &&
            q.To == item.To && q.Body == item.Body && q.Subject == item.Subject))
            return new { duplicate = true };
        if (item.BounceRecipient.Length != 0)
        {
            var bounced = w.Contacts.FirstOrDefault(c => c.Email == item.BounceRecipient);
            if (bounced != null && w.Messages.Any(m => m.To == bounced.Email && m.Direction == "Outbound"))
            {
                Stop(w, bounced);
                bounced.AddressStatus = "Invalid";
                bounced.Version++;
                bounced.PolicyVersion++;
            }
            return Quarantine(w, item, "Permanent delivery failure. Verify the address before sending again.");
        }
        var matches = w.Messages.Where(m => m.MessageId == item.MessageId && m.MailboxId == item.MailboxId).ToArray();
        if (matches.Length != 0)
        {
            if (matches.Any(m => m.Direction == item.Direction && m.From == item.From && m.To == item.To &&
                m.Subject == item.Subject && (sent || m.Body == item.Body))) return new { duplicate = true };
            var possibleContact = w.Contacts.FirstOrDefault(c => c.Email == (sent ? item.To : item.From));
            if (possibleContact != null) Stop(w, possibleContact);
            return Quarantine(w, item, "Message-ID collision. Verify original message.");
        }
        var address = sent ? item.To : item.From;
        var contact = w.Contacts.SingleOrDefault(c => c.Email == address);
        if (item.Reason.Length != 0 && item.Reason != Unknown)
        {
            if (contact != null) Stop(w, contact);
            return Quarantine(w, item, item.Reason);
        }
        if (contact is null) return Quarantine(w, item, Unknown);

        // The copy of an in-flight submission can reach Sent just before the
        // submitting worker records the receipt. The worker owns this letter.
        if (sent && w.Deliveries.Any(d => d.State == "Sending" &&
            item.MessageId == $"dispatch.{d.Id}" + item.From[item.From.LastIndexOf('@')..] &&
            w.Drafts.Any(x => x.Id == d.DraftId && x.To == item.To))) return new { duplicate = true };

        var intent = sent ? "OwnerReply" : Classify(item);
        // New-to-us messages found while reconciling a UID epoch also invalidate
        // pending outreach. Previously seen messages returned above.
        Stop(w, contact);
        if (intent is "OptOut" or "PossibleOptOut")
        {
            contact.Suppressed = true;
            contact.SuppressionReason = intent == "OptOut" ? "Recipient requested no further contact." : "Possible opt-out. Review before further outreach.";
            contact.Version++;
            contact.PolicyVersion++;
        }
        var references = item.References.Append(item.InReplyTo ?? "").Where(x => x.Length > 0).ToHashSet();
        var matched = w.Messages.Where(m => references.Contains(m.MessageId)).ToArray();
        if (matched.Any(m => (!item.Simulated && m.MailboxId != item.MailboxId) || Rules.Find(w.Threads, m.ThreadId).ContactId != contact.Id))
            return Quarantine(w, item, "Message references another mailbox or contact's conversation.");
        var threadIds = matched.Select(m => m.ThreadId).Distinct().ToArray();
        if (threadIds.Length > 1) return Quarantine(w, item, "Ambiguous conversation references. No automatic merge was performed.");
        var thread = threadIds.Length == 1 ? Rules.Find(w.Threads, threadIds[0]) : new Conversation { ContactId = contact.Id, Subject = item.Subject };
        if (threadIds.Length == 0) w.Threads.Add(thread);
        thread.Version++;
        thread.UpdatedAt = DateTimeOffset.UtcNow;
        var decision = intent is "PossibleOptOut" or "KeyRequest" or "Sponsorship" or "Interest" or "Coverage";
        w.Messages.Add(new() { ThreadId = thread.Id, MailboxId = item.MailboxId, From = item.From, To = item.To,
            Direction = item.Direction, Intent = intent, NeedsDecision = decision, AttachmentTypes = item.AttachmentTypes,
            Subject = item.Subject, Body = item.Body, MessageId = item.MessageId, References = item.References,
            InReplyTo = item.InReplyTo, At = item.At, Automatic = item.Automatic || item.Historical, Simulated = item.Simulated });
        if (!item.Historical && !item.Automatic && !contact.Suppressed && intent is "Question" or "Reply" &&
            w.MailPolicies.SingleOrDefault()?.ReplyMode != "Disabled")
            w.ReplyJobs.Add(new() { ThreadId = thread.Id, ContextVersion = thread.Version });
        Rules.Audit(w, "inbox", intent is "OptOut" or "PossibleOptOut" ? "recipient_suppressed" :
            sent ? "owner_reply_synced" : "message_received", thread.Id);
        return new { threadId = thread.Id, quarantined = false, suppressed = contact.Suppressed, intent };
    }

    private static void Stop(Workspace w, Contact contact)
    {
        foreach (var draft in w.Drafts.Where(d => d.ContactId == contact.Id)) Rules.Invalidate(w, draft);
        var threads = w.Threads.Where(t => t.ContactId == contact.Id).Select(t => t.Id).ToHashSet();
        foreach (var job in w.ReplyJobs.Where(j => threads.Contains(j.ThreadId) && j.State is "Pending" or "Running"))
            job.State = "Superseded";
    }

    // Deterministic first pass. Only the new text is considered. Ambiguous or
    // consequential requests go to the owner instead of triggering fulfillment.
    private static string Classify(InboxItem item)
    {
        if (item.Automatic) return "Automatic";
        var lines = item.Body.Split('\n').Select(l => l.Trim().ToLowerInvariant())
            .TakeWhile(l => !l.StartsWith('>') && !(l.StartsWith("on ") && l.EndsWith("wrote:")) &&
                !l.StartsWith("-----original message") && l != "--").ToArray();
        var text = string.Join(' ', lines);
        bool Has(params string[] phrases) => phrases.Any(p => text.Contains(p, StringComparison.Ordinal));
        if (item.Subject.Trim().Equals("unsubscribe", StringComparison.OrdinalIgnoreCase) ||
            lines.Any(l => l.TrimEnd('.', '!') is "unsubscribe" or "remove me" or "please remove me" or "stop") ||
            Has("unsubscribe me", "remove me from", "stop emailing", "do not contact", "don't contact", "stop contacting",
                "配信停止", "不要再发送", "取消订阅", "수신 거부", "cancelar inscrição", "remova meu", "darme de baja",
                "no me escribas", "désabonner", "abmelden", "отпишите", "wypisz mnie", "abonelikten çık"))
            return "OptOut";
        if (Has("unsubscribe", "opt out", "opt-out", "stop sending")) return "PossibleOptOut";
        if (Has("sponsor", "paid promotion", "rate card", "my fee", "paid collaboration")) return "Sponsorship";
        if (Has("no thanks", "no thank you", "not interested", "no me interesa")) return "Declined";
        if (Has("steam key", "send a key", "send me a key", "game key", "キー", "激活码", "序列号", "스팀 키", "chave", "clave")) return "KeyRequest";
        if (Has("youtu.be/", "youtube.com/watch", "bilibili.com/video")) return "Coverage";
        if (Has("?", "？")) return "Question";
        if (Has("interested", "would love to")) return "Interest";
        return "Reply";
    }

    private static object Quarantine(Workspace w, InboxItem item, string reason)
    {
        item.Reason = reason;
        w.Quarantine.Add(item);
        Rules.Audit(w, "inbox", "message_quarantined", item.Id);
        return new { quarantined = true, reason };
    }
}
