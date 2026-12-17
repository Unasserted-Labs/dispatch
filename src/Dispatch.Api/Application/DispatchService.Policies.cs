using System.Text.Json;
using Dispatch.Domain;

namespace Dispatch.Application;

public sealed partial class DispatchService
{
    private static object InboxBrief(Workspace w, JsonElement p)
    {
        var decisionsOnly = Rules.Flag(p, "decisionsOnly");
        var offset = Rules.Offset(p);
        var rows = w.Messages.Where(m => m.Direction == "Inbound" && (!decisionsOnly || m.NeedsDecision))
            .OrderByDescending(m => m.At).ThenBy(m => m.Id).Skip(offset).Take(26).ToArray();
        return new {
            items = rows.Take(25).Select(m => new { m.Id, m.ThreadId, m.From, m.At, m.Subject, m.Intent, m.NeedsDecision,
                excerpt = m.Body[..Math.Min(360, m.Body.Length)] }),
            quarantined = w.Quarantine.Count,
            nextOffset = rows.Length > 25 ? offset+25 : (int?)null
        };
    }

    private static Letter ResolveDecision(Workspace w, JsonElement p, Access actor)
    {
        Owner(actor);
        var message = Rules.Find(w.Messages, Rules.Required(p, "id"));
        Rules.Version(message, p);
        message.NeedsDecision = false;
        message.Version++;
        return message;
    }

    private MailPolicy SaveMailPolicy(Workspace w, JsonElement p, Access actor)
    {
        Owner(actor);
        var rule = w.MailPolicies.SingleOrDefault() ?? new MailPolicy { Version = 0 };
        Rules.Version(rule, p);
        var previousFooter = rule.Footer;
        rule.Paused = Rules.Flag(p, "paused", rule.Paused);
        if (p.TryGetProperty("dailyLimit", out var limit))
        {
            if (limit.ValueKind != JsonValueKind.Number || !limit.TryGetInt32(out var count) || count is < 1 or > 500)
                throw new DomainError("Daily limit must be between 1 and 500.");
            rule.DailyLimit = count;
        }
        rule.Footer = Rules.Text(p, "footer", 1500, rule.Footer);
        if (rule.Footer.Contains(InventoryGuard.Marker) || InventoryGuard.Redact(rule.Footer) != rule.Footer)
            throw new DomainError("A campaign footer cannot include a game key.");
        rule.ReplyMode = Rules.Text(p, "replyMode", 20, rule.ReplyMode);
        if (rule.ReplyMode is not ("Disabled" or "Draft" or "Exact"))
            throw new DomainError("Choose Disabled, Draft or Exact.");
        if (rule.ReplyMode == "Exact")
        {
            rule.CampaignId = Rules.Required(p,"campaignId");
            Rules.Find(w.Campaigns, rule.CampaignId);
            rule.ExactQuestion = Rules.Required(p, "exactQuestion", 300);
            rule.ExactAnswer = Rules.Required(p, "exactAnswer", 3000);
            if (rule.ExactAnswer.Contains("{{") || rule.ExactAnswer.Contains(InventoryGuard.Marker) ||
                InventoryGuard.Redact(rule.ExactAnswer) != rule.ExactAnswer || rule.ExactAnswer.Contains("[DEMO DRAFT"))
                throw new DomainError("Automatic answers must be final, plain text.");
            rule.Transport = mail.Identity;
            rule.ProductDigest = ProductStamp(w, new Draft { CampaignId = rule.CampaignId });
            if (rule.ProductDigest is "" or "unapproved") throw new DomainError("Link an approved product first.");
        }
        rule.Version++;
        if (w.MailPolicies.Count == 0) w.MailPolicies.Add(rule);
        foreach (var draft in w.Drafts.Where(x => x.State is "Approved" or "Queued"))
            if ((rule.Footer != previousFooter && FirstTouch(w, draft)) || draft.ApprovedBy == "exact-reply") Rules.Invalidate(w, draft);
        return rule;
    }

    // No model output is ever auto-submitted. A rule answers a single, literal FAQ in an
    // established thread once. A policy change requires a new explicit owner action.
    internal bool HandleReplyPolicy(Workspace w, ReplyJob job, Conversation thread)
    {
        var rule = w.MailPolicies.SingleOrDefault();
        if (rule == null || rule.ReplyMode == "Draft") return false;
        if (rule.ReplyMode == "Disabled")
        {
            job.State = "Skipped";
            job.Detail = "Automatic drafting is disabled.";
            return true;
        }
        var last = w.Messages.LastOrDefault(m => m.ThreadId == thread.Id);
        if (last is not { Direction: "Inbound", Intent: "Question", Automatic: false, NeedsDecision: false } ||
            last.Body.Trim() != rule.ExactQuestion || thread.CampaignId != rule.CampaignId ||
            rule.Transport != mail.Identity || rule.Paused || last.Simulated && mail.LiveSending ||
            last.AttachmentTypes.Length != 0 || w.Drafts.Any(x=>x.ThreadId==thread.Id &&
                (x.ApprovedBy=="exact-reply" || x.State is "Draft" or "Approved" or "Queued" or "Sending")) ||
            !w.Messages.Any(m=>m.ThreadId==thread.Id && m.Direction=="Outbound" && m.MessageId==last.InReplyTo))
            return false;
        var c = Rules.Find(w.Contacts, thread.ContactId);
        if (c.Email != last.From || InboxRouting.PendingFor(w, c.Email) || !Rules.Eligible(c) || c.AddressStatus != "Verified" ||
            c.SubmissionRestrictions.Length > 0 || last.Subject.Length > 295) return false;
        var draft = new Draft { ContactId = c.Id, ThreadId = thread.Id, CampaignId = thread.CampaignId,
            Subject = "Re: " + last.Subject, To = c.Email, Body = rule.ExactAnswer, Origin = "Owner FAQ",
            ContextVersion = thread.Version };
        if (ProductStamp(w, draft) != rule.ProductDigest) return false;
        w.Drafts.Add(draft);
        draft.ApprovedBy = "exact-reply";
        draft.ApprovedAt = DateTimeOffset.UtcNow;
        draft.ApprovedHash = Fingerprint(w,draft);
        draft.State = "Queued";
        w.Deliveries.Add(new Delivery { DraftId=draft.Id, DraftVersion=draft.Version, ApprovedHash=draft.ApprovedHash,
            DueAt = DateTimeOffset.UtcNow });
        job.State = "Done";
        job.Detail = "Matched owner FAQ rule v" + rule.Version;
        Rules.Audit(w,"exact-reply","queue_faq",draft.Id);
        return true;
    }
}
