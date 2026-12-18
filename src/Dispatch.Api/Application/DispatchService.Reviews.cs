using System.Text.Json;
using Dispatch.Domain;
using Dispatch.Persistence;

namespace Dispatch.Application;

public sealed partial class DispatchService
{
    private static readonly string[] AddressStatuses = ["Unverified", "Verified", "Invalid"];
    private static readonly string[] SubmissionPreferences = ["Unknown", "OpenToPitches", "OptInOnly", "NoPitches"];
    private static readonly string[] OutreachAuthorizations = ["Unreviewed", "Approved", "Declined"];

    private static string Choice(JsonElement input, string name, string[] choices, string fallback)
    {
        var value = Rules.Text(input, name, 80, fallback);
        return choices.Contains(value) ? value : throw new DomainError($"Choose a valid {name}: {string.Join(", ", choices)}.");
    }

    private static Contact UpsertContact(Workspace w, JsonElement p, Access a)
    {
        var id = Rules.Text(p, "id");
        var c = id.Length > 0 ? Rules.Find(w.Contacts, id) : null;
        var url = Rules.Text(p, "channelUrl", 2000);
        if (url.Length > 0) url = WebUrl(url);
        var channel = w.CreatorChannels.FirstOrDefault(x => x.Url == url);
        if (channel != null)
        {
            if (c != null && c.Id != channel.ContactId) throw new DomainError("Channel belongs to another creator.", 409);
            c = Rules.Find(w.Contacts, channel.ContactId);
        }
        var email = Rules.Text(p, "email", 254, c?.Email ?? "");
        if (email.Length > 0)
        {
            email = Rules.Email(email);
            var match = w.Contacts.SingleOrDefault(x => x.Email == email);
            if (c == null && match != null && url.Length > 0)
                throw new DomainError("Shared address. Verify the creator before adding another channel.", 409);
            c ??= match;
        }
        else if (c == null && url.Length == 0 || c?.Email.Length > 0)
            throw new DomainError("Provide an email or a canonical channelUrl and platform. Existing email cannot be removed.");
        var created = c is null;
        c ??= new Contact();
        if (!created) Rules.Version(c, p);
        var before = JsonSerializer.Serialize(c, DispatchStore.Json);
        var policyBefore = Rules.PolicyFingerprint(c);
        var oldBasis = c.ContactBasis; var oldBasisNote = c.BasisNote;
        if (!created && c.Email != email)
        {
            if (c.Suppressed || c.EvidenceHold || c.RouteHold) throw new DomainError("This address is suppressed or on hold. Resolve the outstanding restriction before changing it.", 409);
            if (!a.Owner && (c.OutreachAuthorization != "Unreviewed" || c.ReviewedAt is not null || c.ReviewEvidence.Count > 0))
                throw new DomainError("An agent cannot replace the address on an owner-reviewed contact. Propose a correction for owner review.", 403);
            if (c.Email.Length > 0)
                Rules.Audit(w, a.Actor, "previous_email:" + c.Email, c.Id);
            c.RouteHold = w.ContactRoutes.Any(r => r.ContactId == c.Id && r.Kind == "Email" && r.Destination == email && r.Status != "Observed");
            c.AddressStatus = "Unverified"; c.OutreachAuthorization = "Unreviewed"; c.ReviewedAt = null; c.ReviewedBy = null;
            c.ContactBasis = "Unknown";
            c.BasisNote = c.ReviewNote = c.SubmissionRestrictions = "";
            c.SubmissionPreference = "Unknown";
            c.ReviewEvidence.Clear();
        }
        if (email.Length > 0 && w.Contacts.Any(x => x.Id != c.Id && x.Email.Equals(email, StringComparison.OrdinalIgnoreCase))) throw new DomainError("That email belongs to another contact.", 409);
        if (email.Length > 0 && (created || c.Email != email) && InboxRouting.PendingOptOut(w, email))
        {
            c.Suppressed = true;
            c.SuppressionReason = "An earlier message awaiting routing contains a possible opt-out.";
        }
        c.Email = email; c.Name = Rules.Text(p, "name", 160, c.Name);
        if (c.Name.Length == 0) throw new DomainError("name is required.");
        c.Language = Rules.Text(p, "language", 40, c.Language); c.Region = Rules.Text(p, "region", 80, c.Region);
        if (p.TryGetProperty("tags", out _)) c.Tags = Rules.Strings(p, "tags");
        if (p.TryGetProperty("genres", out _)) c.Genres = Rules.Strings(p, "genres");
        c.Summary = Rules.Text(p, "summary", 6000, c.Summary);
        c.RelationshipNotes = Rules.Text(p, "relationshipNotes", 6000, c.RelationshipNotes);
        if (p.TryGetProperty("sources", out _)) c.Sources = Rules.Strings(p, "sources", 20, 2000);
        foreach (var source in c.Sources) ValidateSource(source);
        // Profile imports never overwrite reviewed facts, suppression, restrictions or owner evidence.
        // Recording a contact basis does not verify an address.
        if (a.Owner && p.TryGetProperty("contactBasis", out _)) ApplyContactBasis(c, p);
        var basisChanged = a.Owner && (oldBasis != c.ContactBasis || oldBasisNote != c.BasisNote) && p.TryGetProperty("contactBasis", out _);
        if (basisChanged) { c.ReviewedBy = a.Actor; c.ReviewedAt = DateTimeOffset.UtcNow; }
        if (created) w.Contacts.Add(c);
        else FinishContactChange(w, c, before, policyBefore);
        if (url.Length > 0 && channel == null)
            w.CreatorChannels.Add(new() { ContactId = c.Id, Url = url, Platform = Rules.Required(p, "platform", 80), Language = c.Language });
        if (basisChanged) RecordReview(w, c, a);
        return c;
    }

