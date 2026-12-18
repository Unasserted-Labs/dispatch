using Dispatch.Agents;
using Dispatch.Domain;
using Dispatch.Mail;
using Dispatch.Persistence;

namespace Dispatch.Application;

public sealed class DispatchWorker(ConnectionSettings connections, DispatchStore store, ReplyWriter writer, ILogger<DispatchWorker> logger) : BackgroundService
{
    private MailSettings mail => connections.Current.Mail;
    private DispatchService service => connections.Current.Service;
    private InboxMonitor inbox => connections.Current.Inbox;
    private MailTransport transport => connections.Current.Transport;

    private async Task WithMailbox(Func<CancellationToken, Task> work, CancellationToken ct)
    {
        await connections.Gate.WaitAsync(ct);
        try { await work(ct); }
        finally { connections.Gate.Release(); }
    }

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        // Do not expose a stale in-flight status via the owner API on restart.
        Recover();
        return base.StartAsync(cancellationToken);
    }
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.WhenAll(DeliveryLoop(stoppingToken), InboxLoop(stoppingToken), ReplyLoop(stoppingToken));
    }
    private void Recover()
    {
        foreach (var header in store.List())
        {
            var snapshot = store.Read(header.Id);
            if (!snapshot.Deliveries.Any(d => d.State == "Sending") && !snapshot.ReplyJobs.Any(j => j.State == "Running")) continue;
            store.Update(header.Id, w => {
                foreach (var delivery in w.Deliveries.Where(d => d.State == "Sending"))
                {
                    delivery.State = "Unknown"; delivery.Detail = "The process stopped during submission. Check your mailbox before preparing a replacement. No automatic resend.";
                    Rules.Find(w.Drafts, delivery.DraftId).State = "Unknown";
                }
                foreach (var job in w.ReplyJobs.Where(j => j.State == "Running")) { job.State = "Failed"; job.Detail = "Interrupted while generating. Retry explicitly; no billable call was replayed."; }
                return true;
            });
        }
    }
    private async Task DeliveryLoop(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await WithMailbox(DeliverOne, ct); }
            catch (Exception ex) when (!ct.IsCancellationRequested) { logger.LogWarning("Delivery worker iteration failed ({Kind}); no automatic replay of in-flight sends.", ex.GetType().Name); }
            await Task.Delay(TimeSpan.FromSeconds(2), ct);
        }
    }
    private bool IsPaused(Workspace w) => w.MailPolicies.Any(p => p.Paused) ||
        (mail.LiveSending && w.Deliveries.Count(d => d.State == "Submitted" && d.CompletedAt >= DateTimeOffset.UtcNow.AddDays(-1)) >= (w.MailPolicies.SingleOrDefault()?.DailyLimit ?? 25));

    private async Task DeliverOne(CancellationToken ct)
    {
        foreach (var header in store.WorkspacesWithQueuedDeliveries())
        {
            var snapshot = store.Read(header.Id);
            if (!inbox.CanSend(header.Id) || IsPaused(snapshot)) continue;
            var candidate = snapshot.Deliveries.FirstOrDefault(d => d.State == "Queued" && d.DueAt <= DateTimeOffset.UtcNow);
            if (candidate is null) continue;
            var envelope = store.Update<OutboundEnvelope?>(header.Id, w => {
                if (IsPaused(w)) return null;
                var delivery = Rules.Find(w.Deliveries, candidate.Id); if (delivery.State != "Queued") return null;
                var d = Rules.Find(w.Drafts, delivery.DraftId); var c = Rules.Find(w.Contacts, d.ContactId); var t = Rules.Find(w.Threads, d.ThreadId);
                if (d.State != "Queued" || d.Version != delivery.DraftVersion || !Rules.Eligible(c) || d.To != c.Email ||
                    delivery.ApprovedHash != d.ApprovedHash || delivery.ApprovedHash != service.Fingerprint(w, d) || !service.StillEligible(w, d))
                { delivery.State = "Cancelled"; delivery.Detail = "Recipient, approval, provider or conversation changed before sending."; Rules.Invalidate(w, d); return null; }
                delivery.Attempts++; delivery.State = "Sending"; d.State = "Sending";
                var messages = w.Messages.Where(m => m.ThreadId == t.Id).OrderBy(m => m.At).ToArray();
                return new(w.Id, delivery.Id, d.Id, t.Id, d.To, d.Subject, DispatchService.RenderBody(w, d), messages.LastOrDefault()?.MessageId, messages.Select(m => m.MessageId).ToArray());
            });
            if (envelope is null) return;
            try
            {
                var receipt = await transport.Send(service.RenderInventory(envelope), ct);
                store.Update(header.Id, w => {
                    var delivery = Rules.Find(w.Deliveries, envelope.DeliveryId); delivery.State = receipt.State; delivery.CompletedAt = DateTimeOffset.UtcNow; delivery.Detail = receipt.Detail;
                    var d = Rules.Find(w.Drafts, envelope.DraftId); d.State = receipt.State == "Captured" ? "Captured" : "Sent";
                    w.Messages.Add(new() { ThreadId = envelope.ThreadId, Direction = "Outbound", MailboxId = mail.MailboxId, From = receipt.From, To = envelope.To,
                        Subject = envelope.Subject, Body = envelope.Body, MessageId = receipt.MessageId, InReplyTo = envelope.InReplyTo, Simulated = receipt.State == "Captured" });
                    var t = Rules.Find(w.Threads, envelope.ThreadId); t.Version++; t.UpdatedAt = DateTimeOffset.UtcNow;
                    Rules.Audit(w, "delivery-worker", receipt.State, delivery.Id); return true;
                });
            }
            catch (MailRejectedException refusal)
            {
                store.Update(header.Id, w => {
                    var item = Rules.Find(w.Deliveries, envelope.DeliveryId);
                    var draft = Rules.Find(w.Drafts, item.DraftId);
                    if (refusal.IsTransient && item.Attempts < 3)
                    {
                        item.State = draft.State = "Queued";
                        item.DueAt = DateTimeOffset.UtcNow.AddMinutes(item.Attempts * 5);
                        item.Detail = "Temporary SMTP refusal. Retrying after revalidation.";
                    }
                    else
                    {
                        item.State = "Rejected";
                        item.Detail = "SMTP server rejected the message. Review the recipient and mailbox.";
                        Rules.Invalidate(w, draft);
                        draft.State = "Draft";
                        draft.ApprovedHash = null;
                        draft.ApprovedAt = null;
                        draft.ApprovedBy = null;
                        draft.Version++;
                    }
                    Rules.Audit(w, "delivery-worker", item.State, item.Id);
                    return true;
                });
            }
            catch (Exception ex)
            {
                store.Update(header.Id, w => {
                    var delivery = Rules.Find(w.Deliveries, envelope.DeliveryId); delivery.State = "Unknown";
                    delivery.Detail = "Submission was not confirmed (" + ex.GetType().Name + "). Inspect the original mailbox before any replacement; automatic retries are disabled.";
                    Rules.Find(w.Drafts, envelope.DraftId).State = "Unknown"; return true;
                });
            }
            return; // One submission per tick; Fire releases a queue, not an unbounded network burst.
        }
    }
    private async Task InboxLoop(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await WithMailbox(token => inbox.Poll(token), ct); }
            catch (Exception ex) when (!ct.IsCancellationRequested) { store.Set("mail-status", "IMAP sync failed (" + ex.GetType().Name + "). Verify mailbox configuration. No message cursor was skipped for the failed operation."); }
            await connections.Wake.WaitAsync(inbox.PollDelay, ct);
        }
    }
    private async Task ReplyLoop(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { if (store.Get("ai-paused", "").Length == 0) await DraftOne(ct); }
            catch (Exception ex) when (!ct.IsCancellationRequested) { store.Set("ai-paused", "Reply worker paused after " + ex.GetType().Name + ". Inspect Settings before resuming."); }
            await Task.Delay(TimeSpan.FromSeconds(2), ct);
        }
    }
    private async Task DraftOne(CancellationToken ct)
    {
        foreach (var header in store.WorkspacesWithPendingReplies())
        {
            var snapshot = store.Read(header.Id); var candidate = snapshot.ReplyJobs.FirstOrDefault(j => j.State == "Pending");
            if (candidate is null) continue;
            var accepted = store.Update(header.Id, w => {
                var job = Rules.Find(w.ReplyJobs, candidate.Id); var t = Rules.Find(w.Threads, job.ThreadId);
                if (job.State != "Pending") return false;
                if (job.ContextVersion != t.Version || Rules.Find(w.Contacts, t.ContactId).Suppressed) { job.State = "Superseded"; return false; }
                if (service.HandleReplyPolicy(w, job, t)) return false;
                job.State = "Running"; return true;
            });
            if (!accepted) return;
            try
            {
                var settings = store.Get("app", new AppSettings());
                var context = store.Read(header.Id);
                var contextHash = ContextHash(context, candidate.ThreadId);
                var response = await writer.Write(context, candidate, settings, ct);
                store.Update(header.Id, w => {
                    var job = Rules.Find(w.ReplyJobs, candidate.Id); var t = Rules.Find(w.Threads, job.ThreadId); var c = Rules.Find(w.Contacts, t.ContactId);
                    if (job.State != "Running" || t.Version != job.ContextVersion || c.Suppressed || contextHash != ContextHash(w, candidate.ThreadId) || settings != store.Get("app", new AppSettings()))
                    { job.State = "Superseded"; job.Detail = "The contact, conversation, instructions or provider changed during generation; output was discarded."; return true; }
                    if (response.Body.StartsWith("[NO REPLY]", StringComparison.Ordinal)) { job.State = "NoReplySuggested"; job.Detail = response.Body[..Math.Min(response.Body.Length, 1000)]; return true; }
                    w.Drafts.Add(new() { ThreadId = t.Id, ContactId = c.Id, CampaignId = t.CampaignId, To = c.Email,
                        Subject = t.Subject.StartsWith("Re:", StringComparison.OrdinalIgnoreCase) ? t.Subject : "Re: " + t.Subject,
                        Body = response.Body, Origin = response.Origin, ContextVersion = t.Version });
                    job.State = "Done"; Rules.Audit(w, "reply-worker", "draft_prepared_not_sent", t.Id); return true;
                });
            }
            catch (Exception ex)
            {
                var detail = ex is DomainError error ? error.Message : "Generation failed (" + ex.GetType().Name + "). No incomplete output was stored.";
                store.Update(header.Id, w => { var job = Rules.Find(w.ReplyJobs, candidate.Id); job.State = "Failed"; job.Detail = detail; return true; });
                store.Set("ai-paused", detail);
            }
            return;
        }
    }
    private static string ContextHash(Workspace workspace, string threadId)
    {
        var thread = Rules.Find(workspace.Threads, threadId);
        var contact = Rules.Find(workspace.Contacts, thread.ContactId);
        var campaign = thread.CampaignId is null ? null : Rules.Find(workspace.Campaigns, thread.CampaignId);
        return Rules.Hash(System.Text.Json.JsonSerializer.Serialize(new { workspace.Instructions,
            contact = new { contact.Id, contact.Name, contact.Email, contact.Language, contact.Region, contact.Tags, contact.Genres,
                contact.Summary, contact.RelationshipNotes, contact.Sources, contact.PolicyVersion },
            policy = workspace.MailPolicies.SingleOrDefault()?.Version, product = DispatchService.ProductStamp(workspace, new Draft { CampaignId = thread.CampaignId }), threadVersion = thread.Version, campaignInstructions = campaign?.Instructions }));
    }
}
