using System.Globalization;
using System.Text.Json;
using Dispatch.Domain;
using Dispatch.Persistence;

namespace Dispatch.Application;

public sealed partial class DispatchService
{
    private static string[] OutreachReads => ["get_brief", "get_creator_context", "get_product_context", "preview_audience", "preparation_status", "get_performance"];
    private static string[] OutreachWrites => ["upsert_creator_evidence", "prepare_wave", "record_coverage", "assign_product"];

    private static object OutreachRead(Workspace w, string op, JsonElement p) => op switch
    {
        "get_brief" => new {
            w.Name, w.Revision, w.SuggestedName, draftProducts = w.Products.Where(x => !x.Approved).Select(x => new { x.Id, x.Name, x.Version, x.StoreUrl }), contacts = w.Contacts.Count, channels = w.CreatorChannels.Count,
            products = w.Products.Where(x => x.Approved).Take(25).Select(x => new { x.Id, x.Version, x.Name, x.Languages }).ToArray(),
            campaigns = w.Campaigns.Where(c => c.State != "Archived").TakeLast(25).Select(x => new { x.Id, x.Version, x.Name, x.ProductId, x.State, members = x.ContactIds.Length }).ToArray(),
            draftsForReview = w.Drafts.Count(d => d.State == "Draft"), unknownSubmissions = w.Deliveries.Count(d => d.State == "Unknown"),
            pendingEvidence = w.ContactReviewProposals.Count(x => x.Status == "Pending")
        },
        "get_creator_context" => CreatorContext(w, p),
        "get_product_context" => ProductContext(w, p),
        "preview_audience" => PreviewAudience(w, p),
        "preparation_status" => PreparationStatus(w, p),
        "get_performance" => Performance(w, p),
        _ => throw new DomainError("Unknown operation.", 404)
    };

    private static object OutreachWrite(Workspace w, string op, JsonElement p, Access a) => op switch
    {
        "save_product" => SaveProduct(w, p, a),
        "assign_product" => AssignProduct(w, p, a),
        "upsert_creator_evidence" => p.TryGetProperty("items", out _) ? Batch(p, item => SaveEvidence(w, item, a)) : SaveEvidence(w, p, a),
        "prepare_wave" => PrepareWave(w, p),
        "record_coverage" => RecordCoverage(w, p, a),
        "import_attribution" => ImportAttribution(w, p, a),
        _ => throw new DomainError("Unknown operation.", 404)
    };

