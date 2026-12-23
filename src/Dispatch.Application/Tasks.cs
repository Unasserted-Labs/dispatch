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
            if (key != null && db.Use(c => c.Jobs.Any(j => j.EventKey == key))) return;
            db.Insert(new JobEntry(id, thread, origin, requester, config.Version, instruction, due, Now, "Queued", "Waiting", maySend, 0, anchor, Live, key, null));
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

    string? Latest(string thread) => db.Use(c => c.Messages.Where(x => x.Thread == thread).OrderByDescending(x => x.At)
        .ThenByDescending(x => EF.Property<long>(x, "Sequence")).Select(x => x.Id).FirstOrDefault());
    string? LastInserted(string thread, bool skipDrafts = false) => db.Use(c => c.Messages.Where(x => x.Thread == thread && (!skipDrafts || x.Direction != "drafts"))
        .OrderByDescending(x => EF.Property<long>(x, "Sequence")).Select(x => x.Id).FirstOrDefault());
    bool HasDecision(string thread) => db.Use(c => c.Jobs.Any(j => j.Thread == thread && j.Status == "Decision"));
    JobEntry Job(string id) => db.Use(c => c.Jobs.SingleOrDefault(j => j.Id == id)) ?? throw new DomainError("Task not found.", 404);
    object TaskDetails(string id) => PublicJob(Job(id));
    object PublicJob(JobEntry job) => new
    {
        db.MailboxId,
        id = job.Id,
        thread = job.Thread,
        trigger = job.Origin,
        requester = job.Requester,
        version = job.Version,
        at = job.At,
        due = job.Due,
        canSend = job.CanSend,
        status = job.Status,
        result = job.Result,
        draft = job.Draft
    };
    object Tasks(JsonElement input)
    {
        var thread = Text(input, "thread");
        return db.Use(c => c.Jobs.Where(j => thread == "" || j.Thread == thread).OrderByDescending(j => j.At)
            .ThenByDescending(j => EF.Property<long>(j, "Sequence")).Skip(Offset(input)).Take(25).ToArray()).Select(PublicJob).ToArray();
    }

    object EditTask(string op, JsonElement input)
    {
        var id = Required(input, "id");
        var job = Job(id);
        var thread = job.Thread;
        if (caller != null && job.Requester != actor)
            throw new DomainError("Only the original requester or owner can change this task.", 403);
        if (op == "resolve_task" && job.Status == "Decision") Finish(id, "Resolved", "Reviewed by owner");
        else if (op == "cancel_task" && job.Status is "Queued" or "Running") Finish(id, "Cancelled", "Cancelled by requester");
        else if (op == "message_agent" && job.Status == "Queued")
        {
            var instruction = job.Instruction + "\n" + Required(input, "message", 1000);
            if (instruction.Length > 4000) throw new DomainError("Task context exceeds 4000 characters.");
            db.Use(c => c.Jobs.Where(j => j.Id == id).ExecuteUpdate(u => u.SetProperty(j => j.Instruction, instruction)));
            db.Log(actor, op, "Added task context", thread, id);
        }
        else throw new DomainError("Task no longer accepts this change.", 409);
        return TaskDetails(id);
    }

    public event Action? ReviewReady;
    void Finish(string id, string status, string result)
    {
        var row = Job(id);
        var thread = row.Thread;
        if (status == "Decision" && HasDecision(thread))
            (status, result) = ("Cancelled", "Already waiting for review");
        db.Atomic(() =>
        {
            db.Use(c => c.Jobs.Where(j => j.Id == id).ExecuteUpdate(u => u.SetProperty(j => j.Status, status).SetProperty(j => j.Result, result).SetProperty(j => j.Instruction, "")));
            db.Log(actor, status, result, thread, id);
        });
        if (status is "Decision" or "Draft" or "Unknown" or "Failed")
        {
            try { ReviewReady?.Invoke(); }
            catch { /* Notification failures never change the persisted outcome. */ }
        }
    }
}
