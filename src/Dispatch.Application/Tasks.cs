using Dispatch.Domain;
using System.Text.Json;
using static Dispatch.Domain.Rules;

namespace Dispatch.Application;

public sealed partial class Mailbox
{
    bool Trusted(string who, string scope, bool send)
    {
        if (who == "owner") return true;
        return FindGrant(who) is { Revoked: false } grant && grant.Scopes.Contains(scope) &&
            (!send || (grant.Scopes.Contains("send") && (!Live || grant.Live)));
    }
    void Trigger(string thread, string anchor, string external)
    {
        var config = Config;
        if (!config.Enabled) return;
        if (config.OnInbound) Queue(thread, anchor, "inbound", "owner", "", Now, Hash("new:" + external));
        if (config.Minutes > 0) Queue(thread, anchor, "schedule", config.ScheduleOwner, "", Now + config.Minutes * 60000L, Hash("due:" + external));
    }
    string Queue(string thread, string anchor, string origin, string requester, string instruction, long due, string? key = null)
    {
        var config = Config;
        var id = Id();
        bool maySend = config.AutoSend && Trusted(requester, origin == "schedule" ? "configure" : "delegate", true);
        db.Atomic(() =>
        {
            if (db.Run("""
                INSERT OR IGNORE INTO jobs VALUES($0,$1,$2,$3,$4,$5,$6,$7,'Queued','Waiting',$8,0,$9,$10,$11,NULL)
                """, id, thread, origin, requester, config.Version, instruction, due, Now, maySend, anchor, Live, key) > 0)
                db.Log(requester, "queued", origin, thread, id);
        });
        return id;
    }
    object Assign(JsonElement input)
    {
        if (!Running) throw new DomainError("Agent disconnected or paused.", 409);
        var thread = Required(input, "thread");
        var instruction = Required(input, "instruction", 3000);
        var anchor = Latest(thread) ?? throw new DomainError("Thread not found.", 404);
        long due = Now;
        if (input.TryGetProperty("due", out var value) &&
            (value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out due) || due < 0 || due > Now + 365L * 86400000))
            throw new DomainError("Due must be a Unix timestamp in milliseconds within one year.");
        return new { id = Queue(thread, anchor, "assignment", actor, instruction, due) };
    }

    string? Latest(string thread) => db.Scalar("SELECT id FROM messages WHERE thread=$0 ORDER BY at DESC,rowid DESC LIMIT 1", thread) as string;
    Dictionary<string, object?> Job(string id) => db.Rows("SELECT * FROM jobs WHERE id=$0", id).SingleOrDefault()
        ?? throw new DomainError("Task not found.", 404);
    object TaskDetails(string id) => PublicJob(Job(id));
    object PublicJob(Dictionary<string, object?> job) => new
    {
        db.MailboxId,
        id = job["id"],
        thread = job["thread"],
        trigger = job["origin"],
        requester = job["requester"],
        version = job["version"],
        at = job["at"],
        due = job["due"],
        canSend = (long)job["canSend"]! == 1,
        status = job["status"],
        result = job["result"],
        draft = job["draft"]
    };
    object Tasks(JsonElement input) => db.Rows("""
        SELECT * FROM jobs WHERE $0='' OR thread=$0 ORDER BY at DESC,rowid DESC LIMIT 25 OFFSET $1
        """, Text(input, "thread"), Offset(input)).Select(PublicJob).ToArray();

    object EditTask(string op, JsonElement input)
    {
        var id = Required(input, "id");
        var job = Job(id);
        var thread = (string)job["thread"]!;
        if (caller != null && (string?)job["requester"] != actor)
            throw new DomainError("Only the original requester or owner can change this task.", 403);
        if (op == "resolve_task" && (string?)job["status"] == "Decision") Finish(id, "Resolved", "Reviewed by owner");
        else if (op == "cancel_task" && (string?)job["status"] is "Queued" or "Running") Finish(id, "Cancelled", "Cancelled by requester");
        else if (op == "message_agent" && (string?)job["status"] == "Queued")
        {
            var instruction = job["instruction"] + "\n" + Required(input, "message", 1000);
            if (instruction.Length > 4000) throw new DomainError("Task context exceeds 4000 characters.");
            db.Run("UPDATE jobs SET instruction=$1 WHERE id=$0", id, instruction);
            db.Log(actor, op, "Added task context", thread, id);
        }
        else throw new DomainError("Task no longer accepts this change.", 409);
        return TaskDetails(id);
    }

    void Finish(string id, string status, string result)
    {
        var row = Job(id);
        var thread = (string)row["thread"]!;
        if (status == "Decision" && db.Scalar("SELECT 1 FROM jobs WHERE thread=$0 AND status='Decision'", thread) != null)
            (status, result) = ("Cancelled", "Already waiting for review");
        db.Atomic(() =>
        {
            db.Run("UPDATE jobs SET status=$1,result=$2,instruction='' WHERE id=$0", id, status, result);
            db.Log(actor, status, result, thread, id);
        });
    }
}
