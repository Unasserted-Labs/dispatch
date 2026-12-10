using System.Text.Json;
using Dispatch.Domain;
using Dispatch.Persistence;
using Dispatch.Mail;

namespace Dispatch.Application;

/// <summary>UI and agent transports share these commands. Authorization is not delegated to a model.</summary>
public sealed class DispatchService(DispatchStore store, MailSettings mail)
{
    private static readonly HashSet<string> Reads = ["list_contacts", "list_groups", "list_campaigns", "list_threads", "get_context", "get_thread_messages", "list_drafts", "campaign_preview", "campaign_status"];
    private static readonly HashSet<string> AgentWrites = ["upsert_contact", "upsert_contacts", "save_group", "create_campaign", "prepare_campaign", "save_draft", "create_drafts"];
    public static object Catalog => new {
        reads = Reads.Order().ToArray(), preparation = AgentWrites.Order().ToArray(),
        policy = "Agent connections are workspace-scoped. They cannot approve, send, release campaigns, change contact permission, access credentials, or enable a live provider. Imported research is a summary with source pointers, not a research corpus."
    };

    public object Execute(string workspaceId, string operation, JsonElement input, Access access)
    {
        if (input.ValueKind != JsonValueKind.Object) throw new DomainError("Input must be a JSON object.");
        if (!access.Owner && workspaceId != access.WorkspaceId) throw new DomainError("This connection does not have access to that workspace.", 403);
        if (Reads.Contains(operation)) return Read(store.Read(workspaceId), operation, input);
        if (operation == "snapshot")
        {
            Owner(access); return store.Read(workspaceId);
        }
        if (!access.Owner && (!access.CanWrite || !AgentWrites.Contains(operation))) throw new DomainError("This operation requires the owner in the DISPATCH UI.", 403);
        var result = store.Update(workspaceId, w => Mutate(w, operation, input, access));
        if (operation == "retry_reply") store.Set("ai-paused", "");
        return result;
    }
    public static void Owner(Access access) { if (!access.Owner) throw new DomainError("Owner approval is required.", 403); }
    private static object Read(Workspace w, string op, JsonElement p)
    {
        var contactId = Rules.Text(p, "contactId");
        var offset = Rules.Offset(p);
        return op switch {
            "list_contacts" => w.Contacts.Where(c => contactId.Length == 0 || c.Id == contactId).Select(c => new { c.Id, c.Version, c.Name, c.Email, c.Language, c.Region, c.Tags, c.Genres, c.ContactBasis, c.Suppressed, c.Summary, c.RelationshipNotes, c.Sources }).Skip(offset).Take(200).ToArray(),
            "list_groups" => w.Groups.Skip(offset).Take(200).ToArray(),
            "list_campaigns" => w.Campaigns.Skip(offset).Take(200).ToArray(),
            "list_threads" => w.Threads.Where(t => contactId.Length == 0 || t.ContactId == contactId).OrderByDescending(t => t.UpdatedAt).Skip(offset).Take(100).ToArray(),
            "list_drafts" => w.Drafts.Where(d => contactId.Length == 0 || d.ContactId == contactId).Reverse().Skip(offset).Take(100).ToArray(),
            "get_context" => Context(w, Rules.Required(p, "threadId")),
            "get_thread_messages" => Messages(w, Rules.Required(p, "threadId"), offset),
            "campaign_preview" => Preview(w, Rules.Find(w.Campaigns, Rules.Required(p, "campaignId"))),
            "campaign_status" => Status(w, Rules.Required(p, "campaignId")),
            _ => throw new DomainError("Unknown operation.")
        };
    }
    private object Mutate(Workspace w, string op, JsonElement p, Access a)
    {
        object result = op switch {
            "upsert_contact" => UpsertContact(w, p, a),
            "upsert_contacts" => Batch(p, item => UpsertContact(w, item, a)),
            "save_group" => SaveGroup(w, p),
            "create_campaign" => CreateCampaign(w, p),
            "prepare_campaign" => Prepare(w, p),
            "save_draft" => SaveDraft(w, p),
            "create_drafts" => Batch(p, item => SaveDraft(w, item)),
            "approve_draft" => Approve(w, p, a),
            "approve_drafts" => Batch(p, item => Approve(w, item, a)),
            "queue_drafts" => Queue(w, p, a),
            "cancel_draft" => Cancel(w, p, a),
            "set_contact_policy" => ContactPolicy(w, p, a),
            "save_workspace" => SaveWorkspace(w, p, a),
            "simulate_inbound" => Simulate(w, p, a),
            "import_quarantined" => ImportQuarantined(w, p, a),
            "retry_reply" => RetryReply(w, p, a),
            _ => throw new DomainError("Unknown operation.", 404)
        };
        Rules.Audit(w, a.Actor, op, Rules.Text(p, "id", 100, w.Id)); return result;
    }
    private static object SaveWorkspace(Workspace w, JsonElement p, Access a)
    {
        Owner(a); w.Name = Rules.Required(p, "name", 120); var instructions = Rules.Text(p, "instructions", 6000);
        if (instructions != w.Instructions) foreach (var draft in w.Drafts) Rules.Invalidate(w, draft);
        w.Instructions = instructions; return new { w.Id, w.Name };
    }
    private static object Batch<T>(JsonElement p, Func<JsonElement, T> action)
    {
        if (!p.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array || items.GetArrayLength() is < 1 or > 200) throw new DomainError("Provide 1–200 items. The batch succeeds or fails together.");
        return items.EnumerateArray().Select(item => item.ValueKind == JsonValueKind.Object ? action(item) : throw new DomainError("Each item must be a JSON object.")).ToArray();
    }
    private static Contact UpsertContact(Workspace w, JsonElement p, Access a)
    {
        var email = Rules.Email(Rules.Required(p, "email", 254)); var id = Rules.Text(p, "id");
        var c = id.Length > 0 ? Rules.Find(w.Contacts, id) : w.Contacts.SingleOrDefault(x => x.Email == email);
        if (c is null) { c = new(); w.Contacts.Add(c); }
        else
        {
            Rules.Version(c, p);
            if (w.Drafts.Any(d => d.ContactId == c.Id && d.State == "Sending")) throw new DomainError("Wait for the in-flight send to finish before changing this contact.", 409);
            foreach (var draft in w.Drafts.Where(d => d.ContactId == c.Id)) Rules.Invalidate(w, draft);
            c.Version++;
        }
        if (w.Contacts.Any(x => x.Id != c.Id && x.Email == email)) throw new DomainError("That email belongs to another contact.", 409);
        c.Email = email; c.Name = Rules.Required(p, "name", 160);
        c.Language = Rules.Text(p, "language", 40, "en"); c.Region = Rules.Text(p, "region", 80);
        c.Tags = Rules.Strings(p, "tags"); c.Genres = Rules.Strings(p, "genres");
        c.Summary = Rules.Text(p, "summary", 6000); c.RelationshipNotes = Rules.Text(p, "relationshipNotes", 6000, c.RelationshipNotes);
        c.Sources = Rules.Strings(p, "sources", 20, 2000);
        if (c.Sources.Any(s => !Uri.TryCreate(s, UriKind.Absolute, out var u) || u.Scheme is not ("https" or "http"))) throw new DomainError("Source references must be http(s) URLs.");
        // Research agents can describe a published invitation in the summary, but cannot approve contact eligibility.
        if (a.Owner && p.TryGetProperty("contactBasis", out _)) ApplyPolicy(c, p);
        return c;
    }
    private static void ApplyPolicy(Contact c, JsonElement p)
    {
        var basis = Rules.Text(p, "contactBasis", 40, "Unknown");
        if (basis is not ("Unknown" or "Invited" or "OptedIn" or "ExistingRelationship")) throw new DomainError("Choose a valid contact basis.");
        var note = Rules.Text(p, "basisNote", 2000);
        if (basis != "Unknown" && note.Length == 0) throw new DomainError("Record the permission, invitation, or relationship evidence before enabling outreach.");
        c.ContactBasis = basis; c.BasisNote = note;
    }
    private static object ContactPolicy(Workspace w, JsonElement p, Access a)
    {
        Owner(a); var c = Rules.Find(w.Contacts, Rules.Required(p, "id")); Rules.Version(c, p);
        ApplyPolicy(c, p); c.Suppressed = Rules.Flag(p, "suppressed", c.Suppressed); c.Version++;
        foreach (var draft in w.Drafts.Where(d => d.ContactId == c.Id)) Rules.Invalidate(w, draft);
        return c;
    }
    private static ContactGroup SaveGroup(Workspace w, JsonElement p)
    {
        var id = Rules.Text(p, "id"); var g = id.Length > 0 ? Rules.Find(w.Groups, id) : new ContactGroup();
        if (id.Length > 0) { Rules.Version(g, p); g.Version++; } else w.Groups.Add(g);
        g.Name = Rules.Required(p, "name", 160); g.Region = Rules.Text(p, "region", 80); g.Language = Rules.Text(p, "language", 40);
        g.Tags = Rules.Strings(p, "tags"); g.Genres = Rules.Strings(p, "genres"); g.ContactIds = Rules.Strings(p, "contactIds", 1000, 80);
        foreach (var member in g.ContactIds) Rules.Find(w.Contacts, member);
        return g;
    }
    private static Campaign CreateCampaign(Workspace w, JsonElement p)
    {
        var c = new Campaign { Name = Rules.Required(p, "name", 160), Instructions = Rules.Text(p, "instructions", 6000),
            GroupId = Rules.Required(p, "groupId"), SubjectTemplate = Rules.Header(Rules.Required(p, "subjectTemplate", 300)), BodyTemplate = Rules.Required(p, "bodyTemplate", 20000) };
        Rules.Find(w.Groups, c.GroupId); w.Campaigns.Add(c); return c;
    }
    private static object Preview(Workspace w, Campaign campaign)
    {
        var g = Rules.Find(w.Groups, campaign.GroupId);
        var candidates = campaign.State == "Planning" ? w.Contacts.Where(c => Rules.Matches(c, g)) : w.Contacts.Where(c => campaign.Audience.Contains(c.Id));
        return candidates.Select(c => new { c.Id, c.Name, c.Email, c.Language, eligible = Rules.Eligible(c), reason = c.Suppressed ? "Suppressed" : c.ContactBasis == "Unknown" ? "Contact basis requires owner review" : c.ContactBasis }).ToArray();
    }
    private static Campaign Prepare(Workspace w, JsonElement p)
    {
        var c = Rules.Find(w.Campaigns, Rules.Required(p, "campaignId")); Rules.Version(c, p);
        if (c.State != "Planning") return c; // Retries never create another enrollment or draft.
        var g = Rules.Find(w.Groups, c.GroupId);
        var contacts = w.Contacts.Where(x => Rules.Matches(x, g) && Rules.Eligible(x)).ToArray();
        if (contacts.Length == 0) throw new DomainError("There are no eligible contacts. Review contact basis and group filters first.");
        if (contacts.Length > 200) throw new DomainError("V0 campaigns support at most 200 recipients. Use a narrower group.");
        c.Audience = contacts.Select(x => x.Id).ToArray();
        foreach (var contact in contacts)
        {
            var subject = Rules.Header(Rules.Expand(c.SubjectTemplate, contact));
            var thread = new Conversation { ContactId = contact.Id, CampaignId = c.Id, Subject = subject }; w.Threads.Add(thread);
            w.Drafts.Add(new() { ContactId = contact.Id, ThreadId = thread.Id, CampaignId = c.Id, To = contact.Email, Subject = subject,
                Body = Rules.Expand(c.BodyTemplate, contact), ContextVersion = thread.Version, Origin = "Campaign template" });
        }
        c.State = "Prepared"; c.Version++; return c;
    }
    private static Draft SaveDraft(Workspace w, JsonElement p)
    {
        var id = Rules.Text(p, "id"); Draft d;
        if (id.Length > 0)
        {
            d = Rules.Find(w.Drafts, id); Rules.Version(d, p);
            if (d.State is "Sent" or "Captured" or "Sending" or "Unknown") throw new DomainError("This draft cannot be edited. Start a new reply.", 409);
            Rules.Invalidate(w, d); d.State = "Draft"; d.Version++;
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
                t = new() { ContactId = contact.Id, Subject = Rules.Header(Rules.Required(p, "subject", 300)), ParentThreadId = parent?.Id, CampaignId = parent?.CampaignId }; w.Threads.Add(t);
            }
            else t = Rules.Find(w.Threads, threadId);
            d = new() { ThreadId = t.Id, ContactId = t.ContactId, CampaignId = t.CampaignId }; w.Drafts.Add(d);
        }
        var thread = Rules.Find(w.Threads, d.ThreadId); var recipient = Rules.Find(w.Contacts, thread.ContactId);
        d.To = recipient.Email; d.Subject = Rules.Header(Rules.Required(p, "subject", 300)); d.Body = Rules.Required(p, "body", 30000);
        d.ContextVersion = thread.Version;
        d.NotBefore = null;
        if (p.TryGetProperty("notBefore", out var date) && date.ValueKind != JsonValueKind.Null)
        {
            if (date.ValueKind != JsonValueKind.String || !date.TryGetDateTimeOffset(out var at)) throw new DomainError("notBefore must be an ISO-8601 timestamp or null.");
            d.NotBefore = at.ToUniversalTime();
        }
        if (d.NotBefore > DateTimeOffset.UtcNow.AddYears(1)) throw new DomainError("Schedule within the next year.");
        return d;
    }
    private Draft Approve(Workspace w, JsonElement p, Access a)
    {
        Owner(a); var d = Rules.Find(w.Drafts, Rules.Required(p, "id")); Rules.Version(d, p);
        if (d.State is not ("Draft" or "Approved")) throw new DomainError("Only a draft can be approved.", 409);
        var c = Rules.Find(w.Contacts, d.ContactId); var t = Rules.Find(w.Threads, d.ThreadId);
        if (!Rules.Eligible(c)) throw new DomainError("This contact is suppressed or lacks a reviewed contact basis.");
        if (d.To != c.Email || d.ContextVersion != t.Version) throw new DomainError("The recipient or conversation changed. Edit and review the draft again.", 409);
        if (d.Body.Length == 0 || d.Body.Contains("{{") || d.Subject.Contains("{{")) throw new DomainError("Complete the draft before approval.");
        if (mail.LiveSending && d.Body.Contains("[DEMO DRAFT", StringComparison.Ordinal)) throw new DomainError("Replace the demo placeholder before approving real delivery.");
        d.ApprovedHash = Rules.ApprovalHash(d, c, t, mail.Identity); d.ApprovedBy = a.Actor;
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
            if (d.State != "Approved" || !Rules.Eligible(c) || d.ApprovedHash != Rules.ApprovalHash(d, c, t, mail.Identity)) throw new DomainError("A selected draft no longer has valid approval. Nothing was queued.", 409);
            var delivery = new Delivery { DraftId = d.Id, DraftVersion = d.Version, ApprovedHash = d.ApprovedHash!, DueAt = d.NotBefore ?? DateTimeOffset.UtcNow };
            w.Deliveries.Add(delivery); d.State = "Queued"; output.Add(delivery);
            if (d.CampaignId is not null) Rules.Find(w.Campaigns, d.CampaignId).State = "Released";
        }
        return output;
    }
    private static object Cancel(Workspace w, JsonElement p, Access a)
    {
        Owner(a); var d = Rules.Find(w.Drafts, Rules.Required(p, "id")); Rules.Version(d, p);
        if (d.State is "Sending" or "Sent" or "Captured" or "Unknown") throw new DomainError("An in-flight or completed message cannot be recalled.", 409);
        Rules.Invalidate(w, d); d.State = "Cancelled"; d.Version++; return d;
    }
    private static object Status(Workspace w, string campaignId)
    {
        var c = Rules.Find(w.Campaigns, campaignId); var drafts = w.Drafts.Where(d => d.CampaignId == c.Id).ToArray();
        return new { c.Id, c.Name, c.State, recipients = c.Audience.Length, drafts = drafts.GroupBy(d => d.State).ToDictionary(g => g.Key, g => g.Count()),
            inboundReplies = w.Messages.Count(m => m.Direction == "Inbound" && w.Threads.Any(t => t.Id == m.ThreadId && t.CampaignId == c.Id)),
            deliveries = w.Deliveries.Where(x => drafts.Any(d => d.Id == x.DraftId)).ToArray() };
    }
    public static object Context(Workspace w, string threadId)
    {
        var t = Rules.Find(w.Threads, threadId); var c = Rules.Find(w.Contacts, t.ContactId);
        var all = w.Messages.Where(m => m.ThreadId == t.Id).OrderBy(m => m.At).ToArray();
        var recent = all.TakeLast(12).Select(m => new { m.Id, m.Direction, m.Subject, body = m.Body.Length > 1800 ? m.Body[..1800] : m.Body, excerpted = m.Body.Length > 1800, m.At, m.Automatic, m.Simulated }).ToArray();
        return new {
            workspaceInstructions = w.Instructions,
            contact = new { c.Id, c.Name, c.Language, c.Region, c.Tags, c.Genres, c.Summary, c.RelationshipNotes, c.Sources, c.Suppressed },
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
        if (!w.Contacts.Any(c => c.Email == item.From)) throw new DomainError("Create or verify a contact with this sender's email address first.");
        w.Quarantine.Remove(item);
        return InboxRouting.Receive(w, item);
    }
}
