namespace Dispatch.Integrations;

public static class ActionExamples
{
    // Discoverable small payloads; never an opaque full-workspace export. IDs below are placeholders.
    public static readonly object All = new {
        list_contacts = new { input = new { offset = 0 }, note = "Returns at most 200 profiles; increase offset by 200 for subsequent pages until empty. contactId optionally selects one. Other list operations accept offset too (100 threads/drafts or 200 groups/campaigns per page). Inspect version before updating." },
        upsert_contacts = new { input = new { items = new[] { new { name = "Example creator", email = "creator@example.invalid", language = "en" } } }, note = "Atomic batch of 1–200 upsert_contact payloads; use smaller batches to stay within the MCP input limit. Any invalid item rolls back the whole batch." },
        create_drafts = new { input = new { items = new[] { new { contactId = "CONTACT_ID", subject = "Invitation", body = "A proposed invitation for review." } } }, note = "Atomic batch of 1–200 save_draft payloads. Always prepares unapproved drafts; never sends." },
        upsert_contact = new { input = new { name = "Example creator", email = "creator@example.invalid", language = "ja", region = "Japan", tags = new[] { "creator", "roguelite" }, genres = new[] { "action roguelite" }, summary = "Compact evidence-backed research handoff.", sources = new[] { "https://example.invalid/published-business-inquiries" } }, note = "Use id and current version to update. Existing email duplicates require the current version. Agents cannot approve contact basis or clear suppression." },
        save_group = new { input = new { name = "Japanese roguelite creators", region = "Japan", language = "ja", tags = new[] { "creator" }, genres = new string[] { }, contactIds = new string[] { } }, note = "All filters are ANDed. Empty explicit contactIds means a dynamic group; a populated array additionally restricts membership. Updates require id and version." },
        create_campaign = new { input = new { name = "Launch outreach", groupId = "GROUP_ID", instructions = "Offer access; never promise payment or require coverage.", subjectTemplate = "An early invitation", bodyTemplate = "Hi {{name}},\n\nHere is the offer for review." } },
        prepare_campaign = new { input = new { campaignId = "CAMPAIGN_ID", version = 1 }, note = "Snapshots eligible recipients and creates unapproved drafts. It never sends. Review permission in the owner UI first." },
        save_draft = new { input = new { threadId = "THREAD_ID", subject = "Re: Invitation", body = "A proposed reply.", notBefore = (string?)null }, note = "For a new thread supply contactId instead of threadId; parentThreadId may branch an existing thread for that same contact. Updating requires id and version. Any edit revokes approval. ISO-8601 notBefore schedules eligibility only, not permission to send." },
        get_context = new { input = new { threadId = "THREAD_ID" }, note = "Only this contact, campaign and recent thread excerpts; coverage reports omissions. Other contacts are never included." },
        get_thread_messages = new { input = new { threadId = "THREAD_ID", offset = 0 }, note = "Explicit detail retrieval, up to 25 original messages per page. Use only when the context handoff is insufficient." },
        list_threads = new { input = new { contactId = "CONTACT_ID" } },
        list_drafts = new { input = new { contactId = "CONTACT_ID" } },
        campaign_preview = new { input = new { campaignId = "CAMPAIGN_ID" } },
        campaign_status = new { input = new { campaignId = "CAMPAIGN_ID" } }
    };
}