    private static void ApplyContactBasis(Contact c, JsonElement p, bool force = false)
    {
        var basis = Choice(p, "contactBasis", ["Unknown", "Invited", "OptedIn", "ExistingRelationship"], c.ContactBasis);
        var note = Rules.Text(p, "basisNote", 2000, c.BasisNote);
        if (basis != "Unknown" && note.Length == 0) throw new DomainError("Record the invitation, permission or relationship evidence before authorizing outreach.");
        if (!force && basis == c.ContactBasis && note == c.BasisNote) return;
        c.ContactBasis = basis; c.BasisNote = note;
        c.OutreachAuthorization = basis == "Unknown" ? "Unreviewed" : "Approved";
        c.ReviewNote = note;
    }

    private static void FinishContactChange(Workspace w, Contact c, string before, string policyBefore)
    {
        if (policyBefore != Rules.PolicyFingerprint(c))
        {
            if (w.Drafts.Any(d => d.ContactId == c.Id && d.State == "Sending")) throw new DomainError("Wait for the in-flight send before changing recipient details or outreach policy.", 409);
            c.PolicyVersion++;
            foreach (var draft in w.Drafts.Where(d => d.ContactId == c.Id)) Rules.Invalidate(w, draft);
        }
        if (before != JsonSerializer.Serialize(c, DispatchStore.Json)) c.Version++;
        foreach (var pending in w.ContactReviewProposals.Where(p => p.ContactId == c.Id && p.Status == "Pending" && p.Email != c.Email))
            pending.Status = "Superseded";
    }

    private static Contact ContactPolicy(Workspace w, JsonElement p, Access a)
    {
        Owner(a); var c = Rules.Find(w.Contacts, Rules.Required(p, "id")); Rules.Version(c, p);
        var before = JsonSerializer.Serialize(c, DispatchStore.Json); var policyBefore = Rules.PolicyFingerprint(c);
        ApplyContactBasis(c, p, p.TryGetProperty("contactBasis", out _)); c.Suppressed = Rules.Flag(p, "suppressed", c.Suppressed);
        c.SuppressionReason = Rules.Text(p, "suppressionReason", 2000, c.SuppressionReason);
        c.ReviewedAt = DateTimeOffset.UtcNow; c.ReviewedBy = a.Actor;
        FinishContactChange(w, c, before, policyBefore); RecordReview(w, c, a); return c;
    }

    private static List<ReviewEvidence> Evidence(JsonElement input, string name, List<ReviewEvidence>? fallback = null)
    {
        if (!input.TryGetProperty(name, out var values)) return fallback is null ? [] : [.. fallback];
        if (values.ValueKind != JsonValueKind.Array || values.GetArrayLength() > 20) throw new DomainError($"{name} must contain at most 20 evidence items.");
        return values.EnumerateArray().Select(item => {
            var url = Rules.Text(item, "url", 2000); var note = Rules.Text(item, "note", 3000);
            if (url.Length == 0 && note.Length == 0) throw new DomainError("Each evidence item needs a source URL or a factual note.");
            if (url.Length > 0) ValidateSource(url);
            return new ReviewEvidence(url, note);
        }).Distinct().ToList();
    }
    private static void ValidateSource(string source)
    {
        if (!Uri.TryCreate(source, UriKind.Absolute, out var url) || url.Scheme is not ("https" or "http") || url.UserInfo.Length > 0)
            throw new DomainError("Source references must be http(s) URLs without credentials.");
    }

