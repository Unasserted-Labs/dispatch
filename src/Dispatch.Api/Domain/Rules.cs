using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Dispatch.Domain;

public static class Rules
{
    public static string Text(JsonElement input, string name, int max = 500, string fallback = "")
    {
        if (input.ValueKind != JsonValueKind.Object) throw new DomainError("Input must be a JSON object.");
        if (!input.TryGetProperty(name, out var v) || v.ValueKind == JsonValueKind.Null) return fallback;
        if (v.ValueKind != JsonValueKind.String) throw new DomainError($"{name} must be text.");
        var text = v.GetString()!.Trim();
        if (text.Length > max) throw new DomainError($"{name} exceeds {max} characters.");
        return text;
    }
    public static string Required(JsonElement input, string name, int max = 500)
    {
        var value = Text(input, name, max); return value.Length > 0 ? value : throw new DomainError($"{name} is required.");
    }
    public static string Header(string text)
    {
        if (text.Any(char.IsControl)) throw new DomainError("Email headers cannot contain control characters.");
        return text;
    }
    public static string Email(string value)
    {
        Header(value);
        if (value.Length > 254 || !MailAddress.TryCreate(value, out var address) || address.Address != value || !value.Contains('@')) throw new DomainError("A single valid email address is required.");
        return value.ToLowerInvariant();
    }
    public static string[] Strings(JsonElement input, string name, int maxItems = 30, int maxLength = 160)
    {
        if (!input.TryGetProperty(name, out var v)) return [];
        if (v.ValueKind != JsonValueKind.Array || v.GetArrayLength() > maxItems) throw new DomainError($"{name} must be an array of at most {maxItems} items.");
        return v.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? x.GetString()!.Trim() : throw new DomainError($"{name} must contain strings."))
            .Select(x => x.Length <= maxLength ? x : throw new DomainError($"An item in {name} is too long.")).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }
    public static bool Flag(JsonElement input, string name, bool fallback = false)
    {
        if (input.ValueKind != JsonValueKind.Object) throw new DomainError("Input must be a JSON object.");
        if (!input.TryGetProperty(name, out var v)) return fallback;
        return v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : throw new DomainError($"{name} must be true or false.");
    }
    public static int Offset(JsonElement input)
    {
        if (!input.TryGetProperty("offset", out var v)) return 0;
        return v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var offset) && offset >= 0 ? offset : throw new DomainError("Offset must be a nonnegative integer.");
    }
    public static void Version(Record value, JsonElement input)
    {
        if (!input.TryGetProperty("version", out var v) || v.ValueKind != JsonValueKind.Number || !v.TryGetInt32(out var expected) || expected != value.Version) throw new DomainError("This item changed. Refresh and review its latest version.", 409);
    }
    public static T Find<T>(IEnumerable<T> values, string id) where T : Record => values.SingleOrDefault(x => x.Id == id) ?? throw new DomainError("Item not found in this workspace.", 404);
    public static bool Eligible(Contact c) => !c.Suppressed && c.OutreachAuthorization == "Approved" && c.AddressStatus != "Invalid" &&
        c.SubmissionPreference != "NoPitches" && (c.SubmissionPreference != "OptInOnly" || c.ContactBasis == "OptedIn");
    public static bool LegacyEligible(Contact c) => !c.Suppressed && c.ContactBasis is "Invited" or "OptedIn" or "ExistingRelationship";
    public static bool Matches(Contact c, ContactGroup g) =>
        (g.ContactIds.Length == 0 || g.ContactIds.Contains(c.Id)) &&
        (g.Region.Length == 0 || g.Region.Equals(c.Region, StringComparison.OrdinalIgnoreCase)) &&
        (g.Language.Length == 0 || g.Language.Equals(c.Language, StringComparison.OrdinalIgnoreCase)) &&
        g.Tags.All(t => c.Tags.Contains(t, StringComparer.OrdinalIgnoreCase)) &&
        g.Genres.All(t => c.Genres.Contains(t, StringComparer.OrdinalIgnoreCase));
    public static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    public static string ApprovalHash(Draft d, Contact c, Conversation t, string transportIdentity) => Hash(JsonSerializer.Serialize(new { hashVersion = 2, d.Id, d.Version, d.To, d.Subject, d.Body, d.NotBefore, d.ContextVersion, recipient = c.Email, policyVersion = c.PolicyVersion, threadVersion = t.Version, transportIdentity }));
    public static string LegacyApprovalHash(Draft d, Contact c, Conversation t, string transportIdentity) => Hash(JsonSerializer.Serialize(new { d.Id, d.Version, d.To, d.Subject, d.Body, d.NotBefore, d.ContextVersion, contactVersion = c.Version, threadVersion = t.Version, transportIdentity }));
    public static string PolicyFingerprint(Contact c) => Hash(JsonSerializer.Serialize(new { c.Name, c.Email, c.ContactBasis, c.Suppressed, c.AddressStatus, c.SubmissionPreference, c.SubmissionRestrictions, c.OutreachAuthorization, c.ReviewNote, c.ReviewEvidence }));
    public static bool Protected(Draft d) => d.State is "Sent" or "Captured" or "Sending" or "Unknown";
    public static bool MembershipLocked(Workspace w, Campaign campaign) => campaign.ReleasedAt is not null || campaign.State == "Released" ||
        w.Drafts.Any(d => d.CampaignId == campaign.Id && (d.State == "Queued" || Protected(d))) ||
        w.Deliveries.Any(delivery => delivery.State is not "Cancelled" && w.Drafts.Any(d => d.Id == delivery.DraftId && d.CampaignId == campaign.Id));
    public static void Invalidate(Workspace w, Draft d)
    {
        foreach (var delivery in w.Deliveries.Where(x => x.DraftId == d.Id && x.State == "Queued")) { delivery.State = "Cancelled"; delivery.Detail = "Approval or context changed."; }
        if (d.State is "Sent" or "Captured" or "Sending" or "Unknown" or "Cancelled") return;
        d.State = "Draft"; d.ApprovedHash = null; d.ApprovedAt = null; d.ApprovedBy = null;
    }
    public static void Audit(Workspace w, string actor, string action, string id) => w.Audit.Add(new(DateTimeOffset.UtcNow, actor, action, id));
    public static string Expand(string template, Contact contact)
    {
        var result = template.Replace("{{name}}", contact.Name).Replace("{{language}}", contact.Language).Replace("{{region}}", contact.Region);
        if (result.Contains("{{") || result.Contains("}}")) throw new DomainError("Unknown template variable. Supported: {{name}}, {{language}}, {{region}}.");
        return result;
    }
}
