using Dispatch.Domain;
using System.Text.Json;
using static Dispatch.Domain.Rules;

namespace Dispatch.Application;

public sealed partial class Mailbox
{
    sealed record DeliveryPlan(string Id, string Thread, string Subject, string Recipient, long Due, bool Live, string Owner, string Transport);
    DeliveryPlan[] Plans => db.Get<DeliveryPlan[]>("outbox", []);
    string Transport => db.Get("transportVersion", "");
    bool CanStart(MailItem row) => caller is { } grant && grant.Scopes.Contains("initiate") &&
        row.Author == grant.Id && row.Parent == null && Can("submit_draft");

    object Plan(string op, JsonElement input)
    {
        var row = Message(Required(input, "id"));
        var plans = Plans;
        var prior = plans.SingleOrDefault(x => x.Id == row.Id);
        if (caller != null && (row.Author != actor || prior != null && prior.Owner != actor))
            throw new DomainError("Cannot manage another author's schedule.", 403);
        if (op == "cancel_scheduled")
        {
            if (prior == null) throw new DomainError("Already released or cancelled.", 409);
            RestoreDraft(prior, "Cancelled");
            return new { state = "Draft" };
        }
        if (row.State != (prior == null ? "Draft" : "Scheduled") || (op == "reschedule_email") != (prior != null))
            throw new DomainError("Refresh the draft or schedule.", 409);
        if (caller != null && row.Parent == null && !CanStart(row)) throw new DomainError("New conversations require initiate.",403);
        if (Live != Flag(input,"live") || Blocked(row.Recipient) || row.Recipient == db.Address)
            throw new DomainError("Recipient restricted or delivery mode changed.",409);
        if (!input.TryGetProperty("due",out var raw) || raw.ValueKind != JsonValueKind.Number || !raw.TryGetInt64(out var due)
            || due <= Now || due > Now + 365L * 86400000) throw new DomainError("Choose a future time within one year.");
        var plan = new DeliveryPlan(row.Id,row.Thread,row.Subject,row.Recipient,due,Live,actor,Transport);
        db.Atomic(() =>
        {
            db.Set("outbox",plans.Where(x=>x.Id!=row.Id).Append(plan).OrderBy(x=>x.Due).ToArray());
            db.Use(c=>c.Messages.Where(x=>x.Id==row.Id).ExecuteUpdate(s=>s.SetProperty(x=>x.State,"Scheduled")));
            db.Log(actor,op,"Scheduled for " + DateTimeOffset.FromUnixTimeMilliseconds(due).ToString("u"),row.Thread);
        });
        return plan;
    }
    void RestoreDraft(DeliveryPlan plan, string reason) => db.Atomic(() =>
    {
        db.Set("outbox", Plans.Where(x=>x.Id!=plan.Id).ToArray());
        db.Use(c=>c.Messages.Where(x=>x.Id==plan.Id && x.State=="Scheduled").ExecuteUpdate(s=>s.SetProperty(x=>x.State,"Draft")));
        db.Log(actor,"schedule",reason,plan.Thread);
    });

    async Task<bool> ReleaseDue(CancellationToken ct)
    {
        if (Paused || Plans.FirstOrDefault() is not { } plan || plan.Due > Now) return false;
        var previous = actor;
        try
        {
            actor = plan.Owner;
            if (plan.Owner != "owner")
            {
                caller = FindGrant(plan.Owner);
                if (caller == null || caller.Revoked || !Can("submit_draft")) throw new DomainError("Grant revoked.");
            }
            if (Transport != plan.Transport || Live != plan.Live || Now - plan.Due > 3600000)
                throw new DomainError("Review overdue delivery or changed connection.");
            if (Message(plan.Id).Parent != null && Live)
            {
                if (Reader=="none") throw new DomainError("Cannot verify reply.");
                await Sync(ct);
                if (db.Get("sync","")=="Catching up" || !db.Get("sentVisible",false)) throw new DomainError("Incomplete history.");
            }
            await Submit(plan.Id,false,ct,plan.Live,true);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            RestoreDraft(plan,"Scheduled delivery needs review");
            ReviewReady?.Invoke();
        }
        finally { caller=null; actor=previous; }
        return true;
    }
}