    private static ContactReviewProposal ProposeContactReview(Workspace w, JsonElement p, Access a)
    {
        var c = Rules.Find(w.Contacts, Rules.Required(p, "contactId")); Rules.Version(c, p);
        if (p.TryGetProperty("outreachAuthorization", out _) || p.TryGetProperty("suppressed", out _))
            throw new DomainError("A proposal records factual evidence. Outreach authorization and suppression belong to the owner.", 403);
        var proposal = new ContactReviewProposal {
            ContactId = c.Id, ContactVersion = c.Version, Email = c.Email,
            AddressStatus = Choice(p, "addressStatus", AddressStatuses, "Unverified"),
            SubmissionPreference = Choice(p, "submissionPreference", SubmissionPreferences, "Unknown"),
            SubmissionRestrictions = Rules.Text(p, "submissionRestrictions", 3000),
            Evidence = Evidence(p, "evidence"), Summary = Rules.Text(p, "summary", 6000), ProposedBy = a.Actor
        };
        if (proposal.Evidence.Count == 0 && proposal.Summary.Length == 0) throw new DomainError("Provide evidence or a factual research summary for the owner to review.");
        var prior = w.ContactReviewProposals.LastOrDefault(x => x.ContactId == c.Id &&
            x.Status == "Pending" && x.Email == proposal.Email && x.AddressStatus == proposal.AddressStatus && x.SubmissionPreference == proposal.SubmissionPreference &&
            x.SubmissionRestrictions == proposal.SubmissionRestrictions && x.Summary == proposal.Summary && x.Evidence.SequenceEqual(proposal.Evidence));
        if (prior is not null) return prior;
        var pending = w.ContactReviewProposals.Where(x => x.ContactId == c.Id && x.Status == "Pending").ToArray();
        if (pending.Any(x => x.Restrictive && (x.AddressStatus != proposal.AddressStatus ||
            x.SubmissionPreference != proposal.SubmissionPreference || x.SubmissionRestrictions != proposal.SubmissionRestrictions)))
            throw new DomainError("Resolve the conflicting restriction in contact review before replacing this evidence.", 409);
        foreach (var old in pending) { old.Status = "Superseded"; old.Version++; }
        if (proposal.Restrictive)
        {
            c.EvidenceHold = true;
            c.PolicyVersion++;
            foreach (var draft in w.Drafts.Where(x => x.ContactId == c.Id)) Rules.Invalidate(w, draft);
        }
        w.ContactReviewProposals.Add(proposal); return proposal;
    }

