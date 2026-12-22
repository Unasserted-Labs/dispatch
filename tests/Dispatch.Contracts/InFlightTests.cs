using System.Text.Json;
using Dispatch.Agents;
using Dispatch.Application;
using Dispatch.Domain;
using Dispatch.Mail;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;

public static class InFlightTests
{
    const string Owner = "owner@example.invalid";
    const string Peer = "peer@example.invalid";

    // Deliberately block inference while an owner or another client changes the mailbox.
    sealed class DelayedModel : IAIProvider
    {
        public bool SupportsActions => true;
        public TaskCompletionSource Started { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<Proposal> Result { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Reset()
        {
            Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Result = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        public async Task<Proposal> Propose(AgentInput input, CancellationToken ct)
        {
            Started.SetResult();
            return await Result.Task.WaitAsync(ct);
        }
    }

    sealed class Loopback : IMailReader, IMailSender
    {
        public List<Letter> Pending { get; } = [];
        public List<Envelope> Submissions { get; } = [];
        public bool SentVisible = true;
        public Action? DuringPoll;
        public Task<string> Identify(CancellationToken ct) => Task.FromResult(Owner);
        public Task<Letter?> Fetch(string external, CancellationToken ct) =>
            Task.FromResult(Pending.FirstOrDefault(m => m.External == external));
        public Task<MailPage> Poll(string? checkpoint, CancellationToken ct)
        {
            DuringPoll?.Invoke();
            DuringPoll = null;
            var batch = Pending.ToArray();
            Pending.Clear();
            return Task.FromResult(new MailPage(batch, Rules.Id(), true, SentVisible));
        }

        public Task Validate(string identity, CancellationToken ct) => Task.CompletedTask;
        public Task<Submission> Submit(Envelope envelope, CancellationToken ct)
        {
            Submissions.Add(envelope);
            return Task.FromResult(new Submission(Outcome.Unknown));
        }
    }

    static void Check(bool passed, string message)
    {
        if (!passed) throw new InvalidOperationException(message);
    }

    public static async Task Run()
    {
        var directory = Directory.CreateTempSubdirectory();
        var mail = new Loopback();
        var model = new DelayedModel();
        var keys = new EphemeralDataProtectionProvider();
        Mailbox Open() => new(directory.FullName, keys, "http://127.0.0.1:5288", registry => {
            registry.Reader("fixture", "Fixture inbox", "local", _ => mail);
            registry.Sender("sink", "Test capture", "local", _ => mail);
            registry.AI("delayed", "Delayed proposals", "local", _ => model);
        });
        var box = Open();
        string mailboxId = "";
        async Task<JsonElement> Call(string operation, object? input = null, string? token = null)
        {
            var args = input ?? new { };
            var body = token == null
                ? JsonSerializer.SerializeToElement(new { operation, input = args, mailboxId })
                : JsonSerializer.SerializeToElement(new { operation, input = args });
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var result = await box.Execute(body, token == null ? null : "Bearer " + token, deadline.Token);
            return JsonSerializer.SerializeToElement(result, JsonSerializerOptions.Web);
        }

        async Task<string> Assign(string label, string? token = null)
        {
            var mid = label + "@example.invalid";
            mail.Pending.Add(new(label, mid, Peer, Owner, label, "When are you open?", Rules.Now));
            await Call("sync_mail");
            var thread = (await Call("search_threads", new { query = label }))[0].GetProperty("thread").GetString();
            var task = await Call("assign_task", new { thread, instruction = "Answer this question." }, token);
            return task.GetProperty("id").GetString()!;
        }
        async Task<string?> Status(string id) => (await Call("get_task", new { id })).GetProperty("status").GetString();

        async Task Propose(string id, Func<Task>? whileRunning = null, Proposal? proposal = null, Exception? failure = null)
        {
            model.Reset();
            var tick = box.Tick(default);
            try
            {
                await model.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
                Check(await Status(id) == "Running", "Task must be running while inference is pending.");
                if (whileRunning != null) await whileRunning();
            }
            finally
            {
                if (failure != null) model.Result.SetException(failure);
                else model.Result.SetResult(proposal ?? new Proposal("Reply", "We open at noon."));
                await tick.WaitAsync(TimeSpan.FromSeconds(10));
            }
        }

        try
        {
            mailboxId = (await Call("get_status")).GetProperty("mailboxId").GetString()!;
            mailboxId = (await Call("create_mailbox", new { email = Owner })).GetProperty("mailboxId").GetString()!;
            await Call("configure_mail", new { reader = "fixture", sender = "sink" });
            await Call("configure_ai", new { ai = "delayed" });
            await Call("set_delivery", new { live = true, confirm = Owner });
            int version = (await Call("get_agent_config")).GetProperty("version").GetInt32();
            await Call("configure_agent", new { version, enabled = true, autoSend = true, live = true, hourlyLimit = 30 });

            var grant = await Call("create_grant", new { name = "Operator", live = true,
                scopes = new[] { "read", "draft", "delegate", "send" } });
            var revoked = await Assign("revoked", grant.GetProperty("token").GetString());
            await Propose(revoked, () => Call("revoke_grant", new { id = grant.GetProperty("id").GetString() }));
            Check(await Status(revoked) == "Cancelled", "Revoked authority survived inference.");

            // Queue an owner revocation from inside the final provider poll, while the
            // runner has reacquired the mailbox lock. It must win before submission.
            var lastGrant = await Call("create_grant", new { name = "Operator 2", live = true,
                scopes = new[] { "read", "draft", "delegate", "send" } });
            var late = await Assign("late", lastGrant.GetProperty("token").GetString());
            Task<JsonElement>? revocation = null;
            await Propose(late, () => {
                mail.DuringPoll = () => revocation = Call("revoke_grant", new { id = lastGrant.GetProperty("id").GetString() });
                return Task.CompletedTask;
            });
            await (revocation ?? throw new Exception("Provider was not refreshed before submitting."));
            Check(await Status(late) == "Cancelled", "Revocation queued during final refresh was ignored.");

            var paused = await Assign("paused");
            await Propose(paused, () => Call("set_pause", new { paused = true }));
            Check(await Status(paused) == "Queued", "Pause did not hold the proposal.");
            await Call("cancel_task", new { id = paused });
            await Call("set_pause", new { paused = false });

            var interrupted = await Assign("switch");
            await Propose(interrupted, () => Call("create_mailbox", new { email = "other@example.invalid" }));
            var originalId = mailboxId;
            mailboxId = (await Call("get_status")).GetProperty("mailboxId").GetString()!;
            Check((await Call("list_tasks")).GetArrayLength() == 0, "Task crossed mailbox boundary.");
            await Call("select_mailbox", new { mailboxId = originalId });
            mailboxId = originalId;
            Check(await Status(interrupted) == "Cancelled", "Interrupted inference resumed in another session.");

            var changed = await Assign("changed");
            await Propose(changed, () => {
                // The owner replied in webmail during inference. The sender-supplied Date is older.
                mail.Pending.Add(new("manual", "manual@example.invalid", Owner, Peer, "changed",
                    "Already answered.", Rules.Now - 60_000, true, false, "changed@example.invalid"));
                return Task.CompletedTask;
            });
            Check(await Status(changed) == "Cancelled", "A stale reply passed the final refresh.");

            var outage = await Assign("outage");
            await Propose(outage, () => { mail.SentVisible = false; return Task.CompletedTask; });
            Check(await Status(outage) == "Queued", "Missing Sent visibility must hold a reply.");
            mail.SentVisible = true;
            await Call("cancel_task", new { id = outage });

            var unsupported = await Assign("unsupported");
            await Propose(unsupported, proposal: new("Forward", "Forward this elsewhere."));
            Check(await Status(unsupported) == "Decision", "Unsupported action was not held for review.");

            var failed = await Assign("disconnected");
            await Propose(failed, failure: new ProviderFailure("Connection expired.", pause: true));
            Check(await Status(failed) == "Failed" && (await Call("get_agent_config")).GetProperty("paused").GetBoolean(),
                "Authentication failure should stop the runner.");
            await Call("resume_agent");
            Check(mail.Submissions.Count == 0 && (await Call("search_threads", new { filter = "drafts" })).GetArrayLength() == 0,
                "An invalidated proposal produced an action.");

            var unknown = await Assign("uncertain");
            await Propose(unknown);
            Check(await Status(unknown) == "Unknown", "Lost acknowledgement reported as success.");
            box.Dispose();
            box = Open();
            await box.Tick(default);
            Check(await Status(unknown) == "Unknown" && mail.Submissions.Count == 1, "Unknown submission retried on restart.");
            // Recreate the last durable state if the process exited immediately after DATA,
            // before either the job or the corresponding message could record the response.
            box.Dispose();
            using (var db = new SqliteConnection(new SqliteConnectionStringBuilder {
                DataSource = Path.Combine(directory.FullName, mailboxId + ".sqlite"), Pooling = false
            }.ToString()))
            {
                db.Open();
                using var crash = db.CreateCommand();
                crash.CommandText = """
                    UPDATE jobs SET status='Running' WHERE id=$job;
                    UPDATE messages SET state='Submitting' WHERE id=(SELECT draft FROM jobs WHERE id=$job);
                    """;
                crash.Parameters.AddWithValue("$job", unknown);
                Check(crash.ExecuteNonQuery() == 2, "Failed to prepare interrupted delivery fixture.");
            }
            box = Open();
            await box.Tick(default);
            Check(await Status(unknown) == "Unknown" && mail.Submissions.Count == 1, "Interrupted submission was lost or replayed.");
            var sent = mail.Submissions.Single();
            Check(sent.Automatic && sent.To == Peer && sent.InReplyTo == "uncertain@example.invalid", "Wrong reply target.");
            mail.Pending.Add(new("receipt", sent.MessageId, Owner, Peer, sent.Subject, sent.Body, Rules.Now, true, false, sent.InReplyTo));
            await Call("sync_mail");
            Check(await Status(unknown) == "Accepted" && mail.Submissions.Count == 1, "Failed to reconcile Sent evidence.");
            Console.WriteLine("PASS in-flight permission changes, stale work, proposal policy and unknown delivery recovery");
        }
        finally
        {
            box.Dispose();
            directory.Delete(true);
        }
    }
}
