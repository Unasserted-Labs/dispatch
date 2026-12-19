using System.Text.Json;
using Dispatch.Domain;
using Dispatch.Persistence;

namespace Dispatch.Application;

public sealed partial class DispatchService
{
    private static string? NullableId(JsonElement input, string name, string? fallback = null)
    {
        if (!input.TryGetProperty(name, out var value)) return fallback;
        if (value.ValueKind == JsonValueKind.Null) return null;
        var id = Rules.Text(input, name, 120); return id.Length == 0 ? null : id;
    }

    private static SavedFilter FilterFields(JsonElement p, SavedFilter f)
    {
        f.Query = Rules.Text(p, "query", 1000, f.Query);
        if (p.TryGetProperty("tagsAll", out _)) f.TagsAll = Rules.Strings(p, "tagsAll");
        if (p.TryGetProperty("tagsAny", out _)) f.TagsAny = Rules.Strings(p, "tagsAny");
        if (p.TryGetProperty("tagsNone", out _)) f.TagsNone = Rules.Strings(p, "tagsNone");
        if (p.TryGetProperty("genres", out _)) f.Genres = Rules.Strings(p, "genres");
        if (p.TryGetProperty("regions", out _)) f.Regions = Rules.Strings(p, "regions");
        if (p.TryGetProperty("languages", out _)) f.Languages = Rules.Strings(p, "languages");
        if (p.TryGetProperty("addressStatuses", out _)) f.AddressStatuses = Rules.Strings(p, "addressStatuses");
        if (p.TryGetProperty("submissionPreferences", out _)) f.SubmissionPreferences = Rules.Strings(p, "submissionPreferences");
        if (p.TryGetProperty("outreachAuthorizations", out _)) f.OutreachAuthorizations = Rules.Strings(p, "outreachAuthorizations");
        if (p.TryGetProperty("contactIds", out _)) f.ContactIds = Rules.Strings(p, "contactIds", 1000, 120);
        if (f.AddressStatuses.Except(AddressStatuses).Any() || f.SubmissionPreferences.Except(SubmissionPreferences).Any() || f.OutreachAuthorizations.Except(OutreachAuthorizations).Any())
            throw new DomainError("The filter contains an unknown review state.");
        if (p.TryGetProperty("suppressed", out var suppressed)) f.Suppressed = suppressed.ValueKind == JsonValueKind.Null ? null : Rules.Flag(p, "suppressed");
        return f;
    }

    private static bool MatchesFilter(Contact c, SavedFilter f)
    {
        bool Has(string[] values, string value) => values.Contains(value, StringComparer.OrdinalIgnoreCase);
        var searchable = string.Join(' ', new[] { c.Name, c.Email, c.Summary, c.RelationshipNotes, c.Region, c.Language }.Concat(c.Tags).Concat(c.Genres));
        return (f.Query.Length == 0 || searchable.Contains(f.Query, StringComparison.OrdinalIgnoreCase)) &&
            f.TagsAll.All(t => Has(c.Tags, t)) && (f.TagsAny.Length == 0 || f.TagsAny.Any(t => Has(c.Tags, t))) && !f.TagsNone.Any(t => Has(c.Tags, t)) &&
            f.Genres.All(g => Has(c.Genres, g)) && (f.Regions.Length == 0 || Has(f.Regions, c.Region)) && (f.Languages.Length == 0 || Has(f.Languages, c.Language)) &&
            (f.AddressStatuses.Length == 0 || Has(f.AddressStatuses, c.AddressStatus)) && (f.SubmissionPreferences.Length == 0 || Has(f.SubmissionPreferences, c.SubmissionPreference)) &&
            (f.OutreachAuthorizations.Length == 0 || Has(f.OutreachAuthorizations, c.OutreachAuthorization)) && (f.Suppressed is null || c.Suppressed == f.Suppressed) &&
            (f.ContactIds.Length == 0 || f.ContactIds.Contains(c.Id));
    }

