using System.Text.Json;
using Dispatch.Domain;

namespace Dispatch.Application;

public sealed partial class DispatchService
{
    internal string Fingerprint(Workspace w, Draft draft)
    {
        var contact = Rules.Find(w.Contacts, draft.ContactId);
        var thread = Rules.Find(w.Threads, draft.ThreadId);
        var identity = JsonSerializer.Serialize(new {
            mail.Identity, product = ProductStamp(w, draft),
            policy = FirstTouch(w, draft) ? w.MailPolicies.SingleOrDefault()?.Footer ?? "" : "", draft.CampaignId
        });
        return Rules.ApprovalHash(draft, contact, thread, identity);
    }

    // Ordinary correspondence is not a first-touch campaign. Replies have their own approval.
    private static bool FirstTouch(Workspace w, Draft d) => d.CampaignId != null &&
        !w.Messages.Any(m => m.ThreadId == d.ThreadId);

    private string? Hold(Workspace w, Draft d)
    {
        var c = Rules.Find(w.Contacts, d.ContactId);
        if (c.EvidenceHold) return "Resolve conflicting evidence";
        if (c.Suppressed || c.SubmissionPreference == "NoPitches" || c.AddressStatus == "Invalid") return "Blocked by recipient policy";
        if (d.To != c.Email || d.ContextVersion != Rules.Find(w.Threads, d.ThreadId).Version) return "Conversation changed";
        if (!Rules.Eligible(c)) return "Contact decision required";
        if (c.AddressStatus != "Verified" || c.SubmissionRestrictions.Length != 0 ||
            c.SubmissionPreference != "OpenToPitches" && c.ContactBasis != "OptedIn" ||
            !c.ReviewEvidence.Any(e => e.Url.Length > 0)) return "Check invitation and address evidence";
        if (ProductStamp(w, d) == "unapproved") return "Product approval required";
        if (InboxRouting.PendingFor(w, c.Email)) return "Unresolved mailbox activity";
        if (!FirstTouch(w, d) || w.Messages.Any(m => string.Equals(m.To, c.Email, StringComparison.OrdinalIgnoreCase)
            || string.Equals(m.From, c.Email, StringComparison.OrdinalIgnoreCase))) return "Previous correspondence";
        if (w.Drafts.Any(x => x.Id != d.Id && x.To == c.Email && x.State != "Cancelled" &&
            (x.CampaignId == d.CampaignId || x.State is "Approved" or "Queued" or "Sending" or "Unknown" or "Sent" or "Captured")))
            return "Duplicate or pending outreach";
        if (d.ReservationId != null || d.Body.Contains("[reserved Steam key]")) return "Review key separately";
        if (string.IsNullOrWhiteSpace(d.Subject) || string.IsNullOrWhiteSpace(d.Body)
            || new[] { "{{", "}}", "[STEAM KEY]", "[DEMO DRAFT" }.Any(v =>
            d.Body.Contains(v, StringComparison.OrdinalIgnoreCase) || d.Subject.Contains(v, StringComparison.OrdinalIgnoreCase))) return "Incomplete draft";
        if (mail.LiveSending && w.MailPolicies.SingleOrDefault()?.Footer is not { Length: > 0 }) return "Configure a campaign footer";
        return null;
    }

    private void ValidateRelease(Workspace w, Draft d)
    {
        if (ProductStamp(w, d) == "unapproved") throw new DomainError("Approve the linked product first.", 409);
        if (!mail.LiveSending) return;
        if (w.Messages.Any(x => x.ThreadId == d.ThreadId && x.Simulated))
            throw new DomainError("Simulated threads cannot be sent through SMTP.");
        if (FirstTouch(w, d) && Hold(w, d) is { } reason) throw new DomainError(reason, 409);
    }

    internal bool StillEligible(Workspace w, Draft d)
    {
        try { ValidateRelease(w, d); return true; }
        catch (DomainError) { return false; }
    }

    internal static string RenderBody(Workspace w, Draft draft)
    {
        var footer = w.MailPolicies.SingleOrDefault()?.Footer;
        return FirstTouch(w, draft) && !string.IsNullOrWhiteSpace(footer)
            ? draft.Body + "\n\n" + footer : draft.Body;
    }

