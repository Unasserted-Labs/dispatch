namespace Dispatch.Domain;

public sealed partial class Workspace
{
    public List<Product> Products { get; set; } = [];
    public List<ProductRevision> ProductRevisions { get; set; } = [];
    public List<CreatorChannel> CreatorChannels { get; set; } = [];
    public List<ContentSample> ContentSamples { get; set; } = [];
    public List<Observation> Observations { get; set; } = [];
    public List<PreparationRun> PreparationRuns { get; set; } = [];
    public List<CoverageRecord> Coverage { get; set; } = [];
    public List<AttributionImport> AttributionImports { get; set; } = [];
}

public sealed partial class Campaign
{
    public string? ProductId { get; set; }
    public string TrackingId { get; set; } = Guid.NewGuid().ToString("N");
}

public sealed partial class Draft
{
    public string? ProductId { get; set; }
    public int? ProductVersion { get; set; }
    public string? ContentId { get; set; }
    public string Summary { get; set; } = "";
    public string Locale { get; set; } = "";
    public string InputHash { get; set; } = "";
}

public sealed class Product : Record
{
    public string Name { get; set; } = "";
    public string StoreUrl { get; set; } = "";
    public string[] Languages { get; set; } = [];
    public string Facts { get; set; } = "";
    public string[] Assets { get; set; } = [];
    public bool Approved { get; set; }
}

// Immutable rendering of each saved product, including unpublished revisions.
public sealed class ProductRevision : Record
{
    public string ProductId { get; set; } = "";
    public int Number { get; set; }
    public string Snapshot { get; set; } = "";
    public string Actor { get; set; } = "";
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class CreatorChannel : Record
{
    public string ContactId { get; set; } = "";
    public string Platform { get; set; } = "";
    public string Url { get; set; } = "";
    public string Language { get; set; } = "";
}

public sealed class ContentSample : Record
{
    public string ChannelId { get; set; } = "";
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
    public long Views { get; set; }
    public DateTimeOffset PublishedAt { get; set; }
}

public sealed class Observation : Record
{
    public string ContentId { get; set; } = "";
    public long Views { get; set; }
    public string Source { get; set; } = "";
    public string Actor { get; set; } = "";
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class PreparationRun : Record
{
    public string CampaignId { get; set; } = "";
    public string RequestId { get; set; } = "";
    public string PayloadHash { get; set; } = "";
    public string Objective { get; set; } = "";
    public int Created { get; set; }
    public int Held { get; set; }
    public int Budget { get; set; }
    public int ModelCalls { get; set; }
    public string Cursor { get; set; } = "";
    public string[] DraftIds { get; set; } = [];
    public string[] Exclusions { get; set; } = [];
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class CoverageRecord : Record
{
    public string ContactId { get; set; } = "";
    public string CampaignId { get; set; } = "";
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
    public long Views { get; set; }
    public bool Verified { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class AttributionImport : Record
{
    public string CampaignId { get; set; } = "";
    public string Day { get; set; } = "";
    public int Wishlists { get; set; }
}
