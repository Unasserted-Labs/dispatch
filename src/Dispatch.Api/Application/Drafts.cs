using Dispatch.Domain;
using Dispatch.Mail;
using System.Text.Json;
using static Dispatch.Domain.Rules;

namespace Dispatch.Application;

public sealed partial class Mailbox
{
    Dictionary<string, object?> Message(string id) =>
        db.Rows("SELECT * FROM messages WHERE id=$0", id).SingleOrDefault() ?? throw new DomainError("Message not found.", 404);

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
            if ((string?)prior["state"] != "Draft" || (actor != "owner" && (string?)prior["author"] != actor))
                throw new DomainError("Cannot edit this draft.", 403);
            thread = (string)prior["thread"]!;
            recipient = (string)prior["recipient"]!;
            subject = (string)prior["subject"]!;
            native = (string?)prior["native"];
            reply = (string?)prior["reference"];
            parent = (string?)prior["parent"];
        }
        else if (thread.Length > 0)
        {
            var source = db.Rows("SELECT * FROM messages WHERE thread=$0 AND direction!='drafts' ORDER BY at DESC,rowid DESC LIMIT 1", thread)
                .SingleOrDefault() ?? throw new DomainError("Conversation not found.", 404);
            recipient = Email((string)source[(string?)source["direction"] == "inbox" ? "sender" : "recipient"]!);
            if (Text(input, "to") is { Length: > 0 } to && Email(to) != recipient) throw new DomainError("Reply recipient cannot change.", 403);
            subject = Header((string)source["subject"]!);
            native = (string?)source["native"];
            reply = (string?)source["mid"];
            parent = (string?)source["id"];
        }
        else
        {
            thread = Id();
            recipient = Email(Required(input, "to"));
            subject = Header(Required(input, "subject"));
        }
        db.Atomic(() =>
        {
            if (existing.Length > 0) db.Run("DELETE FROM messages WHERE id=$0", existing);
            db.Run("""
                INSERT INTO messages VALUES($0,$1,$2,$3,$4,$5,$6,$7,$8,$9,'drafts',0,'Draft',$10,$9,$11,$12)
                """, id, thread, "draft/" + id, id + "@" + db.Address.Split('@').Last(), native, db.Address, recipient, subject, body, Now, reply, actor, parent);
            db.Log(actor, "draft", "Saved locally", thread);
        });
        return new(id, thread);
    }
    object Discard(JsonElement input)
    {
        var id = Required(input, "id");
        var message = Message(id);
        if (db.Run("DELETE FROM messages WHERE id=$0 AND state='Draft'", id) == 0) throw new DomainError("Draft is no longer editable.", 409);
        db.Log(actor, "draft", "Discarded", message["thread"] as string);
        return new { discarded = true };
    }

    async Task<object> Submit(string id, bool automatic, CancellationToken ct, bool confirmedLive)
    {
        var row = Message(id);
        var thread = (string)row["thread"]!;
        if ((string?)row["state"] != "Draft") return new { state = row["state"] };
        if (confirmedLive != Live) throw new DomainError("Delivery mode changed. Review this submission.", 409);
        if (automatic || caller != null)
        {
            if (row["parent"] is not string source || (long?)Message(source)["safe"] != 1 ||
                (caller != null && (string?)row["author"] != caller.Id) ||
                (Live && ((string)Message(source)["external"]!).StartsWith("capture/")) ||
                db.Scalar("SELECT id FROM messages WHERE thread=$0 AND direction!='drafts' ORDER BY rowid DESC LIMIT 1", thread) as string != source)
                throw new DomainError("Only a reply to a safe inbound message is allowed.", 403);
        }
        var recipient = Email((string)row["recipient"]!);
        if (Paused || Blocked(recipient) || recipient == db.Address) throw new DomainError("Delivery paused or recipient restricted.", 403);
        if (row["parent"] is string parent && db.Scalar("SELECT id FROM messages WHERE thread=$0 AND direction!='drafts' ORDER BY at DESC,rowid DESC LIMIT 1", thread) as string != parent)
            throw new DomainError("Thread changed. Review the latest message before replying.", 409);
        var envelope = new Envelope(db.Address, recipient, (string)row["subject"]!, (string)row["body"]!,
            (string)row["mid"]!, row["reference"] as string, row["native"] as string, automatic);
        IMailSender sender = Live ? GetSender() : new Capture();
        // Persist the irreversible boundary before invoking the transport. Even a process crash
        // becomes Unknown on restart, never a second submission.
        db.Atomic(() =>
        {
            db.Run("UPDATE messages SET state='Submitting',direction='sent',at=$1 WHERE id=$0", id, Now);
            db.Log(actor, "submit", Live ? "Submitting live" : "Local capture", thread);
        });
        Submission result;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        try { result = await sender.Submit(envelope, timeout.Token); }
        catch (Exception) { result = new(Outcome.Unknown); }
        db.Atomic(() =>
        {
            db.Run("UPDATE messages SET state=$1,reference=$2 WHERE id=$0", id, result.State.ToString(), result.Reference);
            db.Log(actor, "delivery", result.State.ToString(), thread);
        });
        return new { state = result.State.ToString() };
    }
}
