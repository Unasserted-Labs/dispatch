using System.Text.Json;
using Dispatch.Domain;
using Dispatch.Persistence;
using Dispatch.Mail;

namespace Dispatch.Application;

/// <summary>UI and agent transports share these commands. Authorization is not delegated to a model.</summary>
public sealed partial class DispatchService(DispatchStore store, MailSettings mail, Microsoft.AspNetCore.DataProtection.IDataProtectionProvider keyProtection)
{
    private static readonly HashSet<string> Reads = ["list_contacts", "search_contacts", ..OutreachReads, "inventory_summary", "review_inbox", "list_filters", "list_folders", "campaign_decisions", "preview_merge", "list_campaigns", "list_threads", "get_context", "get_contact_context", "get_thread_messages", "list_drafts", "campaign_preview", "campaign_status", "get_campaign_status"];
    private static readonly HashSet<string> AgentWrites = ["propose_workspace", "create_product_draft", "propose_contact_reviews", "save_contact_routes", "upsert_contact", "upsert_contacts", ..OutreachWrites, "select_creators", "save_contact_route", "save_filter", "create_campaign", "save_campaign", "replace_campaign_contacts", "prepare_campaign", "add_campaign_contacts", "remove_campaign_contacts", "upsert_campaign_drafts", "propose_contact_review", "save_draft", "create_drafts", "save_folder", "move_campaign"];
    public static string[] Available(Access access) =>
        (access.CanWrite ? Reads.Concat(AgentWrites) : Reads).Order().ToArray();

    public static object Catalog => new {
        outreach = Dispatch.Integrations.OutreachTools.Examples, reads = Reads.Order().ToArray(), preparation = AgentWrites.Order().ToArray(),
        policy = "Agent connections are workspace-scoped. They cannot approve, send, release campaigns, change contact permission, access credentials, or enable a live provider. Imported research is a summary with source pointers, not a research corpus."
    };