    private static Contact ReviewContact(Workspace w, JsonElement p, Access a, bool bulk = false)
    {
        Owner(a); var c = Rules.Find(w.Contacts, Rules.Required(p, "id")); Rules.Version(c, p);
        var before = JsonSerializer.Serialize(c, DispatchStore.Json); var policyBefore = Rules.PolicyFingerprint(c);
        if (bulk && (Rules.Flag(p, "rejectProposal") ||
            c.Suppressed && !Rules.Flag(p, "suppressed", true) ||
            c.AddressStatus == "Invalid" && Rules.Text(p,"addressStatus",80,c.AddressStatus) != c.AddressStatus ||
            c.SubmissionPreference is "NoPitches" or "OptInOnly" && Rules.Text(p,"submissionPreference",80,c.SubmissionPreference) != c.SubmissionPreference ||
            c.SubmissionRestrictions.Length > 0 && Rules.Text(p,"submissionRestrictions",3000,c.SubmissionRestrictions) != c.SubmissionRestrictions))
            throw new DomainError("Review this restriction individually before lifting it.",409);
        var proposalId = Rules.Text(p, "proposalId");
        var proposal = proposalId.Length == 0 ? null : Rules.Find(w.ContactReviewProposals, proposalId);
        if (proposal is not null && (proposal.ContactId != c.Id || proposal.Email != c.Email || proposal.Status != "Pending"))
            throw new DomainError("This proposal was researched against an older contact version or was already reviewed. Inspect the current facts and request a fresh proposal or review manually.", 409);
        if (c.EvidenceHold && proposal == null)
            throw new DomainError("Inspect the conflicting proposal before reviewing this address.", 409);
        if (proposal?.Restrictive == true && !Rules.Flag(p, "rejectProposal") &&
            (proposal.SubmissionPreference != Rules.Text(p,"submissionPreference",80,c.SubmissionPreference) ||
             proposal.SubmissionRestrictions != Rules.Text(p,"submissionRestrictions",3000,c.SubmissionRestrictions) ||
             proposal.AddressStatus == "Invalid" && Rules.Text(p,"addressStatus",80,c.AddressStatus) != "Invalid"))
            throw new DomainError("Apply the proposed restriction or explicitly reject the proposal.", 409);
        c.AddressStatus = Choice(p, "addressStatus", AddressStatuses, c.AddressStatus);
        c.SubmissionPreference = Choice(p, "submissionPreference", SubmissionPreferences, c.SubmissionPreference);
        c.OutreachAuthorization = Choice(p, "outreachAuthorization", OutreachAuthorizations, c.OutreachAuthorization);
        c.SubmissionRestrictions = Rules.Text(p, "submissionRestrictions", 3000, c.SubmissionRestrictions);
        c.ReviewEvidence = Evidence(p, "reviewEvidence", c.ReviewEvidence);
        c.ReviewNote = Rules.Text(p, "reviewNote", 4000, c.ReviewNote);
        c.ContactBasis = Choice(p, "contactBasis", ["Unknown", "Invited", "OptedIn", "ExistingRelationship"], c.ContactBasis);
        c.Suppressed = Rules.Flag(p, "suppressed", c.Suppressed);
        c.SuppressionReason = Rules.Text(p, "suppressionReason", 2000, c.SuppressionReason);
        if ((c.AddressStatus == "Verified" || c.SubmissionPreference != "Unknown") && c.ReviewEvidence.Count == 0 && c.ReviewNote.Length == 0)
            throw new DomainError("Record evidence for the address verification or submission preference.");
        if (c.OutreachAuthorization == "Approved")
        {
            if (c.AddressStatus == "Invalid" || c.SubmissionPreference == "NoPitches") throw new DomainError("An invalid address or a no-pitches restriction cannot be authorized for outreach.");
            if (c.SubmissionPreference == "OptInOnly" && c.ContactBasis != "OptedIn") throw new DomainError("This contact accepts opted-in communication only. Record the owner's explicit opt-in finding before authorizing outreach.");
            if (c.ReviewNote.Length == 0 && c.ReviewEvidence.Count == 0) throw new DomainError("Record the owner's reason or supporting evidence before authorizing outreach.");
        }
        c.ReviewedBy = a.Actor; c.ReviewedAt = DateTimeOffset.UtcNow;
        FinishContactChange(w, c, before, policyBefore);
        if (proposal is not null)
        {
            proposal.Status = Rules.Flag(p, "rejectProposal") ? "Rejected" : "Accepted";
            proposal.Version++; proposal.ReviewedBy = a.Actor; proposal.ReviewedAt = DateTimeOffset.UtcNow;
        }
        foreach (var old in w.ContactReviewProposals.Where(x => x.ContactId == c.Id && x.Status == "Pending"))
            old.Status = "Superseded";
        c.EvidenceHold = false;
        RecordReview(w, c, a); return c;
    }

    private static void RecordReview(Workspace w, Contact contact, Access access) => w.ContactReviewHistory.Add(new(contact.Id, access.Actor, DateTimeOffset.UtcNow,
        JsonSerializer.SerializeToElement(new { contact.Email, contact.Version, contact.AddressStatus, contact.SubmissionPreference, contact.SubmissionRestrictions,
            contact.OutreachAuthorization, contact.ContactBasis, contact.ReviewEvidence, contact.ReviewNote, contact.Suppressed, contact.SuppressionReason }, DispatchStore.Json)));

    private static object ContactContext(Workspace w, string contactId)
    {
        var contact = Rules.Find(w.Contacts, contactId);
        return new { contact, reviewProposals = w.ContactReviewProposals.Where(p => p.ContactId == contact.Id).ToArray(),
            reviewHistory = w.ContactReviewHistory.Where(h => h.ContactId == contact.Id).ToArray(),
            threads = w.Threads.Where(t => t.ContactId == contact.Id).OrderByDescending(t => t.UpdatedAt).Take(100).ToArray(),
            drafts = w.Drafts.Where(d => d.ContactId == contact.Id).ToArray(),
            campaigns = w.Campaigns.Where(c => c.ContactIds.Contains(contact.Id) || w.Drafts.Any(d => d.ContactId == contact.Id && d.CampaignId == c.Id))
                .Select(c => new { c.Id, c.Name, c.State, c.FolderId }).ToArray(),
            nextSteps = ContactBlockers(contact).Select(BlockerStep).ToArray(),
            coverage = new { contactOnly = true, messagesIncluded = false, detailTool = "get_context" } };
    }
}
