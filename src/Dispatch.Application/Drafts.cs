using Dispatch.Domain;
using Dispatch.Mail;
using System.Text.Json;
using static Dispatch.Domain.Rules;

namespace Dispatch.Application;

public sealed partial class Mailbox
{
    MailItem Message(string id) => db.Use(c => c.Messages.SingleOrDefault(m => m.Id == id)) ?? throw new DomainError("Message not found.", 404);
    MailItem? LastNonDraft(string thread) => db.Use(c => c.Messages.Where(m => m.Thread == thread && m.Direction != "drafts")
        .OrderByDescending(m => m.At).ThenByDescending(m => EF.Property<long>(m, "Sequence")).FirstOrDefault());

    sealed record Saved(string Id, string Thread);
    Saved Draft(JsonElement input)
    {
        var id = Id();
        var thread = Text(input, "thread");
        var existing = Text(input, "id");
        var body = Required(input, "body", 30000);
        string recipient, subject;
        string? native = null, reply = null, parent = null;
        if (existing.Length > 0)
        {
            var prior = Message(existing);
            if (prior.State != "Draft" || (actor != "owner" && prior.Author != actor))
                throw new DomainError("Cannot edit this draft.", 403);
            thread = prior.Thread;
            recipient = prior.Recipient;
            subject = prior.Subject;
            native = prior.Native;
            reply = prior.Reference;
            parent = prior.Parent;
        }
        else if (thread.Length > 0)
        {
            var source = LastNonDraft(thread) ?? throw new DomainError("Conversation not found.", 404);
            recipient = Email(source.Direction is "inbox" or "filed" ? source.Sender : source.Recipient);
            if (Text(input, "to") is { Length: > 0 } to && Email(to) != recipient) throw new DomainError("Reply recipient cannot change.", 403);
            subject = Header(source.Subject);
            native = source.Native;
            reply = source.Mid;
            parent = source.Id;
        }
        else
        {
            thread = Id();
            recipient = Email(Required(input, "to"));
            subject = Header(Required(input, "subject"));
        }
        db.Atomic(() =>
        {
            if (existing.Length > 0) db.Use(c => c.Messages.Where(m => m.Id == existing).ExecuteDelete());
            var now = Now;
            db.Insert(new MailItem(id, thread, "draft/" + id, id + "@" + db.Address.Split('@').Last(), native, db.Address, recipient, subject, body, now, "drafts", false, "Draft", reply, now, actor, parent));
            db.Log(actor, "draft", "Saved locally", thread);
        });
        return new(id, thread);
    }
    object Discard(JsonElement input)
    {
        var id = Required(input, "id");
        var message = Message(id);
        if (db.Use(c => c.Messages.Where(m => m.Id == id && m.State == "Draft").ExecuteDelete()) == 0) throw new DomainError("Draft is no longer editable.", 409);
        db.Log(actor, "draft", "Discarded", message.Thread);
        return new { discarded = true };
    }

    async Task<object> Submit(string id, bool automatic, CancellationToken ct, bool confirmedLive, bool scheduled = false)
    {
        var row = Message(id);
        var thread = row.Thread;
        var expected = scheduled ? "Scheduled" : "Draft";
        if (row.State != expected) return new { state = row.State };
        if (confirmedLive != Live) throw new DomainError("Delivery mode changed. Review this submission.", 409);
        if (automatic || (caller != null && !CanStart(row)))
        {
            if (row.Parent is not string source || Message(source).Safe == false ||
                (caller != null && row.Author != caller.Id) ||
                (Live && (Message(source).External).StartsWith("capture/")) ||
                LastInserted(thread, true) != source)
                throw new DomainError("Only a reply to a safe inbound message is allowed.", 403);
        }
        var recipient = Email(row.Recipient);
        if (Paused || Blocked(recipient) || recipient == db.Address) throw new DomainError("Delivery paused or recipient restricted.", 403);
        if (row.Parent is string parent && LastNonDraft(thread)?.Id != parent)
            throw new DomainError("Thread changed. Review the latest message before replying.", 409);
        var envelope = new Envelope(db.Address, recipient, row.Subject, row.Body,
            row.Mid!, row.Reference, row.Native, automatic);
        IMailSender sender = Live ? GetSender() : new Capture();
        // Persist the irreversible boundary before invoking the transport. Even a process crash
        // becomes Unknown on restart, never a second submission.
        db.Atomic(() =>
        {
            if (db.Use(c => c.Messages.Where(m => m.Id == id && m.State == expected).ExecuteUpdate(u => u.SetProperty(m => m.State, "Submitting").SetProperty(m => m.Direction, "sent").SetProperty(m => m.At, Now))) != 1) throw new DomainError("Submission already claimed.", 409);
            if (scheduled) db.Set("outbox",Plans.Where(x=>x.Id!=id).ToArray());
            db.Log(actor, "submit", Live ? "Submitting live" : "Local capture", thread);
        });
        Submission result;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        try { result = await sender.Submit(envelope, timeout.Token); }
        catch (Exception) { result = new(Outcome.Unknown); }
        db.Atomic(() =>
        {
            db.Use(c => c.Messages.Where(m => m.Id == id).ExecuteUpdate(u => u.SetProperty(m => m.State, result.State.ToString()).SetProperty(m => m.Reference, result.Reference)));
            db.Log(actor, "delivery", result.State.ToString(), thread);
        });
        return new { state = result.State.ToString() };
    }
}