    public object Execute(string workspaceId, string operation, JsonElement input, Access access)
    {
        if (input.ValueKind != JsonValueKind.Object) throw new DomainError("Input must be a JSON object.");
        if (!access.Owner && workspaceId != access.WorkspaceId) throw new DomainError("This connection does not have access to that workspace.", 403);
        if (operation == "preview_release") { Owner(access); return PreviewRelease(store.Read(workspaceId), input); }
        if (Reads.Contains(operation)) return Read(store.Read(workspaceId), operation, input, access);
        if (operation == "snapshot")
        {
            Owner(access);
            var snapshot = store.Read(workspaceId);
            foreach (var draft in snapshot.Drafts.Where(d => d.State == "Approved"))
                draft.NeedsReapproval = draft.ApprovedHash != Fingerprint(snapshot, draft);
            return snapshot;
        }
        if (!access.Owner && (!access.CanWrite || !AgentWrites.Contains(operation))) throw new DomainError("This operation requires the owner in the DISPATCH UI.", 403);
        var result = store.Update(workspaceId, w => Mutate(w, operation, input, access));
        if (operation == "retry_reply") store.Set("ai-paused", "");
        return result;
    }
    public static void Owner(Access access) { if (!access.Owner) throw new DomainError("Owner approval is required.", 403); }
    private object Read(Workspace w, string op, JsonElement p, Access access)
    {
        var contactId = Rules.Text(p, "contactId");
        var offset = Rules.Offset(p);
        return op switch {
            "list_contacts" => w.Contacts.Where(c => contactId.Length == 0 || c.Id == contactId).Skip(offset).Take(200).ToArray(),
            "search_contacts" => SearchContacts(w, p),
            "list_filters" => w.SavedFilters.Skip(offset).Take(200).ToArray(),
            "list_folders" => w.Folders.Skip(offset).Take(200).ToArray(),
            "campaign_decisions" => Decisions(w, p, access),
            "preview_merge" => MergePlan(w, p),
            "list_campaigns" => w.Campaigns.Where(c => c.State != "Archived" || p.TryGetProperty("includeArchived", out var flag) && flag.ValueKind == JsonValueKind.True).Skip(offset).Take(200).ToArray(),
            "list_threads" => w.Threads.Where(t => contactId.Length == 0 || t.ContactId == contactId).OrderByDescending(t => t.UpdatedAt).Skip(offset).Take(100).ToArray(),
            "list_drafts" => w.Drafts.Where(d => contactId.Length == 0 || d.ContactId == contactId).Reverse().Skip(offset).Take(100).ToArray(),
            "get_context" => Context(w, Rules.Required(p, "threadId")),
            "get_contact_context" => ContactContext(w, Rules.Required(p, "contactId")),
            "get_thread_messages" => Messages(w, Rules.Required(p, "threadId"), offset),
            "campaign_preview" => Preview(w, Rules.Find(w.Campaigns, Rules.Required(p, "campaignId"))),
            "campaign_status" or "get_campaign_status" => Status(w, Rules.Required(p, "campaignId")),
            "inventory_summary" => InventorySummary(w, p),
            "review_inbox" => InboxBrief(w, p),
            _ => OutreachRead(w, op, p)
        };
    }
    private object Mutate(Workspace w, string op, JsonElement p, Access a)
    {
        object result = op switch {
            "propose_workspace" => ProposeWorkspace(w, p, a),
            "create_product_draft" => SaveProduct(w, p, a, true),
            "save_contact_routes" => Batch(p, item => SaveRoute(w, item, a)),
            "propose_contact_reviews" => Batch(p, item => ProposeContactReview(w, item, a)),
            "delegate_selection" => DelegateSelection(w, p, a),
            "select_creators" => SelectCreators(w, p, a),
            "save_contact_route" => SaveRoute(w, p, a),
            "upsert_contact" => UpsertContact(w, p, a),
            "upsert_contacts" => Batch(p, item => UpsertContact(w, item, a)),
            "save_filter" => SaveFilter(w, p),
            "delete_filter" => DeleteFilter(w, p, a),
            "save_folder" => SaveFolder(w, p),
            "delete_folder" => DeleteFolder(w, p, a),
            "move_campaign" => MoveCampaign(w, p),
            "create_campaign" => CreateCampaign(w, p),
            "archive_campaign" => Archive(w, p, a),
            "apply_merge" => ApplyMerge(w, p, a),
            "replace_campaign_contacts" => ChangeCampaignContacts(w, p, false, true),
            "save_campaign" => SaveCampaign(w, p),
            "add_campaign_contacts" => ChangeCampaignContacts(w, p, true),
            "remove_campaign_contacts" => ChangeCampaignContacts(w, p, false),
            "upsert_campaign_drafts" => UpsertCampaignDrafts(w, p),
            "prepare_campaign" => Prepare(w, p),
            "start_campaign_conversation" => StartCampaignConversation(w, p, a),
            "save_draft" => SaveDraft(w, p),
            "create_drafts" => Batch(p, item => SaveDraft(w, item)),
            "approve_draft" => Approve(w, p, a),
            "approve_drafts" => Batch(p, item => Approve(w, item, a)),
            "queue_drafts" => Queue(w, p, a),
            "cancel_draft" => Cancel(w, p, a),
            "set_contact_policy" => ContactPolicy(w, p, a),
            "propose_contact_review" => ProposeContactReview(w, p, a),
            "review_contact" => ReviewContact(w, p, a),
            "review_contacts" => Batch(p, item => ReviewContact(w, item, a, bulk: true)),
            "save_workspace" => SaveWorkspace(w, p, a),
            "simulate_inbound" => Simulate(w, p, a),
            "import_quarantined" => ImportQuarantined(w, p, a),
            "retry_reply" => RetryReply(w, p, a),
            "approve_and_queue" => Release(w, p, a),
            "save_mail_policy" => SaveMailPolicy(w, p, a),
            "resolve_decision" => ResolveDecision(w, p, a),
            "import_inventory" or "reserve_inventory" or "release_inventory" => InventoryCommand(w, op, p, a),
            _ => OutreachWrite(w, op, p, a)
        };
        Rules.Audit(w, a.Actor, op, Rules.Text(p, "id", 100, w.Id)); return result;
    }
    private static object ProposeWorkspace(Workspace w, JsonElement p, Access a)
    {
        if (!p.TryGetProperty("revision", out var revision) || revision.ValueKind != JsonValueKind.Number ||
            !revision.TryGetInt64(out var current) || current != w.Revision)
            throw new DomainError("Refresh get_brief before proposing workspace settings.",409);
        w.SuggestedName = Rules.Required(p, "name", 120);
        w.SuggestedInstructions = Rules.Text(p, "instructions", 6000);
        w.SuggestedBy = a.Actor;
        return new { w.SuggestedName, w.SuggestedInstructions, w.SuggestedBy };
    }

