using Dispatch.Agents;
using Dispatch.Domain;
using System.Text.Json;
using static Dispatch.Domain.Rules;

namespace Dispatch.Application;

public sealed class MailboxWorker(Mailbox mailbox, ILogger<MailboxWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(500));
        while (await timer.WaitForNextTickAsync(ct))
        {
            try { await mailbox.Tick(ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception error) { log.LogWarning("Worker interrupted ({Kind})", error.GetType().Name); }
        }
    }
}

public sealed partial class Mailbox
{
    long nextPoll, nextCleanup;
    AgentInput ContextFor(string message, string instruction)
    {
        var row = Message(message);
        var body = (string)row["body"]!;
        return new(Config.Instructions, instruction, (string)row["subject"]!, body);
    }

    // Permit a single bounded proposal. Free text can only become a local draft.
    static async Task<Proposal> Propose(IAIProvider model, AgentInput input, CancellationToken ct)
    {
        if (input.Body.Length > 8000 || Risk.NeedsReview(input)) return new("Decision", "Requires owner review");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(50));
        var proposal = await model.Propose(input, timeout.Token);
        if (proposal.Body.Length is < 1 or > 8000 || string.IsNullOrWhiteSpace(proposal.Body) ||
            proposal.Action is not ("Decision" or "Draft" or "Reply")) return new("Decision", "Invalid proposal");
        return model.SupportsActions ? proposal : proposal with { Action = "Draft" };
    }
    bool Budget()
    {
        db.Run("DELETE FROM usage WHERE at<$0", Now - 3600000);
        if ((long)db.Scalar("SELECT count(*) FROM usage")! >= Config.HourlyLimit) return false;
        db.Run("INSERT INTO usage VALUES($0)", Now);
        return true;
    }

    async Task<object> Preview(JsonElement input, CancellationToken ct)
    {
        var thread = Required(input, "thread");
        var message = Latest(thread) ?? throw new DomainError("Thread not found.", 404);
        var model = await Model(ct);
        if (!Budget()) throw new DomainError("Hourly inference limit reached.", 429);
        db.Log(actor, "preview", "Dry run only", thread);
        try { return await Propose(model, ContextFor(message, ""), ct); }
        catch (ProviderFailure ex) { throw new DomainError(ex.Message, 502); }
        catch (OperationCanceledException) { throw new DomainError("Model request timed out.", 504); }
    }
    public async Task Tick(CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            actor = "runner";
            if (Now >= nextCleanup) { Expire(); nextCleanup = Now + 3600000; }
            if (Reader != "none" && Now >= nextPoll)
            {
                nextPoll = Now + 60000;
                try { await Sync(ct); }
                catch (DomainError) { return; }
                if (db.Get("sync", "") == "Catching up") nextPoll = Now + 2000;
            }
            if (!Running) return;
            if (db.Scalar("SELECT id FROM jobs WHERE status='Queued' AND due<=$0 ORDER BY due LIMIT 1", Now) is not string id) return;
            var mailbox = db;
            try { await ProcessJob(id, ct); }
            catch (Exception error)
            {
                if (db != mailbox || db.Scalar("SELECT status FROM jobs WHERE id=$0", id) as string is not ("Queued" or "Running")) return;
                if (error is ProviderFailure { Retryable: true } && (long)Job(id)["attempts"]! < 3)
                    Hold(id, "Provider unavailable", 30000);
                else
                {
                    Finish(id, "Failed", error is ProviderFailure p ? p.Message : error is DomainError d ? d.Message : "Work interrupted. Review this conversation.");
                    if (error is ProviderFailure { Pause: true } || (Config.Ai == "chatgpt" && error is DomainError { Status: 401 or 403 }))
                        SaveConfig("pause_agent", Config with { Paused = true });
                }
            }
        }
        finally { actor = "owner"; gate.Release(); }
    }

    void Hold(string id, string reason, long delay)
    {
        db.Run("UPDATE jobs SET status='Queued',due=$1,result=$2 WHERE id=$0", id, Now + delay, reason);
        db.Log(actor, "held", reason, Job(id)["thread"] as string, id);
    }
    bool Valid(Dictionary<string, object?> job)
    {
        var anchor = (string)job["anchor"]!;
        var thread = (string)job["thread"]!;
        var config = Config;
        var send = (long)job["canSend"]! == 1;
        var schedule = (string?)job["origin"] == "schedule";
        if (!Running || Live != ((long)job["mode"]! == 1) || config.Version != (long)job["version"]! ||
            !Trusted((string)job["requester"]!, schedule ? "configure" : "delegate", send) ||
            !Trusted(config.PolicyOwner, "configure", send) || (send && !config.AutoSend) ||
            Latest(thread) != anchor ||
            db.Scalar("SELECT id FROM messages WHERE thread=$0 ORDER BY rowid DESC LIMIT 1", thread) as string != anchor) return false;
        var row = Message(anchor);
        if ((long)row["safe"]! != 1 || Blocked((string)row["sender"]!)) return false;
        return !send || !Live || (Reader != "none" && config.Ai != "scripted" && !((string)row["external"]!).StartsWith("capture/"));
    }

    async Task<bool> Refresh(string id, CancellationToken ct)
    {
        if (Reader == "none") return true;
        try { await Sync(ct); } catch (DomainError) { Hold(id, "Waiting for sync", 60000); return false; }
        var needsSent = (long)Job(id)["canSend"]! == 1 || (string?)Job(id)["origin"] == "schedule";
        if (db.Get("sync", "") != "Up to date" && (needsSent || db.Get("sync", "") != "Inbox only"))
        {
            Hold(id, "Waiting for complete Inbox and Sent visibility", 60000);
            return false;
        }
        return true;
    }

    async Task ProcessJob(string id, CancellationToken ct)
    {
        var job = Job(id);
        var thread = (string)job["thread"]!;
        if (!Valid(job)) { Finish(id, "Cancelled", "Thread, restriction or permission changed"); return; }
        if ((string?)job["origin"] != "inbound" || Live)
        {
            if (!await Refresh(id, ct)) return;
            if (!Valid(job)) { Finish(id, "Cancelled", "Conversation changed during refresh"); return; }
        }
        if (db.Scalar("SELECT 1 FROM jobs WHERE thread=$0 AND status='Decision'", thread) != null)
        {
            Finish(id, "Cancelled", "Already waiting for review");
            return;
        }
        if ((long)job["attempts"]! >= 3) { Finish(id, "Failed", "Attempt limit reached"); return; }
        var context = ContextFor((string)job["anchor"]!, (string)job["instruction"]!);
        if (!Budget()) { Hold(id, "Hourly inference limit reached", 60000); return; }
        db.Run("UPDATE jobs SET status='Running',result='Preparing a proposal',attempts=attempts+1 WHERE id=$0", id);
        var model = await Model(ct);
        var original = db;
        Proposal proposal;
        // A grant can be revoked, a task cancelled or the mailbox changed during inference.
        gate.Release();
        try { proposal = await Propose(model, context, ct); }
        finally { await gate.WaitAsync(CancellationToken.None); actor = "runner"; }
        if (original != db || db.Scalar("SELECT status FROM jobs WHERE id=$0", id) as string != "Running") return;
        if (Paused || Config.Paused) { Hold(id, "Paused", 1000); return; }
        job = Job(id);
        if (!Valid(job)) { Finish(id, "Cancelled", "Thread or permission changed during inference"); return; }
        if (proposal.Action == "Decision") { Finish(id, "Decision", "Owner review required"); return; }
        var send = proposal.Action == "Reply" && (long)job["canSend"]! == 1;
        if (send && Live)
        {
            if (!await Refresh(id, ct)) return;
            // Apply owner changes queued behind a slow poll before crossing the submission boundary.
            gate.Release();
            await gate.WaitAsync(CancellationToken.None);
            actor = "runner";
            if (original != db || db.Scalar("SELECT status FROM jobs WHERE id=$0", id) as string != "Running") return;
            if (Paused || Config.Paused) { Hold(id, "Paused", 1000); return; }
            job = Job(id);
        }
        ct.ThrowIfCancellationRequested();
        if (!Valid(job)) { Finish(id, "Cancelled", "Thread or permission changed before submission"); return; }
        var draft = Draft(JsonSerializer.SerializeToElement(new { thread, body = proposal.Body }));
        db.Run("UPDATE jobs SET draft=$1 WHERE id=$0", id, draft.Id);
        if (!send) { Finish(id, "Draft", "Saved for review"); return; }
        await Submit(draft.Id, true, ct, (long)job["mode"]! == 1);
        var state = (string)Message(draft.Id)["state"]!;
        Finish(id, state, state == "Unknown" ? "Uncertain delivery. Check Sent." : "Same-thread reply · " + state);
    }
}