    private sealed record Selection(string Id, int Version);
    private sealed record PreviewRow(string Id, int Version, string Name, string To, string Subject,
        string Body, string Language, DateTimeOffset? NotBefore, string? Reason, string Hash, ReviewEvidence[] Evidence,
        string Summary, string? Source, bool ProductChanged);

    private PreviewRow[] Rows(Workspace w, Campaign campaign)
    {
        var product = CampaignProduct(w, campaign.Id);
        return w.Drafts.Where(d => d.CampaignId == campaign.Id && campaign.ContactIds.Contains(d.ContactId)
                && d.State is "Draft" or "Approved").OrderBy(d => d.Id, StringComparer.Ordinal)
            .Select(d => {
                var c = Rules.Find(w.Contacts, d.ContactId);
                return new PreviewRow(d.Id, d.Version, c.Name, d.To, d.Subject, RenderBody(w,d), c.Language,
                    d.NotBefore, Hold(w,d), Fingerprint(w,d), c.ReviewEvidence.ToArray(), d.Summary,
                    d.ContentId == null ? null : w.ContentSamples.FirstOrDefault(s => s.Id == d.ContentId)?.Url,
                    d.ProductId != null && (d.ProductId != product?.Id || d.ProductVersion != product?.Version));
            }).OrderBy(row => row.Reason is not null).ThenBy(row => row.Name, StringComparer.Ordinal).ToArray();
    }

    private string Digest(Workspace w, Campaign campaign, long until, PreviewRow[] rows) =>
        Rules.Hash(JsonSerializer.Serialize(new { w.Id, campaign, until, rows, mail.Identity, w.MailPolicies }));

    private object PreviewRelease(Workspace w, JsonElement input)
    {
        var campaign = Rules.Find(w.Campaigns, Rules.Required(input,"campaignId"));
        var rows = Rows(w, campaign);
        var expires = DateTimeOffset.UtcNow.AddMinutes(15).ToUnixTimeSeconds();
        var product = CampaignProduct(w, campaign.Id);
        return new { rows, campaign.Name, productName = product?.Name, productVersion = product?.Version,
            mail.From, mail.LiveSending, expires, digest = Digest(w, campaign, expires, rows),
            requestId = Guid.NewGuid().ToString("N") };
    }

    // Called only by owner through Store.Update. All eligibility checks run again before commit.
    private ReleaseReceipt Release(Workspace w, JsonElement p, Access a)
    {
        Owner(a);
        var id = Rules.Required(p, "requestId", 80);
        var campaign = Rules.Find(w.Campaigns, Rules.Required(p, "campaignId"));
        var digest = Rules.Required(p, "digest");
        if (!p.TryGetProperty("expires", out var expiry) || expiry.ValueKind != JsonValueKind.Number ||
            !expiry.TryGetInt64(out var expires)) throw new DomainError("Provide the preview expiry.");
        var selected = Batch(p, row => new Selection(Rules.Required(row, "id"),
            row.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int version)
            ? version : throw new DomainError("Provide each draft version.")));
        var requestDigest = Rules.Hash(JsonSerializer.Serialize(new { campaign.Id, digest, expires, selected }));
        var previous = w.ReleaseReceipts.SingleOrDefault(r => r.Id == id);
        if (previous != null) return previous.RequestDigest == requestDigest
            ? previous : throw new DomainError("Request ID already used for a different selection.", 409);
        var rows = Rows(w,campaign);
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (expires <= now || expires > now + 900 || digest != Digest(w, campaign, expires, rows))
            throw new DomainError("Preview expired or changed. Reopen the batch.", 409);
        if (selected.Distinct().Count() != selected.Length || selected.Any(s =>
                !rows.Any(row => row.Id == s.Id && row.Version == s.Version && row.Reason == null)))
            throw new DomainError("Review the selection. A duplicate, held or unavailable message was selected.", 409);
        foreach (var item in p.GetProperty("items").EnumerateArray()) Approve(w, item, a);
        var deliveries = (List<Delivery>)Queue(w, p, a);
        var receipt = new ReleaseReceipt { Id = id, Actor = a.Actor, CampaignId = campaign.Id, RequestDigest = requestDigest,
            DeliveryIds = deliveries.Select(x => x.Id).ToArray() };
        w.ReleaseReceipts.Add(receipt);
        Rules.Audit(w, a.Actor, "release_receipt", receipt.Id);
        return receipt;
    }
}