    private static object SaveWorkspace(Workspace w, JsonElement p, Access a)
    {
        Owner(a); w.SuggestedName = w.SuggestedInstructions = w.SuggestedBy = null; w.Name = Rules.Required(p, "name", 120); var instructions = Rules.Text(p, "instructions", 6000);
        if (instructions != w.Instructions) foreach (var draft in w.Drafts) Rules.Invalidate(w, draft);
        w.Instructions = instructions; return new { w.Id, w.Name };
    }
    private static T[] Batch<T>(JsonElement p, Func<JsonElement, T> action)
    {
        if (!p.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array || items.GetArrayLength() is < 1 or > 200) throw new DomainError("Provide 1–200 items. The batch succeeds or fails together.");
        return items.EnumerateArray().Select(item => item.ValueKind == JsonValueKind.Object ? action(item) : throw new DomainError("Each item must be a JSON object.")).ToArray();
    }
    private static Draft StartCampaignConversation(Workspace w, JsonElement p, Access access)
    {
        Owner(access);
        var campaign = Rules.Find(w.Campaigns, Rules.Required(p, "campaignId"));
        Rules.Version(campaign, p);
        var contactId = Rules.Required(p, "contactId");
        if (campaign.State == "Archived" || !campaign.ContactIds.Contains(contactId) ||
            !w.Threads.Any(t => t.CampaignId == campaign.Id && t.ContactId == contactId))
            throw new DomainError("Choose an existing conversation contact in a non-archived campaign.", 409);
        if (p.TryGetProperty("id", out _) || p.TryGetProperty("threadId", out _) || p.TryGetProperty("parentThreadId", out _))
            throw new DomainError("A new conversation cannot target an existing draft or thread.");
        return SaveDraft(w, p, campaign.Id);
    }

