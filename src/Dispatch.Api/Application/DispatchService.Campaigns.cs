using System.Text.Json;
using Dispatch.Domain;
using Dispatch.Persistence;

namespace Dispatch.Application;

public sealed partial class DispatchService
{
    private static Campaign CreateCampaign(Workspace w, JsonElement p)
    {
        var campaign = new Campaign {
            Name = Rules.Required(p, "name", 160), Instructions = Rules.Text(p, "instructions", 6000),
            SubjectTemplate = Rules.Header(Rules.Text(p, "subjectTemplate", 300)),
            BodyTemplate = Rules.Text(p, "bodyTemplate", 20000), FolderId = NullableId(p, "folderId")
        };
        if (campaign.FolderId is not null) Rules.Find(w.Folders, campaign.FolderId);
        campaign.ContactIds = p.TryGetProperty("contactIds", out _) ? Rules.Strings(p, "contactIds", 200, 120) :
            [];
        ValidateMembers(w, campaign.ContactIds); campaign.Audience = [.. campaign.ContactIds];
        w.Campaigns.Add(campaign); return campaign;
    }

    private static Campaign SaveCampaign(Workspace w, JsonElement p)
    {
        var campaign = Rules.Find(w.Campaigns, Rules.Required(p, "id")); Rules.Version(campaign, p);
        if (campaign.State == "Archived") throw new DomainError("Archived campaigns are read-only.",409);
        foreach (var field in p.EnumerateObject())
            if (field.Name is not ("id" or "version" or "name" or "instructions" or "subjectTemplate" or "bodyTemplate" or "folderId"))
                throw new DomainError($"Unsupported campaign field {field.Name}. For membership use replace_campaign_contacts with campaignId, version and contactIds.");
        var before = JsonSerializer.Serialize(campaign, DispatchStore.Json);
        var instructions = Rules.Text(p, "instructions", 6000, campaign.Instructions);
        if (instructions != campaign.Instructions)
        {
            if (w.Drafts.Any(d => d.CampaignId == campaign.Id && d.State == "Sending")) throw new DomainError("Wait for the in-flight send before changing campaign instructions.", 409);
            foreach (var draft in w.Drafts.Where(d => d.CampaignId == campaign.Id)) Rules.Invalidate(w, draft);
        }
        campaign.Name = Rules.Text(p, "name", 160, campaign.Name); if (campaign.Name.Length == 0) throw new DomainError("name is required.");
        campaign.Instructions = instructions;
        campaign.SubjectTemplate = Rules.Header(Rules.Text(p, "subjectTemplate", 300, campaign.SubjectTemplate));
        campaign.BodyTemplate = Rules.Text(p, "bodyTemplate", 20000, campaign.BodyTemplate);
        campaign.FolderId = NullableId(p, "folderId", campaign.FolderId);
        if (campaign.FolderId is not null) Rules.Find(w.Folders, campaign.FolderId);
        if (before != JsonSerializer.Serialize(campaign, DispatchStore.Json)) campaign.Version++;
        return campaign;
    }

    private static void ValidateMembers(Workspace w, string[] members)
    {
        if (members.Length > 200) throw new DomainError("A campaign supports at most 200 explicit contacts.");
        foreach (var id in members) Rules.Find(w.Contacts, id);
    }
    private static void EditableMembership(Workspace w, Campaign campaign)
    {
        if (Rules.MembershipLocked(w, campaign)) throw new DomainError("This campaign has a released or protected audience. Create another campaign for membership changes; its existing communications remain unchanged.", 409);
    }

