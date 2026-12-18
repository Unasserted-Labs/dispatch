using Dispatch.Domain;
using System.Text.Json;

namespace Dispatch.Application;

public sealed partial class DispatchService
{
    private static object Decisions(Workspace w, JsonElement p, Access actor)
    {
        var campaign = Rules.Find(w.Campaigns, Rules.Required(p, "campaignId"));
        var history = w.SelectionHistory.Where(x => x.CampaignId == campaign.Id).ToLookup(x => x.ContactId);
        var proposals = w.ContactReviewProposals.Where(x => x.Status == "Pending").ToLookup(x => x.ContactId);
        var routes = w.ContactRoutes.ToLookup(x => x.ContactId);
        var contacts = w.Contacts.ToDictionary(x => x.Id);
        var rows = campaign.ContactIds.Union(history.Where(g => g.Last().Choice is "Reserve" or "Declined").Select(g => g.Key))
            .Select(id => {
                var c = contacts[id];
                var decision = history[id].LastOrDefault();
                var proposal = proposals[id].LastOrDefault(x => x.Email == c.Email);
                var changes = new Dictionary<string, object>();
                void Compare(string field, string current, string proposed)
                {
                    if (current != proposed) changes[field] = new { current, proposed };
                }
                var prior = w.Audit.LastOrDefault(x => x.EntityId == id && x.Action.StartsWith("previous_email:", StringComparison.Ordinal));
                if (prior != null && c.ReviewedAt == null) Compare("email", prior.Action["previous_email:".Length..], c.Email);
                if (proposal != null)
                {
                    Compare("addressStatus", c.AddressStatus, proposal.AddressStatus);
                    Compare("submissionPreference", c.SubmissionPreference, proposal.SubmissionPreference);
                    Compare("submissionRestrictions", c.SubmissionRestrictions, proposal.SubmissionRestrictions);
                }
                var route = c.Email.Length > 0 ? "Email" : routes[id].Any(r => r.Status == "Observed") ? "Manual" : "Unresolved";
                return new { c.Id, c.Name, c.Language, route, choice = decision?.Choice ?? "Candidate",
                    changed = history[id].Skip(1).Any(), pending = proposal != null, changes,
                    held = c.RouteHold || c.EvidenceHold || c.Suppressed || c.AddressStatus == "Invalid" || c.SubmissionPreference == "NoPitches",
                    uncertain = routes[id].Any(r => r.Status == "Uncertain"), eligible = Rules.Eligible(c) };
            }).ToArray();
        var selected = rows.Where(x => x.choice == "Selected").ToArray();
        var filter = Choice(p, "route", ["All","Email","Manual","Unresolved"], "All");
        var filtered = rows.Where(x => filter == "All" || x.route == filter).ToArray();
        var page = filtered.OrderByDescending(x => x.held || x.uncertain || x.route == "Unresolved")
            .ThenByDescending(x => x.changes.ContainsKey("email")).ThenByDescending(x => x.pending).Skip(Rules.Offset(p)).Take(25).ToArray();
        var editable = !Rules.MembershipLocked(w, campaign);
        return new {
            campaign.Id, campaign.Version, members = campaign.ContactIds.Length, selected = selected.Length,
            emailSelected = selected.Count(x => x.route == "Email"), manualSelected = selected.Count(x => x.route == "Manual"),
            filteredSelected = filtered.Count(x => x.choice == "Selected"), filteredRows = filtered.Length,
            reserves = rows.Count(x => x.choice == "Reserve"), declined = rows.Count(x => x.choice == "Declined"),
            candidates = rows.Count(x => x.choice == "Candidate"), changed = rows.Count(x => x.changed), changedEvidence = rows.Count(x => x.changes.Count > 0),
            byLanguage = selected.GroupBy(x => x.Language).Select(g => new { language = g.Key, count = g.Count() }),
            pending = rows.Count(x => x.pending), holds = rows.Count(x => x.held),
            uncertain = rows.Count(x => x.uncertain), unresolved = rows.Count(x => x.route == "Unresolved"),
            permitted = new { select = editable && CanSelect(campaign, actor), delegateSelection = editable && actor.Owner,
                reviewContact = actor.Owner, editMembers = editable && actor.CanWrite },
            rows = Rules.Flag(p, "includeRows") ? page : null,
            evidence = Rules.Flag(p, "includeEvidence") ? page.Select(x => new { x.Id, decisions = history[x.Id],
                proposals = proposals[x.Id], routes = routes[x.Id], contacts[x.Id].Sources }) : null
        };
    }
}
