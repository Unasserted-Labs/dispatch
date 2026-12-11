using Dispatch.Domain;

namespace Dispatch.Persistence;

/// <summary>Only explicit legacy relationships are migrated; names and draft text are never used to infer a campaign.</summary>
public static class WorkspaceMigrations
{
    public const int CurrentVersion = 2;

    public static void Upgrade(Workspace workspace, int fromVersion)
    {
        if (fromVersion != 1) throw new InvalidDataException("This workspace needs a newer DISPATCH version. Its data was not changed.");
        foreach (var contact in workspace.Contacts)
        {
            contact.OutreachAuthorization = contact.ContactBasis is "Invited" or "OptedIn" or "ExistingRelationship" ? "Approved" : "Unreviewed";
            contact.AddressStatus = "Unverified"; // The previous permission field never established address verification.
            contact.SubmissionPreference = "Unknown";
            contact.ReviewNote = contact.BasisNote;
            contact.PolicyVersion = 1;
        }
        foreach (var group in workspace.Groups)
        {
            workspace.SavedFilters.Add(new() {
                Id = "legacy-group-" + group.Id, Name = group.Name, Version = group.Version, LegacyGroupId = group.Id,
                TagsAll = [.. group.Tags], Genres = [.. group.Genres], Regions = group.Region.Length == 0 ? [] : [group.Region],
                Languages = group.Language.Length == 0 ? [] : [group.Language], ContactIds = [.. group.ContactIds]
            });
        }
        foreach (var campaign in workspace.Campaigns)
        {
            // Audience, draft.CampaignId and thread.CampaignId are persisted explicit relationships, not name-based guesses.
            campaign.ContactIds = campaign.Audience.Concat(workspace.Drafts.Where(d => d.CampaignId == campaign.Id).Select(d => d.ContactId))
                .Concat(workspace.Threads.Where(t => t.CampaignId == campaign.Id).Select(t => t.ContactId)).Distinct().ToArray();
            campaign.LegacyGroupSelection = campaign.State == "Planning" && campaign.ContactIds.Length == 0 && campaign.GroupId.Length > 0;
        }
        foreach (var draft in workspace.Drafts.Where(d => d.ApprovedHash is not null && d.State is "Approved" or "Queued"))
            draft.ApprovalHashVersion = 1; // Verified against the actual transport before any approval is translated.
        workspace.MigrationNotices.Add("Legacy contact decisions, groups, campaign relationships, drafts and original notes were preserved. Groups are also available as saved filters. Address verification remains unverified unless separately reviewed.");
        if (workspace.Drafts.Any(d => d.CampaignId is null))
            workspace.MigrationNotices.Add("Existing drafts without a campaign remain unassigned. Select their exact draft IDs to attach them; no campaign association was inferred.");
        workspace.SchemaVersion = CurrentVersion;
        Rules.Audit(workspace, "migration", "workspace_schema_1_to_2", workspace.Id);
    }

    public static bool NeedsApprovalUpgrade(Workspace workspace) => workspace.Drafts.Any(d => d.ApprovalHashVersion == 1 && d.State is "Approved" or "Queued");

    public static void UpgradeApprovals(Workspace workspace, string transportIdentity)
    {
        foreach (var draft in workspace.Drafts.Where(d => d.ApprovalHashVersion == 1 && d.State is "Approved" or "Queued"))
        {
            var contact = workspace.Contacts.SingleOrDefault(c => c.Id == draft.ContactId);
            var thread = workspace.Threads.SingleOrDefault(t => t.Id == draft.ThreadId);
            var oldHash = draft.ApprovedHash;
            var valid = contact is not null && thread is not null && Rules.LegacyEligible(contact) && Rules.Eligible(contact) &&
                draft.To == contact.Email && draft.ContextVersion == thread.Version && oldHash == Rules.LegacyApprovalHash(draft, contact, thread, transportIdentity) &&
                workspace.Deliveries.Where(d => d.DraftId == draft.Id && d.State == "Queued").All(d => d.DraftVersion == draft.Version && d.ApprovedHash == oldHash) &&
                (draft.State != "Queued" || workspace.Deliveries.Any(d => d.DraftId == draft.Id && d.State == "Queued"));
            draft.ApprovalHashVersion = 2;
            if (!valid) { Rules.Invalidate(workspace, draft); continue; }
            draft.ApprovedHash = Rules.ApprovalHash(draft, contact!, thread!, transportIdentity);
            foreach (var delivery in workspace.Deliveries.Where(d => d.DraftId == draft.Id && d.State == "Queued"))
            {
                if (delivery.DraftVersion == draft.Version && delivery.ApprovedHash == oldHash) delivery.ApprovedHash = draft.ApprovedHash;
                else { delivery.State = "Cancelled"; delivery.Detail = "Legacy queued approval could not be verified during migration."; }
            }
        }
        Rules.Audit(workspace, "migration", "verified_approval_hash_upgrade", workspace.Id);
    }
}
