using Dispatch.Domain;

namespace Dispatch.Application;

public static class InboxRouting
{
    public static object Receive(Workspace w, InboxItem item)
    {
        if (w.Messages.Any(m => m.Direction == "Inbound" && m.MessageId == item.MessageId && m.From == item.From) ||
            w.Quarantine.Any(q => q.ExternalId == item.ExternalId || q.MessageId == item.MessageId && q.From == item.From)) return new { duplicate = true };
        var contact = w.Contacts.SingleOrDefault(c => c.Email == item.From.ToLowerInvariant());
        if (contact is null) return Quarantine(w, item, "Unknown sender. Add or verify a contact before importing this message into a relationship.");
        var references = item.References.Append(item.InReplyTo ?? "").Where(x => x.Length > 0).ToArray();
        var matched = w.Messages.Where(m => references.Contains(m.MessageId)).ToArray();
        if (matched.Any(m => Rules.Find(w.Threads, m.ThreadId).ContactId != contact.Id)) return Quarantine(w, item, "Message references another contact's conversation.");
        var threadIds = matched.Select(m => m.ThreadId).Distinct().ToArray();
        if (threadIds.Length > 1) return Quarantine(w, item, "Ambiguous conversation references; no automatic merge was performed.");
        var thread = threadIds.Length == 1 ? Rules.Find(w.Threads, threadIds[0]) : new Conversation { ContactId = contact.Id, Subject = item.Subject };
        if (threadIds.Length == 0) w.Threads.Add(thread);
        thread.Version++; thread.UpdatedAt = DateTimeOffset.UtcNow;
        w.Messages.Add(new() { ThreadId = thread.Id, From = contact.Email, To = item.To, Subject = item.Subject,
            Body = item.Body, MessageId = item.MessageId, InReplyTo = item.InReplyTo, At = item.At, Automatic = item.Automatic, Simulated = item.Simulated });
        // Any response pauses queued outreach for this relationship. We cannot recall an already submitted message.
        foreach (var draft in w.Drafts.Where(d => d.ContactId == contact.Id)) Rules.Invalidate(w, draft);
        foreach (var job in w.ReplyJobs.Where(j => j.ThreadId == thread.Id && j.State == "Pending")) job.State = "Superseded";
        var firstLine = item.Body.Split('\n')[0].Trim().TrimEnd('.', '!').ToLowerInvariant();
        var optOut = firstLine is "unsubscribe" or "unsubscribe me" or "please unsubscribe me" or "remove me" or "please remove me" or "remove me from your list" or "please remove me from your list" or "stop emailing me" or "please stop emailing me" or "do not contact me" or "please do not contact me";
        if (optOut) { contact.Suppressed = true; contact.SuppressionReason = "Recipient requested no further contact."; contact.Version++; contact.PolicyVersion++; }
        if (!item.Automatic && !contact.Suppressed)
            w.ReplyJobs.Add(new() { ThreadId = thread.Id, ContextVersion = thread.Version });
        Rules.Audit(w, "inbox", optOut ? "recipient_suppressed" : "message_received", thread.Id);
        return new { threadId = thread.Id, quarantined = false, suppressed = contact.Suppressed };
    }
    private static object Quarantine(Workspace w, InboxItem item, string reason)
    {
        item.Reason = reason; w.Quarantine.Add(item); Rules.Audit(w, "inbox", "message_quarantined", item.Id);
        return new { quarantined = true, reason };
    }
}
