using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Dispatch.Domain;

public sealed partial class Workspace
{
    public List<InventoryBatch> InventoryBatches { get; set; } = [];
    public List<InventoryAsset> InventoryAssets { get; set; } = [];
    [JsonIgnore] public string? InventorySalt { get; set; }
}

public sealed partial class Draft
{
    public string? ReservationId { get; set; }
}

public sealed class InventoryBatch : Record
{
    public string ProductId { get; set; } = "";
    public string Package { get; set; } = "";
    public string Label { get; set; } = "";
    public bool Synthetic { get; set; }
    public DateTimeOffset ImportedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class InventoryAsset : Record
{
    public string BatchId { get; set; } = "";
    [JsonIgnore] public string Ciphertext { get; set; } = "";
    [JsonIgnore] public string Fingerprint { get; set; } = "";
    public string? DraftId { get; set; }
    public string? Recipient { get; set; }
    public DateTimeOffset? ReservedAt { get; set; }
}

public static partial class InventoryGuard
{
    public const string Marker = "[reserved Steam key]";

    [GeneratedRegex(@"(?i)(?<![a-z0-9])[a-z0-9]{5}(?:-[a-z0-9]{5}){2,4}(?![a-z0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex SteamKey();

    public static string Redact(string text) => SteamKey().Replace(text, "[key redacted]");
    public static bool IsKey(string value) => SteamKey().Match(value) is { Success: true } match && match.Length == value.Length;

    public static void Validate(Workspace w, Draft d, bool live)
    {
        var marker = d.Body.IndexOf(Marker, StringComparison.Ordinal);
        if (d.Subject.Contains(Marker) || marker != d.Body.LastIndexOf(Marker, StringComparison.Ordinal)
            || (marker >= 0) != (d.ReservationId != null))
            throw new DomainError("Use Products to reserve exactly one key or remove the key placeholder.", 409);
        if (d.ReservationId is null) return;
        if (live && !w.Messages.Any(m => m.ThreadId == d.ThreadId && m.Direction == "Inbound" &&
            !m.Simulated && !m.Automatic && m.From.Equals(d.To, StringComparison.OrdinalIgnoreCase)))
            throw new DomainError("Reserve live keys for replies to verified creators.", 409);
        var asset = Rules.Find(w.InventoryAssets, d.ReservationId);
        var batch = Rules.Find(w.InventoryBatches, asset.BatchId);
        var campaign = w.Campaigns.SingleOrDefault(c => c.Id == d.CampaignId);
        if (asset.DraftId != d.Id || asset.Recipient != d.To || campaign?.ProductId != batch.ProductId ||
            !campaign.ContactIds.Contains(d.ContactId) || live == batch.Synthetic)
            throw new DomainError("Check reservation, product, recipient and transport before approval.", 409);
    }
}
