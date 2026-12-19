using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Dispatch.Domain;
using Dispatch.Mail;
using Microsoft.AspNetCore.DataProtection;

namespace Dispatch.Application;

public sealed partial class DispatchService
{
    private static object InventorySummary(Workspace w, JsonElement p)
    {
        var product = Rules.Find(w.Products, Rules.Required(p, "productId"));
        var batches = w.InventoryBatches.Where(b => b.ProductId == product.Id).ToArray();
        var assets = w.InventoryAssets.ToLookup(k => k.BatchId);
        var drafts = w.Drafts.ToDictionary(d => d.Id);
        return batches.Select(batch => {
            var rows = assets[batch.Id].ToArray();
            return new {
                batch.Id, batch.Package, batch.Label, batch.Synthetic, total = rows.Length,
                available = rows.Count(x => x.DraftId is null),
                distributed = rows.Count(x => x.DraftId is { } id && drafts[id].State is "Sent" or "Captured"),
                uncertain = rows.Count(x => x.DraftId is { } id && drafts[id].State == "Unknown")
            };
        }).ToArray();
    }

    private object InventoryCommand(Workspace w, string operation, JsonElement p, Access access)
    {
        Owner(access);
        if (operation == "import_inventory") return ImportInventory(w, p);

        var draft = Rules.Find(w.Drafts, Rules.Required(p, "draftId"));
        Rules.Version(draft, p);
        if (Rules.Protected(draft) || draft.State == "Queued" ||
            w.Deliveries.Any(d => d.DraftId == draft.Id && d.State is not ("Cancelled" or "Rejected")))
            throw new DomainError("A key tied to a delivery must stay assigned. Reconcile any uncertain submission manually.", 409);

        if (operation == "release_inventory")
        {
            var reserved = Rules.Find(w.InventoryAssets, draft.ReservationId ?? "");
            if (reserved.DraftId != draft.Id) throw new DomainError("Reservation mismatch.", 409);
            Rules.Invalidate(w, draft);
            draft.ReservationId = null;
            draft.Body = draft.Body.Replace(InventoryGuard.Marker, "").TrimEnd();
            draft.Version++;
            reserved.DraftId = null;
            reserved.Recipient = null;
            reserved.ReservedAt = null;
            reserved.Version++;
            Rules.Audit(w, access.Actor, "key_released", reserved.Id);
            return draft;
        }

        var batch = Rules.Find(w.InventoryBatches, Rules.Required(p, "batchId"));
        var contact = Rules.Find(w.Contacts, draft.ContactId);
        var thread = Rules.Find(w.Threads, draft.ThreadId);
        if (draft.State != "Draft" || !Rules.Eligible(contact) || contact.AddressStatus != "Verified" ||
            draft.To != contact.Email || draft.ContextVersion != thread.Version || draft.ReservationId != null)
            throw new DomainError("Choose a current, unapproved draft for a verified, authorized contact.", 409);
        if (w.InventoryAssets.Any(x => x.Recipient == contact.Email && x.BatchId == batch.Id))
            throw new DomainError("This address already has a key from this batch.", 409);
        var asset = w.InventoryAssets.FirstOrDefault(x => x.BatchId == batch.Id && x.DraftId is null)
            ?? throw new DomainError("No keys remain in this batch.", 409);

        if (!draft.Body.Contains(InventoryGuard.Marker)) draft.Body += "\n\n" + InventoryGuard.Marker;
        if (draft.Body.Length > 30000) throw new DomainError("Shorten the draft before reserving a key.");
        draft.ReservationId = asset.Id;
        draft.Version++;
        asset.DraftId = draft.Id;
        asset.Recipient = draft.To;
        asset.ReservedAt = DateTimeOffset.UtcNow;
        asset.Version++;
        InventoryGuard.Validate(w, draft, mail.LiveSending);
        Rules.Audit(w, access.Actor, "key_reserved", asset.Id);
        return draft;
    }

    private IDataProtector AssetProtector(string workspaceId, InventoryAsset item) =>
        keyProtection.CreateProtector("Dispatch.Inventory.v1", workspaceId, item.BatchId, item.Id);

