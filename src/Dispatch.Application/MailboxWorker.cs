using System.Threading.Channels;
using Dispatch.Agents;
using Dispatch.Domain;
using System.Text.Json;
using static Dispatch.Domain.Rules;

namespace Dispatch.Application;

public sealed class MailboxWorker(Mailbox mailbox, ILogger<MailboxWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var workers = new List<Task>();
        try
        {
            await foreach (var account in mailbox.Registrations(ct))
                workers.Add(Run(account,ct));
        }
        finally { await Task.WhenAll(workers); }
    }
    async Task Run(Mailbox account, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await account.TickHere(ct); await account.WaitForWork(ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception error) { log.LogWarning("Worker interrupted ({Kind})", error.GetType().Name); await Task.Delay(TimeSpan.FromSeconds(5),ct); }
        }
    }
}

public sealed partial class Mailbox
{
    long nextPoll, nextCleanup;
    // A hint, never the source of truth. A wake arriving between the query and ReadAsync is retained.
    readonly Channel<bool> changes = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
    {
        SingleReader = true, FullMode = BoundedChannelFullMode.DropWrite
    });
    void Wake() => changes.Writer.TryWrite(true);

    internal async Task WaitForWork(CancellationToken ct)
    {
        long deadline;
        await gate.WaitAsync(ct);
        try
        {
            deadline = Reader == "none" ? nextCleanup : Math.Min(nextPoll, nextCleanup);
            if (!Paused && Plans.FirstOrDefault() is { } plan) deadline = Math.Min(deadline,plan.Due);
            if (Running && db.Use(c => c.Jobs.Where(j => j.Status == "Queued").Min(j => (long?)j.Due)) is long due)
                deadline = Math.Min(deadline, due);
        }
        finally { gate.Release(); }
        using var timer = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timer.CancelAfter(TimeSpan.FromMilliseconds(Math.Clamp(deadline - Now, 0, 3600000)));
        try { await changes.Reader.ReadAsync(timer.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
    }

    AgentInput ContextFor(string message, string instruction)
    {
        var row = Message(message);
        var body = row.Body;
        var available=Permissions.Where(x=>x.Value!="Off").Select(x=>x.Key).ToArray();
        var instructions=Config.Instructions;
        if(available.Length>0) instructions+="\nAvailable filing and work actions: "+JsonSerializer.Serialize(new {
            available, folders=Folders.Where(f=>f.Destination).Select(f=>f.Name), recipients=Targets });
        return new(instructions,instruction,row.Subject,body) { Reference = ReferenceText(row.Subject+" "+body) };
    }

    static readonly IAgentRuntime Runtime = new MicrosoftAgentRuntime();
    static async Task<Proposal> Propose(IAIProvider model, AgentInput input, CancellationToken ct, Func<CancellationToken,Task<string?>>? history = null)
    {
        if (input.Body.Length > 8000 || Risk.NeedsReview(input)) return new("Decision", "Requires owner review");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(50));
        var proposal = await Runtime.Execute(model,input,history,timeout.Token);
        if (proposal.Body.Length is < 1 or > 8000 || string.IsNullOrWhiteSpace(proposal.Body) ||
            proposal.Action is not ("Decision" or "Draft" or "Reply" or "Actions")) return new("Decision", "Invalid proposal");
        return model.SupportsActions ? proposal : proposal with { Action = "Draft" };
    }
    bool Budget()
    {
        var cutoff = Now - 3600000;
        db.Use(c => c.Usage.Where(x => x.At < cutoff).ExecuteDelete());
        if (db.Use(c => c.Usage.Count()) >= Config.HourlyLimit) return false;
        db.Insert(new Usage(Now));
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
    public Task Tick(CancellationToken ct) => (selected ?? this).TickHere(ct);

    internal async Task TickHere(CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        var refresh = false;
        try
        {
            actor = "runner";
            workerStarted = true;
            if (snapshot == null) RefreshTray(); // Available before a slow initial provider poll.
            refresh = await ReleaseDue(ct);
            if (Now >= nextCleanup) { refresh = true; Expire(); nextCleanup = Now + 3600000; }
            if (Reader != "none" && Now >= nextPoll)
            {
                refresh = true;
                nextPoll = Now + 60000;
                try { await Sync(ct); }
                catch (DomainError) { return; }
                if (db.Get("sync", "") == "Catching up") nextPoll = Now + 2000;
            }
            if (!Running) return;
            if (db.Use(c => c.Jobs.Where(j => j.Status == "Queued" && j.Due <= Now).OrderBy(j => j.Due).Select(j => j.Id).FirstOrDefault()) is not string id) return;
            refresh = true;
            var mailbox = db;
            try { await ProcessJob(id, ct); }
            catch (Exception error)
            {
                if (db != mailbox || db.Use(c => c.Jobs.Where(j => j.Id == id).Select(j => j.Status).SingleOrDefault()) is not ("Queued" or "Running")) return;
                if (error is ProviderFailure { Retryable: true } && Job(id).Attempts < 3)
                    Hold(id, "Provider unavailable", 30000);
                else
                {
                    Finish(id, "Failed", error is ProviderFailure p ? p.Message : error is DomainError d ? d.Message : "Work interrupted. Review this conversation.");
                    if (error is ProviderFailure { Pause: true } || (Config.Ai == "chatgpt" && error is DomainError { Status: 401 or 403 }))
                        SaveConfig("pause_agent", Config with { Paused = true });
                }
            }
        }
        finally
        {
            actor = "owner";
            if (refresh) RefreshTray();
            gate.Release();
        }
    }

    void Hold(string id, string reason, long delay)
    {
        db.Use(c => c.Jobs.Where(j => j.Id == id).ExecuteUpdate(u => u.SetProperty(j => j.Status, "Queued").SetProperty(j => j.Due, Now + delay).SetProperty(j => j.Result, reason)));
        db.Log(actor, "held", reason, Job(id).Thread, id);
    }
    bool Valid(JobEntry job)
    {
        var anchor = job.Anchor;
        var thread = job.Thread;
        var config = Config;
        var send = job.CanSend;
        var schedule = job.Origin == "schedule";
        if (!Running || Live != (job.Mode) || config.Version != job.Version ||
            !Trusted(job.Requester, schedule ? "configure" : "delegate", send) ||
            !Trusted(config.PolicyOwner, "configure", send) || (send && !config.AutoSend) ||
            Latest(thread) != anchor ||
            LastInserted(thread) != anchor) return false;
        var row = Message(anchor);
        if (row.Safe == false || Blocked(row.Sender)) return false;
        return !send || !Live || (Reader != "none" && config.Ai != "scripted" && !(row.External).StartsWith("capture/"));
    }

    async Task<bool> Refresh(string id, CancellationToken ct)
    {
        if (Reader == "none") return true;
        try { await Sync(ct); } catch (DomainError) { Hold(id, "Waiting for sync", 60000); return false; }
        var needsSent = Job(id).CanSend || Job(id).Origin == "schedule";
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
        var thread = job.Thread;
        if (!Valid(job)) { Finish(id, "Cancelled", "Thread, restriction or permission changed"); return; }
        if (job.Origin != "inbound" || Live)
        {
            if (!await Refresh(id, ct)) return;
            if (!Valid(job)) { Finish(id, "Cancelled", "Conversation changed during refresh"); return; }
        }
        if (HasDecision(thread))
        {
            Finish(id, "Cancelled", "Already waiting for review");
            return;
        }
        if (job.Attempts >= 3) { Finish(id, "Failed", "Attempt limit reached"); return; }
        var context = ContextFor(job.Anchor, job.Instruction);
        if (!Budget()) { Hold(id, "Hourly inference limit reached", 60000); return; }
        if (db.Use(c => c.Jobs.Where(j => j.Id == id && j.Status == "Queued").ExecuteUpdate(u => u.SetProperty(j => j.Status, "Running").SetProperty(j => j.Result, "Preparing a proposal").SetProperty(j => j.Attempts, j => j.Attempts + 1))) != 1) return;
        var model = await Model(ct);
        var original = db;
        Proposal proposal;
        // A grant can be revoked, a task cancelled or the mailbox changed during inference.
        gate.Release();
        async Task<string?> History(CancellationToken token)
        {
            await gate.WaitAsync(token);
            try
            {
                if(original!=db || !db.Use(c=>c.Jobs.Any(j=>j.Id==id && j.Status=="Running")) || !Valid(Job(id))) return null;
                var anchor = Message(job.Anchor);
                var data = db.Use(c=>c.Messages.Where(m=>m.Thread==thread && m.Id!=anchor.Id && m.Direction!="drafts"
                        && (m.Sender==anchor.Sender || m.Recipient==anchor.Sender))
                    .OrderByDescending(m=>m.At).Take(4).Select(m=>new { m.Direction, body=m.Body.Substring(0,1000) }).ToArray());
                if(data.Length==0 || data.Any(m=>Risk.NeedsReview(context with {Body=m.body})) || !Budget()) return null;
                return JsonSerializer.Serialize(data);
            }
            finally { gate.Release(); }
        }
        try { proposal = await Propose(model, context, ct, History); }
        finally { await gate.WaitAsync(CancellationToken.None); actor = "runner"; }
        if (original != db || db.Use(c => c.Jobs.Where(j => j.Id == id).Select(j => j.Status).SingleOrDefault()) != "Running") return;
        if (Paused || Config.Paused) { Hold(id, "Paused", 1000); return; }
        job = Job(id);
        if (!Valid(job)) { Finish(id, "Cancelled", "Thread or permission changed during inference"); return; }
        if (proposal.Action == "Decision") { Finish(id, "Decision", "Owner review required"); return; }
        if (proposal.Action=="Actions" && Live)
        {
            if (!await Refresh(id,ct)) return;
            gate.Release();
            await gate.WaitAsync(CancellationToken.None);
            actor="runner";
            if (!db.Use(c=>c.Jobs.Any(j=>j.Id==id && j.Status=="Running"))) return;
            if (!Valid(Job(id))) { Finish(id,"Cancelled","Mailbox changed before applying actions"); return; }
        }
        if (proposal.Action=="Actions")
        {
            try { await ApplyProposal(job,proposal.Body,ct); }
            catch(Exception) when(!ct.IsCancellationRequested) { Finish(id,"Decision","Check proposed actions and provider state before proceeding."); }
            return;
        }
        var send = context.Reference.Length==0 && proposal.Action == "Reply" && job.CanSend;
        if (send && Live)
        {
            if (!await Refresh(id, ct)) return;
            // Apply owner changes queued behind a slow poll before crossing the submission boundary.
            gate.Release();
            await gate.WaitAsync(CancellationToken.None);
            actor = "runner";
            if (original != db || db.Use(c => c.Jobs.Where(j => j.Id == id).Select(j => j.Status).SingleOrDefault()) != "Running") return;
            if (Paused || Config.Paused) { Hold(id, "Paused", 1000); return; }
            job = Job(id);
        }
        ct.ThrowIfCancellationRequested();
        if (!Valid(job)) { Finish(id, "Cancelled", "Thread or permission changed before submission"); return; }
        Saved draft = null!;
        db.Atomic(() =>
        {
            draft = Draft(JsonSerializer.SerializeToElement(new { thread, body = proposal.Body }));
            db.Use(c => c.Jobs.Where(j => j.Id == id).ExecuteUpdate(u => u.SetProperty(j => j.Draft, draft.Id)));
        });
        if (!send) { Finish(id, "Draft", "Saved for review"); return; }
        await Submit(draft.Id, true, ct, job.Mode);
        var state = Message(draft.Id).State;
        Finish(id, state, state == "Unknown" ? "Uncertain delivery. Check Sent." : "Same-thread reply · " + state);
    }
}