    private static Campaign ChangeCampaignContacts(Workspace w, JsonElement p, bool add, bool replace = false)
    {
        var campaign = Rules.Find(w.Campaigns, Rules.Required(p, "campaignId")); Rules.Version(campaign, p);
        EditableMembership(w, campaign);
        var selected = Rules.Strings(p, "contactIds", 200, 120);
        if (replace && !p.TryGetProperty("contactIds", out _)) throw new DomainError("Provide the complete contactIds array.");
        if (!replace && selected.Length == 0) throw new DomainError("Choose at least one contact.");
        foreach (var id in selected) Rules.Find(w.Contacts, id);
        var modified = replace ? selected.Except(campaign.ContactIds).Concat(campaign.ContactIds.Except(selected)) : selected;
        if (modified.Any(id => w.Decision(campaign.Id,id)?.Choice is "Selected" or "Reserve" or "Declined"))
            throw new DomainError("Use a selection decision to change a previously classified creator.",409);
        var members = replace ? selected : add ? campaign.ContactIds.Concat(selected).Distinct().ToArray() : campaign.ContactIds.Except(selected).ToArray();
        ValidateMembers(w, members);
        if (campaign.ContactIds.SequenceEqual(members)) return campaign;
        if (!add)
        {
            var removed = campaign.ContactIds.Except(members).ToHashSet();
            if (w.Threads.Any(t => t.CampaignId == campaign.Id && removed.Contains(t.ContactId) && w.Messages.Any(m => m.ThreadId == t.Id)))
                throw new DomainError("A contact with campaign correspondence has protected history and cannot be detached.", 409);
            // Detaching never deletes a personalized draft, its approval, notes, or the contact-rooted conversation.
            foreach (var draft in w.Drafts.Where(d => d.CampaignId == campaign.Id && removed.Contains(d.ContactId))) draft.CampaignId = null;
            foreach (var thread in w.Threads.Where(t => t.CampaignId == campaign.Id && removed.Contains(t.ContactId))) thread.CampaignId = null;
        }
        campaign.ContactIds = members; campaign.Audience = [.. members]; campaign.Version++; return campaign;
    }

    private static object Preview(Workspace w, Campaign campaign)
    {
        var candidates = w.Contacts.Where(c => campaign.ContactIds.Contains(c.Id));
        return candidates.Select(c => new { c.Id, c.Name, c.Email, c.Language, eligible = Rules.Eligible(c),
            reason = string.Join("; ", ContactBlockers(c).Select(BlockerStep)), c.AddressStatus, c.SubmissionPreference, c.OutreachAuthorization }).ToArray();
    }

    private static Campaign Prepare(Workspace w, JsonElement p)
    {
        var campaign = Rules.Find(w.Campaigns, Rules.Required(p, "campaignId")); Rules.Version(campaign, p);
        if (Rules.MembershipLocked(w, campaign)) return campaign; // Safe repeat after release cannot enroll anyone or create another send.
        var changed = campaign.State != "Prepared";
        ValidateMembers(w, campaign.ContactIds);
        foreach (var contactId in campaign.ContactIds)
        {
            if (w.Drafts.Any(d => d.CampaignId == campaign.Id && d.ContactId == contactId)) continue;
            var contact = Rules.Find(w.Contacts, contactId);
            if (contact.Email.Length == 0) continue;
            var subject = Rules.Header(Rules.Expand(campaign.SubjectTemplate, contact));
            var thread = new Conversation { ContactId = contact.Id, CampaignId = campaign.Id, Subject = subject.Length == 0 ? campaign.Name : subject };
            w.Threads.Add(thread);
            w.Drafts.Add(new() { ContactId = contact.Id, ThreadId = thread.Id, CampaignId = campaign.Id, To = contact.Email,
                Subject = subject, Body = Rules.Expand(campaign.BodyTemplate, contact), ContextVersion = thread.Version, Origin = "Campaign template" });
            changed = true;
        }
        campaign.Audience = [.. campaign.ContactIds]; campaign.State = "Prepared";
        if (changed) campaign.Version++;
        return campaign;
    }

