using Dispatch.Domain;
using System.Text.Json;

namespace Dispatch.Application;

public sealed partial class DispatchService
{
    private Campaign DelegateSelection(Workspace w, JsonElement p, Access actor)
    {
        Owner(actor);
        var campaign = Rules.Find(w.Campaigns, Rules.Required(p, "campaignId"));
        Rules.Version(campaign, p);
        EditableMembership(w, campaign);
        var id = NullableId(p, "grantId");
        if (id != null && !store.Get<List<Grant>>("grants", []).Any(g =>
            g.Id == id && g.WorkspaceId == w.Id && g.CanWrite && !g.Revoked))
            throw new DomainError("Choose an active preparation connection for this workspace.");
        campaign.SelectionGrantId = id;
        campaign.Version++;
        Rules.Audit(w, actor.Actor, id == null ? "selection_revoked" : "selection_delegated:" + id, campaign.Id);
        return campaign;
    }

    private static bool CanSelect(Campaign campaign, Access actor) =>
        actor.Owner || actor.CanWrite && actor.GrantId != null && campaign.SelectionGrantId == actor.GrantId;

    private static object SelectCreators(Workspace w, JsonElement p, Access actor)
    {
        var campaign = Rules.Find(w.Campaigns, Rules.Required(p, "campaignId"));
        if (!CanSelect(campaign, actor))
            throw new DomainError("The owner must delegate creator selection for this campaign to this connection.",403);
        Rules.Version(campaign,p);
        EditableMembership(w,campaign);
        var seen = new HashSet<string>();
        var changed = 0;
        var members = campaign.ContactIds.ToList();
        Batch(p, row => {
            var contact = Rules.Find(w.Contacts, Rules.Required(row,"contactId"));
            if (!seen.Add(contact.Id)) throw new DomainError("Choose each creator once.");
            var choice = Choice(row,"choice",["Candidate","Selected","Reserve","Declined"],"");
            var reason = Rules.Required(row,"reason",1500);
            var evidence = Rules.Strings(row,"evidence",10,2000);
            foreach (var url in evidence) ValidateSource(url);
            var old = w.Decision(campaign.Id,contact.Id);
            if (old != null && old.Choice == choice && old.Reason == reason && old.Evidence.SequenceEqual(evidence)) return false;
            if (choice is "Selected" or "Candidate")
            {
                if (!members.Contains(contact.Id)) members.Add(contact.Id);
            }
            else
            {
                if (w.Drafts.Any(x => x.CampaignId == campaign.Id && x.ContactId == contact.Id))
                    throw new DomainError("Detach existing drafts before moving a member out of the campaign.",409);
                members.Remove(contact.Id);
            }
            if (choice == "Selected" && !actor.Owner && evidence.Length == 0)
                throw new DomainError("Cite at least one evidence URL for a delegated selection.");
            w.SelectionHistory.Add(new() { CampaignId = campaign.Id, ContactId = contact.Id, Choice = choice,
                Reason = reason, Evidence = evidence, Actor = actor.Actor, GrantId = actor.GrantId });
            changed++;
            return true;
        });
        ValidateMembers(w, members.ToArray());
        if (changed > 0)
        {
            campaign.ContactIds = members.ToArray();
            campaign.Audience = [.. campaign.ContactIds];
            campaign.Version++;
        }
        return new { campaign.Id, campaign.Version, changed, members = members.Count };
    }
}
