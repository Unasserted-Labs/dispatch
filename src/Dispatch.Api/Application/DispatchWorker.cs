using Dispatch.Agents;
using Dispatch.Domain;
using Dispatch.Mail;
using Dispatch.Persistence;

namespace Dispatch.Application;

public sealed class DispatchWorker(DispatchStore store, MailSettings mail, MailTransport transport, InboxMonitor inbox, ReplyWriter writer, ILogger<DispatchWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        Recover();
        await Task.WhenAll(DeliveryLoop(stoppingToken), InboxLoop(stoppingToken), ReplyLoop(stoppingToken));
    }
    private void Recover()
    {
        foreach (var header in store.List())
        {
            var snapshot = store.Read(header.Id);
            if (WorkspaceMigrations.NeedsApprovalUpgrade(snapshot))
                snapshot = store.Update(header.Id, w => { WorkspaceMigrations.UpgradeApprovals(w, mail.Identity); return w; });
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
            try { await DeliverOne(ct); }
            catch (Exception ex) when (!ct.IsCancellationRequested) { logger.LogWarning("Delivery worker iteration failed ({Kind}); no automatic replay of in-flight sends.", ex.GetType().Name); }
            await Task.Delay(TimeSpan.FromSeconds(2), ct);
        }
    }
    private async Task DeliverOne(CancellationToken ct)
    {
        foreach (var header in store.List())
        {
            var snapshot = store.Read(header.Id);
            var candidate = snapshot.Deliveries.FirstOrDefault(d => d.State == "Queued" && d.DueAt <= DateTimeOffset.UtcNow);
            if (candidate is null) continue;
            var envelope = store.Update<OutboundEnvelope?>(header.Id, w => {
                var delivery = Rules.Find(w.Deliveries, candidate.Id); if (delivery.State != "Queued") return null;
                var d = Rules.Find(w.Drafts, delivery.DraftId); var c = Rules.Find(w.Contacts, d.ContactId); var t = Rules.Find(w.Threads, d.ThreadId);
                if (d.State != "Queued" || d.Version != delivery.DraftVersion || !Rules.Eligible(c) || d.To != c.Email ||
                    delivery.ApprovedHash != d.ApprovedHash || delivery.ApprovedHash != Rules.ApprovalHash(d, c, t, mail.Identity))
                { delivery.State = "Cancelled"; delivery.Detail = "Recipient, approval, provider or conversation changed before sending."; Rules.Invalidate(w, d); return null; }
                delivery.State = "Sending"; d.State = "Sending";
                var messages = w.Messages.Where(m => m.ThreadId == t.Id).OrderBy(m => m.At).ToArray();
                return new(w.Id, delivery.Id, d.Id, t.Id, d.To, d.Subject, d.Body, messages.LastOrDefault()?.MessageId, messages.Select(m => m.MessageId).ToArray());
            });
            if (envelope is null) return;
            try
            {
                var receipt = await transport.Send(envelope, ct);
                store.Update(header.Id, w => {
                    var delivery = Rules.Find(w.Deliveries, envelope.DeliveryId); delivery.State = receipt.State; delivery.CompletedAt = DateTimeOffset.UtcNow; delivery.Detail = receipt.Detail;
                    var d = Rules.Find(w.Drafts, envelope.DraftId); d.State = receipt.State == "Captured" ? "Captured" : "Sent";
                    w.Messages.Add(new() { ThreadId = envelope.ThreadId, Direction = "Outbound", From = receipt.From, To = envelope.To,
                        Subject = envelope.Subject, Body = envelope.Body, MessageId = receipt.MessageId, InReplyTo = envelope.InReplyTo, Simulated = receipt.State == "Captured" });
                    var t = Rules.Find(w.Threads, envelope.ThreadId); t.Version++; t.UpdatedAt = DateTimeOffset.UtcNow;
                    Rules.Audit(w, "delivery-worker", receipt.State, delivery.Id); return true;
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
            try { await inbox.Poll(ct); }
            catch (Exception ex) when (!ct.IsCancellationRequested) { store.Set("mail-status", "IMAP sync failed (" + ex.GetType().Name + "). Verify mailbox configuration. No message cursor was skipped for the failed operation."); }
            await Task.Delay(TimeSpan.FromSeconds(30), ct);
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
        foreach (var header in store.List())
        {
            var snapshot = store.Read(header.Id); var candidate = snapshot.ReplyJobs.FirstOrDefault(j => j.State == "Pending");
            if (candidate is null) continue;
            var accepted = store.Update(header.Id, w => {
                var job = Rules.Find(w.ReplyJobs, candidate.Id); var t = Rules.Find(w.Threads, job.ThreadId);
                if (job.State != "Pending") return false;
                if (job.ContextVersion != t.Version || Rules.Find(w.Contacts, t.ContactId).Suppressed) { job.State = "Superseded"; return false; }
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
                    if (t.Version != job.ContextVersion || c.Suppressed || contextHash != ContextHash(w, candidate.ThreadId) || settings != store.Get("app", new AppSettings()))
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
            threadVersion = thread.Version, campaignInstructions = campaign?.Instructions }));
    }
}