    private static object SearchContacts(Workspace w, JsonElement p)
    {
        var filterId = Rules.Text(p, "filterId");
        var filter = filterId.Length == 0 ? new SavedFilter() : JsonSerializer.Deserialize<SavedFilter>(JsonSerializer.Serialize(Rules.Find(w.SavedFilters, filterId), DispatchStore.Json), DispatchStore.Json)!;
        FilterFields(p, filter);
        var limit = 100;
        if (p.TryGetProperty("limit", out var take) && (take.ValueKind != JsonValueKind.Number || !take.TryGetInt32(out limit) || limit is < 1 or > 200))
            throw new DomainError("limit must be between 1 and 200.");
        var offset = Rules.Offset(p);
        var matches = w.Contacts.Where(c => MatchesFilter(c, filter)).OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ThenBy(c => c.Id).ToArray();
        return new { items = matches.Skip(offset).Take(limit).ToArray(), total = matches.Length, nextOffset = offset + limit < matches.Length ? (int?)(offset + limit) : null };
    }

    private static SavedFilter SaveFilter(Workspace w, JsonElement p)
    {
        var id = Rules.Text(p, "id"); var f = id.Length == 0 ? new SavedFilter() : Rules.Find(w.SavedFilters, id);
        if (id.Length > 0) Rules.Version(f, p);
        var before = JsonSerializer.Serialize(f, DispatchStore.Json);
        f.Name = Rules.Text(p, "name", 160, f.Name); if (f.Name.Length == 0) throw new DomainError("name is required.");
        FilterFields(p, f);
        foreach (var contactId in f.ContactIds) Rules.Find(w.Contacts, contactId);
        if (id.Length == 0) w.SavedFilters.Add(f); else if (before != JsonSerializer.Serialize(f, DispatchStore.Json)) f.Version++;
        return f;
    }

    private static object DeleteFilter(Workspace w, JsonElement p, Access a)
    {
        Owner(a); var filter = Rules.Find(w.SavedFilters, Rules.Required(p, "id")); Rules.Version(filter, p);
        w.SavedFilters.Remove(filter); return new { deleted = filter.Id };
    }

    private static CampaignFolder SaveFolder(Workspace w, JsonElement p)
    {
        var id = Rules.Text(p, "id"); var folder = id.Length == 0 ? new CampaignFolder() : Rules.Find(w.Folders, id);
        if (id.Length > 0) Rules.Version(folder, p);
        var name = Rules.Text(p, "name", 160, folder.Name); if (name.Length == 0) throw new DomainError("name is required.");
        var parentId = NullableId(p, "parentId", folder.ParentId);
        var next = parentId; var seen = new HashSet<string> { folder.Id };
        while (next is not null)
        {
            if (!seen.Add(next)) throw new DomainError("A folder cannot contain itself or one of its ancestors.");
            next = Rules.Find(w.Folders, next).ParentId;
        }
        var changed = folder.Name != name || folder.ParentId != parentId;
        folder.Name = name; folder.ParentId = parentId;
        if (id.Length == 0) w.Folders.Add(folder); else if (changed) folder.Version++;
        return folder;
    }

    private static object DeleteFolder(Workspace w, JsonElement p, Access a)
    {
        Owner(a); var folder = Rules.Find(w.Folders, Rules.Required(p, "id")); Rules.Version(folder, p);
        foreach (var child in w.Folders.Where(f => f.ParentId == folder.Id)) { child.ParentId = folder.ParentId; child.Version++; }
        foreach (var campaign in w.Campaigns.Where(c => c.FolderId == folder.Id)) { campaign.FolderId = folder.ParentId; campaign.Version++; }
        w.Folders.Remove(folder); return new { deleted = folder.Id, parentId = folder.ParentId };
    }

    private static Campaign MoveCampaign(Workspace w, JsonElement p)
    {
        var campaign = Rules.Find(w.Campaigns, Rules.Required(p, "campaignId")); Rules.Version(campaign, p);
        var folderId = NullableId(p, "folderId"); if (folderId is not null) Rules.Find(w.Folders, folderId);
        if (campaign.FolderId != folderId) { campaign.FolderId = folderId; campaign.Version++; }
        return campaign;
    }
}