    private static Draft SaveDraft(Workspace w, JsonElement p, string? newCampaignId = null)
    {
        var id = Rules.Text(p, "id"); Draft d; var created = id.Length == 0;
        if (id.Length > 0)
        {
            d = Rules.Find(w.Drafts, id); Rules.Version(d, p);
            if (Rules.Protected(d)) throw new DomainError("This draft cannot be edited. Start a new reply.", 409);
        }
        else
        {
            var threadId = Rules.Text(p, "threadId"); Conversation t;
            if (threadId.Length == 0)
            {
                var contact = Rules.Find(w.Contacts, Rules.Required(p, "contactId"));
                var parentId = Rules.Text(p, "parentThreadId");
                var parent = parentId.Length > 0 ? Rules.Find(w.Threads, parentId) : null;
                if (parent is not null && parent.ContactId != contact.Id) throw new DomainError("A conversation branch must belong to the same contact.");
                t = new() { ContactId = contact.Id, Subject = Rules.Header(Rules.Required(p, "subject", 300)), ParentThreadId = parent?.Id, CampaignId = newCampaignId ?? parent?.CampaignId }; w.Threads.Add(t);
            }
            else t = Rules.Find(w.Threads, threadId);
            d = new() { ThreadId = t.Id, ContactId = t.ContactId, CampaignId = t.CampaignId }; w.Drafts.Add(d);
        }
        var thread = Rules.Find(w.Threads, d.ThreadId); var recipient = Rules.Find(w.Contacts, thread.ContactId);
        var subject = Rules.Header(Rules.Text(p, "subject", 300, d.Subject)); var body = Rules.Text(p, "body", 30000, d.Body);
        if (created && (subject.Length == 0 || body.Length == 0)) throw new DomainError("subject and body are required for a new manual draft.");
        if (recipient.Email.Length == 0) throw new DomainError("Manual route only. No email destination.");
        var schedule = Schedule(p, d.NotBefore);
        var changed = d.To != recipient.Email || d.Subject != subject || d.Body != body || d.ContextVersion != thread.Version || d.NotBefore != schedule || d.State == "Cancelled";
        if (!created && changed) { Rules.Invalidate(w, d); d.State = "Draft"; d.Version++; }
        d.To = recipient.Email; d.Subject = subject; d.Body = body; d.ContextVersion = thread.Version; d.NotBefore = schedule;
        return d;
    }
    private static DateTimeOffset? Schedule(JsonElement p, DateTimeOffset? fallback)
    {
        var schedule = fallback;
        if (p.TryGetProperty("notBefore", out var date) && date.ValueKind != JsonValueKind.Null)
        {
            if (date.ValueKind != JsonValueKind.String || !date.TryGetDateTimeOffset(out var at)) throw new DomainError("notBefore must be an ISO-8601 timestamp or null.");
            schedule = at.ToUniversalTime();
        }
        else if (p.TryGetProperty("notBefore", out _)) schedule = null;
        if (schedule > DateTimeOffset.UtcNow.AddYears(1)) throw new DomainError("Schedule within the next year.");
        return schedule;
    }
    private Draft Approve(Workspace w, JsonElement p, Access a)
    {
        Owner(a); var d = Rules.Find(w.Drafts, Rules.Required(p, "id")); Rules.Version(d, p);
        if (d.State is not ("Draft" or "Approved")) throw new DomainError("Only a draft can be approved.", 409);
        var c = Rules.Find(w.Contacts, d.ContactId); var t = Rules.Find(w.Threads, d.ThreadId);
        if (!Rules.Eligible(c)) throw new DomainError("This contact is suppressed, restricted, has an invalid address, or needs the owner's outreach authorization.");
        if (d.To != c.Email || d.ContextVersion != t.Version) throw new DomainError("The recipient or conversation changed. Edit and review the draft again.", 409);
        if (d.Body.Length == 0 || d.Subject.Length == 0 || d.Body.Contains("{{") || d.Subject.Contains("{{") || d.Body.Contains("}}") || d.Subject.Contains("}}")) throw new DomainError("Complete the draft before approval.");
        if (mail.LiveSending && d.Body.Contains("[DEMO DRAFT", StringComparison.Ordinal)) throw new DomainError("Replace the demo placeholder before approving real delivery.");
        InventoryGuard.Validate(w, d, mail.LiveSending);
        ValidateRelease(w, d);
        d.ApprovedHash = Fingerprint(w, d); d.ApprovedBy = a.Actor;
        d.ApprovedAt = DateTimeOffset.UtcNow; d.State = "Approved"; return d;
    }
    private object Queue(Workspace w, JsonElement p, Access a)
    {
        Owner(a);
        if (!p.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array || items.GetArrayLength() is < 1 or > 200) throw new DomainError("Provide 1–200 explicitly reviewed draft versions.");
        var selected = items.EnumerateArray().Select(i => { var d = Rules.Find(w.Drafts, Rules.Required(i, "id")); Rules.Version(d, i); return d; }).ToArray();
        if (selected.Select(x => x.Id).Distinct().Count() != selected.Length) throw new DomainError("Duplicate draft IDs.");
        var output = new List<Delivery>();
        foreach (var d in selected)
        {
            var c = Rules.Find(w.Contacts, d.ContactId); var t = Rules.Find(w.Threads, d.ThreadId);
            var prior = w.Deliveries.LastOrDefault(x => x.DraftId == d.Id && x.DraftVersion == d.Version && x.State is not "Cancelled");
            if (prior is not null) { output.Add(prior); continue; }
            if (d.State != "Approved" || !Rules.Eligible(c) || d.ApprovedHash != Fingerprint(w, d)) throw new DomainError("A selected draft no longer has valid approval. Nothing was queued.", 409);
            ValidateRelease(w, d);
            var delivery = new Delivery { DraftId = d.Id, DraftVersion = d.Version, ApprovedHash = d.ApprovedHash!, DueAt = d.NotBefore ?? DateTimeOffset.UtcNow };
            w.Deliveries.Add(delivery); d.State = "Queued"; output.Add(delivery);
            if (d.CampaignId is not null)
            {
                var campaign = Rules.Find(w.Campaigns, d.CampaignId);
                if (!campaign.ContactIds.Contains(d.ContactId)) throw new DomainError("This draft is no longer part of the selected campaign membership.", 409);
                campaign.State = "Released";
                if (campaign.ReleasedAt is null) { campaign.ReleasedAt = DateTimeOffset.UtcNow; campaign.Audience = [.. campaign.ContactIds]; campaign.Version++; }
            }
        }
        return output;
    }
    private static object Cancel(Workspace w, JsonElement p, Access a)
    {
        Owner(a); var d = Rules.Find(w.Drafts, Rules.Required(p, "id")); Rules.Version(d, p);
        if (d.State is "Sending" or "Sent" or "Captured" or "Unknown") throw new DomainError("An in-flight or completed message cannot be recalled.", 409);
        Rules.Invalidate(w, d); d.State = "Cancelled"; d.Version++; return d;
    }
    public static object Context(Workspace w, string threadId)
    {
        var t = Rules.Find(w.Threads, threadId); var c = Rules.Find(w.Contacts, t.ContactId);
        var all = w.Messages.Where(m => m.ThreadId == t.Id).OrderBy(m => m.At).ToArray();
        var recent = all.TakeLast(12).Select(m => new { m.Id, m.Direction, m.Subject, body = m.Body.Length > 1800 ? m.Body[..1800] : m.Body, excerpted = m.Body.Length > 1800, m.At, m.Automatic, m.Simulated }).ToArray();
        return new {
            product = CampaignProduct(w, t.CampaignId), workspaceInstructions = w.Instructions,
            contact = new { c.Id, c.Name, c.Language, c.Region, c.Tags, c.Genres, c.Summary, c.RelationshipNotes, c.Sources, c.Suppressed, c.AddressStatus,
                c.SubmissionPreference, c.SubmissionRestrictions, c.OutreachAuthorization, c.ReviewNote, c.ReviewEvidence },
            thread = t,
            campaignInstructions = t.CampaignId is null ? null : Rules.Find(w.Campaigns, t.CampaignId).Instructions,
            messages = recent,
            coverage = new { totalMessages = all.Length, includedMessages = recent.Length, olderMessagesOmitted = all.Length > recent.Length, detailTool = "get_thread_messages" },
            otherThreads = w.Threads.Where(x => x.ContactId == c.Id && x.Id != t.Id).Select(x => new { x.Id, x.Subject, x.UpdatedAt }).Take(20).ToArray()
        };
    }
    private static object Messages(Workspace w, string threadId, int offset)
    {
        Rules.Find(w.Threads, threadId); if (offset < 0) throw new DomainError("Offset must be nonnegative.");
        var messages = w.Messages.Where(m => m.ThreadId == threadId).OrderBy(m => m.At).ToArray();
        return new { items = messages.Skip(offset).Take(25).ToArray(), nextOffset = offset + 25 < messages.Length ? (int?)(offset + 25) : null };
    }
    private static object Simulate(Workspace w, JsonElement p, Access a)
    {
        Owner(a); var item = new InboxItem { ExternalId = Rules.Text(p, "externalId", 200, Guid.NewGuid().ToString("N")),
            MessageId = Rules.Text(p, "messageId", 300, Guid.NewGuid().ToString("N") + "@example.invalid"),
            From = Rules.Email(Rules.Required(p, "from", 254)), To = "capture@dispatch.local",
            Subject = Rules.Header(Rules.Required(p, "subject", 300)), Body = Rules.Required(p, "body", 30000),
            InReplyTo = Rules.Text(p, "inReplyTo", 300), Simulated = true, Automatic = Rules.Flag(p, "automatic") };
        return InboxRouting.Receive(w, item);
    }
    private static ReplyJob RetryReply(Workspace w, JsonElement p, Access a)
    {
        Owner(a); var t = Rules.Find(w.Threads, Rules.Required(p, "threadId"));
        var latest = w.Messages.Where(m => m.ThreadId == t.Id).OrderBy(m => m.At).LastOrDefault();
        if (Rules.Find(w.Contacts, t.ContactId).Suppressed || latest is null || latest.Direction != "Inbound" || latest.Automatic) throw new DomainError("A reply can be generated only for a non-automatic incoming message from an unsuppressed contact.");
        if (w.ReplyJobs.Any(j => j.ThreadId == t.Id && j.State is "Pending" or "Running")) throw new DomainError("A reply draft is already being prepared.", 409);
        var job = new ReplyJob { ThreadId = t.Id, ContextVersion = t.Version }; w.ReplyJobs.Add(job); return job;
    }
    private static object ImportQuarantined(Workspace w, JsonElement p, Access a)
    {
        Owner(a); var item = Rules.Find(w.Quarantine, Rules.Required(p, "id")); Rules.Version(item, p);
        var address = item.Direction == "Outbound" ? item.To : item.From;
        if (!w.Contacts.Any(c => c.Email == address)) throw new DomainError("Create or verify a contact with the correspondent's address first.");
        w.Quarantine.Remove(item);
        return InboxRouting.Receive(w, item);
    }
}