    private static string WebUrl(string raw)
    {
        if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") ||
            uri.UserInfo.Length > 0 || uri.Host.Length == 0 || raw.Any(char.IsControl))
            throw new DomainError("Use a valid public HTTP(S) URL without credentials.");
        return uri.GetLeftPart(UriPartial.Query);
    }

    private static long WholeNumber(JsonElement p, string key, long fallback = -1, long max = 1_000_000_000_000)
    {
        if (!p.TryGetProperty(key, out var item) && fallback >= 0) return fallback;
        if (item.ValueKind != JsonValueKind.Number || !item.TryGetInt64(out var value) || value < 0 || value > max)
            throw new DomainError($"Provide a whole number between 0 and {max} for {key}.");
        return value;
    }

    private static Product? CampaignProduct(Workspace w, string? campaignId)
    {
        var productId = w.Campaigns.FirstOrDefault(x => x.Id == campaignId)?.ProductId;
        return w.Products.FirstOrDefault(x => x.Id == productId && x.Approved);
    }

    internal static string ProductStamp(Workspace w, Draft d)
    {
        var id = w.Campaigns.FirstOrDefault(x => x.Id == d.CampaignId)?.ProductId;
        if (id is null) return "";
        var product = CampaignProduct(w, d.CampaignId);
        return product is null ? "unapproved" : Rules.Hash($"{id}/{product.Version}");
    }

    private static object CreatorContext(Workspace w, JsonElement p)
    {
        var c = Rules.Find(w.Contacts, Rules.Required(p, "contactId"));
        var ids = w.Threads.Where(t => t.ContactId == c.Id).Select(t => t.Id).ToHashSet();
        var channels = w.CreatorChannels.Where(x => x.ContactId == c.Id).ToArray();
        var samples = w.ContentSamples.Where(s => channels.Any(x => x.Id == s.ChannelId)).OrderByDescending(s => s.PublishedAt).ToArray();
        var messages = w.Messages.Where(x => ids.Contains(x.ThreadId) && !x.Simulated && !x.Automatic).ToArray();
        var offset = Rules.Offset(p);
        return new {
            c.Id, c.Version, c.Name, c.Language, c.RelationshipNotes, c.Summary, c.Suppressed, c.SubmissionPreference,
            c.SubmissionRestrictions, c.OutreachAuthorization,
            c.Email, routes = w.ContactRoutes.Where(r => r.ContactId == c.Id).ToArray(),
            channels = channels.Take(20).ToArray(),
            samples = samples.Skip(offset).Take(10).ToArray(),
            nextOffset = (long)offset + 10 < samples.Length ? (int?)(offset + 10) : null,
            lastInbound = messages.Where(x => x.Direction == "Inbound").Max(x => (DateTimeOffset?)x.At),
            lastOutbound = messages.Where(x => x.Direction == "Outbound").Max(x => (DateTimeOffset?)x.At),
            coverage = w.Coverage.Where(x => x.ContactId == c.Id && x.Verified).OrderByDescending(x => x.UpdatedAt).Take(5).ToArray()
        };
    }

    private static object ProductContext(Workspace w, JsonElement p)
    {
        var id = Rules.Text(p, "productId");
        var campaignId = Rules.Text(p, "campaignId");
        var product = campaignId.Length == 0 ? Rules.Find(w.Products, id) : CampaignProduct(w, campaignId);
        if (product is not { Approved: true } || (id.Length > 0 && id != product.Id))
            throw new DomainError("No approved product matches this selection.", 404);
        if (campaignId.Length == 0) return new { product };
        var campaign = Rules.Find(w.Campaigns, campaignId);
        var builder = new UriBuilder(product.StoreUrl);
        var query = builder.Query.TrimStart('?');
        var prefix = query.Length == 0 ? "" : query + "&";
        builder.Query = prefix + "utm_source=creator&utm_medium=email&utm_campaign=" + campaign.TrackingId;
        return new { product, campaign.Version, campaign.Instructions, trackingUrl = builder.Uri.AbsoluteUri };
    }

    private static void InvalidateProductDrafts(Workspace w, Campaign campaign)
    {
        foreach (var d in w.Drafts.Where(d => d.CampaignId == campaign.Id))
        {
            if (d.State == "Sending") throw new DomainError("Wait for active submissions before changing product facts.", 409);
            if (Rules.Protected(d) || d.State == "Cancelled") continue;
            Rules.Invalidate(w, d);
            d.Version++;
        }
        campaign.Version++;
    }

    private static Product SaveProduct(Workspace w, JsonElement p, Access a, bool draftOnly = false)
    {
        if (!draftOnly) Owner(a);
        else if (Rules.Flag(p, "approved") || Rules.Text(p, "id").Length > 0)
            throw new DomainError("Agents may only create unapproved products.",403);
        var id = Rules.Text(p, "id");
        var product = id.Length == 0 ? new Product() : Rules.Find(w.Products, id);
        if (id.Length > 0) Rules.Version(product, p);
        var before = JsonSerializer.Serialize(product, DispatchStore.Json);
        product.Name = Rules.Required(p, "name", 160);
        product.StoreUrl = WebUrl(Rules.Required(p, "storeUrl", 2000));
        if (draftOnly && w.Products.Any(x => x.StoreUrl == product.StoreUrl))
            throw new DomainError("A product already exists for that URL. Refresh get_brief.",409);
        product.Languages = Rules.Strings(p, "languages", 100, 64);
        product.Facts = Rules.Text(p, "facts", 12000);
        product.Assets = Rules.Strings(p, "assets", 30, 2000).Select(WebUrl).ToArray();
        product.Approved = Rules.Flag(p, "approved");
        if (product.Approved && product.Facts.Length == 0) throw new DomainError("Approve only a product with public facts.");
        if (id.Length == 0) w.Products.Add(product);
        else
        {
            if (before == JsonSerializer.Serialize(product, DispatchStore.Json)) return product;
            product.Version++;
            foreach (var campaign in w.Campaigns.Where(x => x.ProductId == product.Id)) InvalidateProductDrafts(w, campaign);
        }
        w.ProductRevisions.Add(new() { ProductId = product.Id, Number = product.Version,
            Snapshot = JsonSerializer.Serialize(product, DispatchStore.Json), Actor = a.Actor });
        return product;
    }

    private static Campaign AssignProduct(Workspace w, JsonElement p, Access a)
    {
        var campaign = Rules.Find(w.Campaigns, Rules.Required(p, "campaignId"));
        Rules.Version(campaign, p);
        var id = NullableId(p, "productId");
        if (campaign.ProductId == id) return campaign;
        if (campaign.ProductId is not null) Owner(a);
        if (w.Drafts.Any(x => x.CampaignId == campaign.Id && x.ReservationId != null))
            throw new DomainError("Release reserved keys before changing the campaign product.", 409);
        EditableMembership(w, campaign);
        if (id is not null && !Rules.Find(w.Products, id).Approved)
            throw new DomainError("Only approved public facts can be assigned.");
        InvalidateProductDrafts(w, campaign);
        campaign.ProductId = id;
        return campaign;
    }

    private static object SaveEvidence(Workspace w, JsonElement p, Access a)
    {
        var c = Rules.Find(w.Contacts, Rules.Required(p, "contactId"));
        var url = WebUrl(Rules.Required(p, "url", 2000));
        var channel = w.CreatorChannels.FirstOrDefault(x => x.Url == url);
        var platform = Rules.Required(p, "platform", 80);
        var language = Rules.Text(p, "language", 50, c.Language);
        if (channel is null)
        {
            channel = new() { ContactId = c.Id, Platform = platform, Url = url, Language = language };
            w.CreatorChannels.Add(channel);
        }
        else if (channel.ContactId != c.Id || channel.Platform != platform || channel.Language != language)
            throw new DomainError("Channel already recorded with a different contact, platform or language. Review the match.", 409);
        var created = 0;
        var observed = 0;
        if (p.TryGetProperty("samples", out var samples))
        {
            if (samples.ValueKind != JsonValueKind.Array || samples.GetArrayLength() > 50) throw new DomainError("Provide up to 50 samples per channel.");
            foreach (var sample in samples.EnumerateArray())
            {
                var source = WebUrl(Rules.Required(sample, "url", 2000));
                var title = Rules.Required(sample, "title", 300);
                var views = WholeNumber(sample, "views");
                if (!sample.TryGetProperty("publishedAt", out var date) || date.ValueKind != JsonValueKind.String ||
                    !date.TryGetDateTimeOffset(out var at)) throw new DomainError("Use an ISO date for publishedAt.");
                var video = w.ContentSamples.FirstOrDefault(x => x.ChannelId == channel.Id && x.Url == source);
                if (video is null)
                {
                    video = new() { ChannelId = channel.Id, Url = source, Title = title, PublishedAt = at.ToUniversalTime() };
                    w.ContentSamples.Add(video);
                    created++;
                }
                else
                {
                    if (video.Title == title && video.Views == views && video.PublishedAt == at) continue;
                    video.Title = title;
                    video.PublishedAt = at.ToUniversalTime();
                    video.Version++;
                }
                video.Views = views;
                w.Observations.Add(new() { ContentId = video.Id, Views = views, Source = video.Url, Actor = a.Actor });
                observed++;
            }
        }
        return new { channel.Id, channel.ContactId, created, observed };
    }

    private static List<string> OutreachHolds(Workspace w, Campaign campaign, Contact c)
    {
        var reasons = ContactBlockers(c).ToList();
        if (c.SubmissionRestrictions.Length > 0) reasons.Add("check_restrictions");
        if (InboxRouting.PendingFor(w, c.Email)) reasons.Add("needs_routing");
        if (w.Drafts.Any(x => x.CampaignId == campaign.Id && x.ContactId == c.Id)) reasons.Add("already_prepared");
        if (w.Drafts.Any(x => x.To == c.Email && x.CampaignId != campaign.Id && x.State is "Approved" or "Sending" or "Queued" or "Unknown" or "Sent" or "Captured"))
            reasons.Add("other_campaign_activity");
        if (w.Messages.Any(x => x.From == c.Email || x.To == c.Email)) reasons.Add("existing_correspondence");
        return reasons;
    }

    private static bool CanPrepare(List<string> holds) => holds.All(x => x == "owner_review_required");

    private static object PreviewAudience(Workspace w, JsonElement p)
    {
        var campaign = Rules.Find(w.Campaigns, Rules.Required(p, "campaignId"));
        var minimumViews = WholeNumber(p, "minimumViews", 0);
        var activeDays = (int)WholeNumber(p, "activeDays", 0, 3650);
        var languages = Rules.Strings(p, "languages", 100);
        var terms = Rules.Strings(p, "comparables");
        var offset = Rules.Offset(p);
        var limit = Math.Max(1, (int)WholeNumber(p, "limit", 25, 100));
        var samples = (from channel in w.CreatorChannels
                       join content in w.ContentSamples on channel.Id equals content.ChannelId
                       where (activeDays == 0 || content.PublishedAt >= DateTimeOffset.UtcNow.AddDays(-activeDays)) &&
                           (terms.Length == 0 || terms.Any(term => content.Title.Contains(term, StringComparison.OrdinalIgnoreCase)))
                       select (channel.ContactId, content)).ToLookup(x => x.ContactId, x => x.content);
        var page = campaign.ContactIds.Skip(offset).Take(limit).Select(id => {
            var c = Rules.Find(w.Contacts, id);
            var holds = OutreachHolds(w, campaign, c);
            var recent = samples[id].OrderByDescending(x => x.PublishedAt).Take(20).ToArray();
            var views = recent.Select(x => x.Views).Order().ToArray();
            double? median = views.Length == 0 ? null : (views[views.Length / 2] + views[(views.Length - 1) / 2]) / 2.0;
            if (languages.Length > 0 && !languages.Contains(c.Language, StringComparer.OrdinalIgnoreCase)) holds.Add("language_mismatch");
            if (median is null && (terms.Length > 0 || activeDays > 0 || minimumViews > 0)) holds.Add("missing_matching_content");
            if (median < minimumViews) holds.Add("below_minimum_views");
            return new { contactId = c.Id, c.Name, c.Language, c.AddressStatus, c.SubmissionPreference,
                medianViews = median, evidence = recent.Take(3).ToArray(), holds, canPrepare = CanPrepare(holds) };
        }).ToArray();
        return new { campaign.Version, total = campaign.ContactIds.Length, items = page,
            nextOffset = (long)offset + limit < campaign.ContactIds.Length ? (int?)(offset + limit) : null };
    }

    private static object PreparationStatus(Workspace w, JsonElement p)
    {
        var campaign = Rules.Find(w.Campaigns, Rules.Required(p, "campaignId"));
        var offset = Rules.Offset(p);
        var runs = w.PreparationRuns.Where(x => x.CampaignId == campaign.Id).OrderByDescending(x => x.CreatedAt).ToArray();
        var prepared = w.Drafts.Where(x => x.CampaignId == campaign.Id).Select(x => x.ContactId).Distinct().Count();
        return new { campaign.Version, prepared, remaining = campaign.ContactIds.Length - prepared, totalRuns = runs.Length,
            runs = runs.Skip(offset).Take(20).ToArray(), nextOffset = (long)offset + 20 < runs.Length ? (int?)(offset + 20) : null };
    }

    private static PreparationRun PrepareWave(Workspace w, JsonElement p)
    {
        var requestId = Rules.Required(p, "requestId", 120);
        var digest = Rules.Hash(p.GetRawText());
        var prior = w.PreparationRuns.FirstOrDefault(r => r.RequestId == requestId);
        if (prior is not null)
        {
            if (prior.PayloadHash != digest) throw new DomainError("Request ID already used for another payload.", 409);
            return prior;
        }
        var campaign = Rules.Find(w.Campaigns, Rules.Required(p, "campaignId"));
        Rules.Version(campaign, p);
        EditableMembership(w, campaign);
        var product = CampaignProduct(w, campaign.Id) ?? throw new DomainError("Link an approved product to this campaign before preparing a wave.");
        var budget = (int)WholeNumber(p, "budget", 50, 200);
        if (!p.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array || items.GetArrayLength() < 1 || items.GetArrayLength() > budget)
            throw new DomainError("Provide at least one recipient and stay within the wave budget.");
        var held = new List<string>();
        var created = new List<string>();
        var seen = new HashSet<string>();
        foreach (var item in items.EnumerateArray())
        {
            var c = Rules.Find(w.Contacts, Rules.Required(item, "contactId"));
            if (!seen.Add(c.Id) || !campaign.ContactIds.Contains(c.Id)) throw new DomainError("Choose distinct members of the selected campaign.");
            var holds = OutreachHolds(w, campaign, c);
            if (!CanPrepare(holds))
            {
                held.Add($"{c.Id}: {string.Join(", ", holds)}");
                continue;
            }
            var contentId = NullableId(item, "contentId");
            if (contentId is not null)
            {
                var sample = Rules.Find(w.ContentSamples, contentId);
                if (Rules.Find(w.CreatorChannels, sample.ChannelId).ContactId != c.Id)
                    throw new DomainError("The cited sample belongs to another contact.");
            }
            var subject = Rules.Header(Rules.Required(item, "subject", 300));
            var thread = new Conversation { CampaignId = campaign.Id, ContactId = c.Id, Subject = subject };
            var draft = new Draft { CampaignId = campaign.Id, ContactId = c.Id, ThreadId = thread.Id, ContextVersion = thread.Version,
                To = c.Email, Subject = subject, Body = Rules.Required(item, "body", 30000), Origin = "Creator outreach",
                ProductId = product.Id, ProductVersion = product.Version, ContentId = contentId,
                Summary = Rules.Text(item, "summary", 1500), Locale = c.Language, NotBefore = Schedule(item, null),
                InputHash = Rules.Hash($"{campaign.Id}/{c.Id}/{c.Version}/{product.Id}/{product.Version}/{item.GetRawText()}") };
            w.Threads.Add(thread);
            w.Drafts.Add(draft);
            created.Add(draft.Id);
        }
        if (created.Count > 0) { campaign.State = "Prepared"; campaign.Version++; }
        var run = new PreparationRun {
            CampaignId = campaign.Id, RequestId = requestId, PayloadHash = digest, Objective = campaign.Name, Cursor = Rules.Text(p, "cursor"),
            Created = created.Count, Held = held.Count, DraftIds = [.. created], Exclusions = [.. held], Budget = budget
        };
        w.PreparationRuns.Add(run);
        return run;
    }

    private static CoverageRecord RecordCoverage(Workspace w, JsonElement p, Access a)
    {
        var campaign = Rules.Find(w.Campaigns, Rules.Required(p, "campaignId"));
        var c = Rules.Find(w.Contacts, Rules.Required(p, "contactId"));
        if (!campaign.ContactIds.Contains(c.Id)) throw new DomainError("This contact is outside the campaign.");
        var url = WebUrl(Rules.Required(p, "url", 2000));
        var title = Rules.Required(p, "title", 300);
        var views = WholeNumber(p, "views");
        var row = w.Coverage.FirstOrDefault(x => x.Url == url);
        if (row is null)
        {
            row = new() { Url = url, CampaignId = campaign.Id, ContactId = c.Id };
            w.Coverage.Add(row);
        }
        else
        {
            if (row.CampaignId != campaign.Id || row.ContactId != c.Id) throw new DomainError("Coverage already attributed to another recipient.", 409);
            if (row.Views == views && row.Title == title && (row.Verified || !a.Owner)) return row;
            if (row.Verified) Owner(a);
            Rules.Version(row, p);
            row.Version++;
        }
        row.Title = title;
        row.Views = views;
        row.Verified = a.Owner;
        row.UpdatedAt = DateTimeOffset.UtcNow;
        return row;
    }

    private static AttributionImport ImportAttribution(Workspace w, JsonElement p, Access a)
    {
        Owner(a);
        var campaign = Rules.Find(w.Campaigns, Rules.Required(p, "campaignId"));
        var day = Rules.Required(p, "day", 10);
        if (!DateOnly.TryParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            throw new DomainError("Provide day as yyyy-MM-dd.");
        var count = (int)WholeNumber(p, "wishlists", max: int.MaxValue);
        var row = w.AttributionImports.FirstOrDefault(x => x.CampaignId == campaign.Id && x.Day == day);
        if (row is null)
        {
            row = new() { CampaignId = campaign.Id, Day = day };
            w.AttributionImports.Add(row);
        }
        else
        {
            if (row.Wishlists == count) return row;
            Rules.Version(row, p);
            row.Version++;
        }
        row.Wishlists = count;
        return row;
    }

    private static object Performance(Workspace w, JsonElement p)
    {
        var id = Rules.Text(p, "campaignId");
        var campaigns = id.Length == 0 ? w.Campaigns : [Rules.Find(w.Campaigns, id)];
        var ids = campaigns.Select(x => x.Id).ToHashSet();
        var contacts = campaigns.SelectMany(x => x.ContactIds).ToHashSet();
        var submitted = (from d in w.Drafts join s in w.Deliveries on d.Id equals s.DraftId
                         where d.CampaignId is not null && ids.Contains(d.CampaignId) && s.State == "Submitted"
                         select d.ContactId).ToHashSet();
        var replied = (from t in w.Threads join m in w.Messages on t.Id equals m.ThreadId
                       where t.CampaignId is not null && ids.Contains(t.CampaignId) && !m.Automatic &&
                             !m.Simulated && m.Direction == "Inbound"
                       select t.ContactId).ToHashSet();
        var coverage = w.Coverage.Where(x => x.Verified && ids.Contains(x.CampaignId)).ToArray();
        var totals = w.AttributionImports.Where(x => ids.Contains(x.CampaignId)).ToArray();
        var byLanguage = w.Contacts.Where(c => contacts.Contains(c.Id)).GroupBy(c => c.Language).Select(group => {
            var members = group.Select(c => c.Id).ToHashSet();
            var videos = coverage.Where(x => members.Contains(x.ContactId)).ToArray();
            return new { language = group.Key, recipients = members.Count, submitted = members.Count(submitted.Contains),
                replies = members.Count(replied.Contains), coverage = videos.Length, views = videos.Sum(x => x.Views) };
        }).ToArray();
        return new {
            recipients = contacts.Count, submitted = submitted.Count, replies = replied.Count, coverage = coverage.Length,
            views = coverage.Sum(x => x.Views), wishlists = totals.Length == 0 ? (long?)null : totals.Sum(x => (long)x.Wishlists), byLanguage
        };
    }
}