    private object ImportInventory(Workspace w, JsonElement p)
    {
        var product = Rules.Find(w.Products, Rules.Required(p, "productId"));
        var batch = new InventoryBatch {
            ProductId = product.Id,
            Package = Rules.Header(Rules.Required(p, "package", 90)),
            Label = Rules.Header(Rules.Required(p, "label", 90)),
            Synthetic = Rules.Flag(p, "synthetic")
        };
        if (InventoryGuard.Redact(batch.Label) != batch.Label || InventoryGuard.Redact(batch.Package) != batch.Package)
            throw new DomainError("Never include a key in a batch name or package.");
        if (batch.Synthetic == mail.LiveSending)
            throw new DomainError("Capture uses generated test keys only. Live mode requires an actual key batch.");
        string[] values;
        if (batch.Synthetic)
        {
            if (!p.TryGetProperty("count", out var count) || !count.TryGetInt32(out var n) || n is < 1 or > 500)
                throw new DomainError("Choose 1–500 simulated keys.");
            values = Enumerable.Range(0, n).Select(_ => "SIMULATED-" + Guid.NewGuid().ToString("N")).ToArray();
        }
        else
        {
            if (!p.TryGetProperty("keys", out var keys) || keys.ValueKind != JsonValueKind.Array ||
                keys.GetArrayLength() is < 1 or > 500)
                throw new DomainError("Provide 1–500 Steam keys.");
            values = keys.EnumerateArray().Select(k => k.ValueKind == JsonValueKind.String
                ? k.GetString()!.Trim().ToUpperInvariant() : "").ToArray();
            if (values.Any(k => k.Length > 29 || !InventoryGuard.IsKey(k)))
                throw new DomainError("Expected one Steam key per line, 3–5 groups of five letters or digits.");
        }

        var protector = keyProtection.CreateProtector("Dispatch.InventoryFingerprint.v1", w.Id);
        if (w.InventorySalt is null && w.InventoryAssets.Count != 0)
            throw new DomainError("Restore the inventory protection keys before importing.", 409);
        w.InventorySalt ??= Convert.ToBase64String(protector.Protect(RandomNumberGenerator.GetBytes(32)));
        var secret = protector.Unprotect(Convert.FromBase64String(w.InventorySalt));
        try
        {
            var fingerprints = w.InventoryAssets.Select(x => x.Fingerprint).ToHashSet();
            foreach (var value in values)
            {
                var item = new InventoryAsset {
                    BatchId = batch.Id,
                    Fingerprint = Convert.ToHexString(HMACSHA256.HashData(secret, Encoding.UTF8.GetBytes(value)))
                };
                if (!fingerprints.Add(item.Fingerprint))
                    throw new DomainError("Duplicate key in the input or workspace. No keys imported.", 409);
                item.Ciphertext = AssetProtector(w.Id, item).Protect(value);
                w.InventoryAssets.Add(item);
            }
        }
        finally { CryptographicOperations.ZeroMemory(secret); }
        w.InventoryBatches.Add(batch);
        return new { batch.Id, count = values.Length, batch.Synthetic };
    }

    // Expand only after the claim commits. The draft, letter and delivery ledger retain the opaque marker.
    internal OutboundEnvelope RenderInventory(OutboundEnvelope envelope)
    {
        if (!envelope.Body.Contains(InventoryGuard.Marker)) return envelope;
        var w = store.Read(envelope.WorkspaceId);
        var draft = Rules.Find(w.Drafts, envelope.DraftId);
        var delivery = Rules.Find(w.Deliveries, envelope.DeliveryId);
        var contact = Rules.Find(w.Contacts, draft.ContactId);
        if (draft.State != "Sending" || delivery.State != "Sending" || delivery.DraftId != draft.Id ||
            RenderBody(w, draft) != envelope.Body || draft.To != envelope.To || !Rules.Eligible(contact) ||
            contact.AddressStatus != "Verified" ||
            delivery.ApprovedHash != Fingerprint(w, draft))
            throw new DomainError("Inventory delivery changed. Reconcile before retrying.", 409);
        InventoryGuard.Validate(w, draft, mail.LiveSending);
        var asset = Rules.Find(w.InventoryAssets, draft.ReservationId!);
        var value = AssetProtector(w.Id, asset).Unprotect(asset.Ciphertext);
        if (!mail.LiveSending && !value.StartsWith("SIMULATED-", StringComparison.Ordinal))
            throw new DomainError("Capture cannot contain a live key.");
        return envelope with { Body = envelope.Body.Replace(InventoryGuard.Marker, value) };
    }
}