    private static object UpsertCampaignDrafts(Workspace w, JsonElement p)
    {
        var campaign = Rules.Find(w.Campaigns, Rules.Required(p, "campaignId")); Rules.Version(campaign, p); EditableMembership(w, campaign);
        if (!p.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array || items.GetArrayLength() is < 1 or > 200)
            throw new DomainError("Provide 1–200 explicit draft selections or contact drafts. The batch succeeds or fails together.");
        var output = new List<Draft>(); var seen = new HashSet<string>(); var changed = false;
        foreach (var item in items.EnumerateArray())
        {
            var contact = Rules.Find(w.Contacts, Rules.Required(item, "contactId"));
            if (contact.Email.Length == 0 || w.Decision(campaign.Id,contact.Id)?.Choice is "Reserve" or "Declined")
                throw new DomainError("Choose an active email candidate before attaching a draft.",409);
            var id = Rules.Text(item, "id"); Draft? draft;
            if (id.Length > 0)
            {
                draft = Rules.Find(w.Drafts, id); Rules.Version(draft, item);
                if (draft.ContactId != contact.Id) throw new DomainError("The selected draft belongs to a different contact. Nothing was attached.", 409);
                if (!seen.Add(draft.Id)) throw new DomainError("Select each draft only once.");
                if (draft.CampaignId is not null && draft.CampaignId != campaign.Id) throw new DomainError("This draft already belongs to another campaign. Its history was not reassigned.", 409);
                if (Rules.Protected(draft) || draft.State == "Queued") throw new DomainError("A released or submitted draft cannot be attached to a different campaign.", 409);
                var thread = Rules.Find(w.Threads, draft.ThreadId);
                if (thread.CampaignId is not null && thread.CampaignId != campaign.Id) throw new DomainError("This conversation belongs to another campaign.", 409);
                if (thread.CampaignId is null && (w.Messages.Any(m => m.ThreadId == thread.Id) || w.Drafts.Any(d => d.ThreadId == thread.Id && d.Id != draft.Id)))
                    throw new DomainError("This shared conversation has existing history. Prepare a separate campaign branch instead of reassigning it.", 409);
                changed |= draft.CampaignId != campaign.Id;
                draft.CampaignId = campaign.Id; thread.CampaignId = campaign.Id;
                if (item.TryGetProperty("subject", out _) || item.TryGetProperty("body", out _) || item.TryGetProperty("notBefore", out _)) draft = SaveDraft(w, item);
            }
            else
            {
                var candidates = w.Drafts.Where(d => d.CampaignId == campaign.Id && d.ContactId == contact.Id).ToArray();
                if (candidates.Length > 1) throw new DomainError("This contact has multiple campaign drafts. Select an exact draft ID and version.", 409);
                draft = candidates.SingleOrDefault();
                if (draft is not null)
                {
                    if (!seen.Add(draft.Id)) throw new DomainError("Select each draft only once.");
                    var input = JsonSerializer.SerializeToElement(new { id = draft.Id, version = draft.Version,
                        subject = Rules.Text(item, "subject", 300, draft.Subject), body = Rules.Text(item, "body", 30000, draft.Body),
                        notBefore = item.TryGetProperty("notBefore", out var date) ? date : JsonSerializer.SerializeToElement(draft.NotBefore) });
                    // Content changes require a current explicit draft version; identical retry payloads are idempotent.
                    var subject = Rules.Text(item, "subject", 300, draft.Subject); var body = Rules.Text(item, "body", 30000, draft.Body);
                    var newSchedule = Schedule(item, draft.NotBefore);
                    if (subject != draft.Subject || body != draft.Body || newSchedule != draft.NotBefore)
                    {
                        Rules.Version(draft, item); draft = SaveDraft(w, input); changed = true;
                    }
                }
                else
                {
                    var subject = Rules.Header(Rules.Text(item, "subject", 300)); var body = Rules.Text(item, "body", 30000);
                    var thread = new Conversation { ContactId = contact.Id, CampaignId = campaign.Id, Subject = subject.Length == 0 ? campaign.Name : subject }; w.Threads.Add(thread);
                    draft = new() { ContactId = contact.Id, CampaignId = campaign.Id, ThreadId = thread.Id, To = contact.Email, Subject = subject,
                        Body = body, NotBefore = Schedule(item, null), ContextVersion = thread.Version, Origin = "Campaign preparation" };
                    w.Drafts.Add(draft); seen.Add(draft.Id); changed = true;
                }
            }
            if (!campaign.ContactIds.Contains(contact.Id)) { campaign.ContactIds = [.. campaign.ContactIds, contact.Id]; changed = true; }
            output.Add(draft);
        }
        ValidateMembers(w, campaign.ContactIds); campaign.Audience = [.. campaign.ContactIds];
        if (changed) campaign.Version++;
        return new { campaign, drafts = output.ToArray() };
    }

    private static string[] ContactBlockers(Contact c)
    {
        var result = new List<string>();
        if (c.Email.Length == 0) result.Add("manual_route");
        if (c.RouteHold) result.Add("email_route_hold");
        if (c.EvidenceHold) result.Add("conflicting_evidence");
        if (c.Suppressed) result.Add("suppressed");
        if (c.AddressStatus == "Invalid") result.Add("invalid_address");
        if (c.OutreachAuthorization == "Unreviewed") result.Add("owner_review_required");
        if (c.OutreachAuthorization == "Declined") result.Add("authorization_declined");
        if (c.SubmissionPreference == "NoPitches") result.Add("submission_restriction");
        if (c.SubmissionPreference == "OptInOnly" && c.ContactBasis != "OptedIn") result.Add("opt_in_required");
        return result.ToArray();
    }
    private static string BlockerStep(string code) => code switch {
        "manual_route" => "Use the recorded manual route. No email destination.",
        "email_route_hold" => "Inspect the held email source before outreach.",
        "conflicting_evidence" => "Resolve contradictory evidence before outreach.",
        "suppressed" => "Respect suppression; only the owner can review whether it should be lifted.",
        "invalid_address" => "Correct and review the recipient address.",
        "owner_review_required" => "Review the contact evidence and make an explicit owner outreach decision.",
        "authorization_declined" => "The owner declined outreach; a new owner review is required to change that decision.",
        "submission_restriction" => "This contact does not accept pitches. Do not release outreach.",
        "opt_in_required" => "Record the owner's opt-in finding and evidence for this restricted contact.",
        "missing_draft" => "Attach an existing personalized draft by ID or prepare a draft for this contact.",
        "incomplete_draft" => "Complete the subject and body before approving the draft.",
        "stale_context" => "Refresh the recipient or conversation and review the current draft.",
        "stale_approval" => "The sender, recipient, policy or context changed. The owner must approve this draft again with the current delivery settings.",
        "draft_approval_required" => "The owner must approve the current draft version.",
        "cancelled_draft" => "Edit the cancelled draft or prepare another draft if outreach is still intended.",
        "unknown_submission" => "Inspect the original mailbox before creating any replacement; submission was not confirmed.",
        _ => "Review the campaign status before proceeding."
    };

    private object Status(Workspace w, string campaignId)
    {
        var campaign = Rules.Find(w.Campaigns, campaignId); var drafts = w.Drafts.Where(d => d.CampaignId == campaign.Id).ToArray();
        var members = campaign.ContactIds.Select(id => {
            var contact = Rules.Find(w.Contacts, id); var selected = drafts.Where(d => d.ContactId == id).ToArray();
            var blockers = ContactBlockers(contact).ToList();
        if (selected.Length == 0) blockers.Add("missing_draft");
            foreach (var draft in selected.Where(d => d.State is not ("Sent" or "Captured" or "Queued" or "Sending")))
            {
                if (draft.State == "Unknown") { blockers.Add("unknown_submission"); continue; }
                if (draft.State == "Cancelled") { blockers.Add("cancelled_draft"); continue; }
                if (draft.Subject.Length == 0 || draft.Body.Length == 0 || draft.Subject.Contains("{{") || draft.Body.Contains("{{")) blockers.Add("incomplete_draft");
                if (draft.To != contact.Email || draft.ContextVersion != Rules.Find(w.Threads, draft.ThreadId).Version) blockers.Add("stale_context");
                if (draft.State != "Approved") blockers.Add("draft_approval_required");
                else if (draft.ApprovedHash != Fingerprint(w, draft)) blockers.Add("stale_approval");
            }
            var codes = blockers.Distinct().ToArray();
            return new { contactId = id, contact.Name, contact.Email, draftIds = selected.Select(d => d.Id).ToArray(), blockers = codes,
                nextSteps = codes.Select(BlockerStep).ToArray(), warnings = contact.AddressStatus == "Unverified" ? new[] { "Address verification has not been recorded; this is distinct from the owner's outreach decision." } : [] };
        }).ToArray();
        var totals = members.SelectMany(m => m.blockers).GroupBy(code => code).Select(g => new { code = g.Key, count = g.Count(), message = BlockerStep(g.Key) }).ToArray();
        var nextSteps = totals.Select(b => b.message).ToList();
        if (campaign.ContactIds.Length == 0) nextSteps.Add("Add contacts to the campaign or attach exact existing draft IDs.");
        if (drafts.Any(d => d.State == "Approved") && totals.Length == 0) nextSteps.Add("The owner can explicitly release the approved draft versions. Approval alone does not send.");
        return new { campaign.Id, campaign.Name, campaign.State, campaign.Version, campaign.ContactIds, campaign.FolderId, campaign.ReleasedAt,
            recipients = campaign.ContactIds.Length, drafts = drafts.GroupBy(d => d.State).ToDictionary(g => g.Key, g => g.Count()),
            inboundReplies = w.Messages.Count(m => m.Direction == "Inbound" && w.Threads.Any(t => t.Id == m.ThreadId && t.CampaignId == campaign.Id)),
            deliveries = w.Deliveries.Where(x => drafts.Any(d => d.Id == x.DraftId)).ToArray(), members, blockers = totals,
            nextSteps = nextSteps.Distinct().ToArray(), canEditMembership = !Rules.MembershipLocked(w, campaign),
            transport = new { mode = mail.LiveSending ? "Smtp" : "Capture", sender = mail.From, liveSendingEnabled = mail.LiveSending } };
    }
}
