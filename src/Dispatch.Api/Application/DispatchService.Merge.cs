using Dispatch.Domain;
using System.Text.Json;

namespace Dispatch.Application;

public sealed partial class DispatchService
{
    private static void PlanningOnly(Workspace w, Campaign campaign)
    {
        EditableMembership(w, campaign);
        if (w.Drafts.Any(d => d.CampaignId == campaign.Id) || w.Threads.Any(t => t.CampaignId == campaign.Id))
            throw new DomainError("Only planning campaigns without drafts or correspondence can be merged or archived.", 409);
    }

    private static Campaign Archive(Workspace w, JsonElement p, Access actor)
    {
        Owner(actor);
        var campaign = Rules.Find(w.Campaigns, Rules.Required(p, "campaignId"));
        Rules.Version(campaign, p);
        PlanningOnly(w, campaign);
        campaign.State = "Archived";
        campaign.SelectionGrantId = null;
        campaign.Version++;
        return campaign;
    }

    private record MergePreview(string SourceId, string TargetId, string[] ContactIds, int Overlap,
        string Instructions, string? ProductId, SelectionDecision[] Decisions, string Digest);

    private static MergePreview MergePlan(Workspace w, JsonElement p)
    {
        var source = Rules.Find(w.Campaigns, Rules.Required(p, "sourceId"));
        var target = Rules.Find(w.Campaigns, Rules.Required(p, "targetId"));
        if (source == target || source.ProductId != null && target.ProductId != null && source.ProductId != target.ProductId)
            throw new DomainError("Choose distinct campaigns for the same product.");
        PlanningOnly(w, source);
        PlanningOnly(w, target);
        var decisions = w.SelectionHistory.Where(x => x.CampaignId == source.Id)
            .GroupBy(x => x.ContactId).Select(g => g.Last()).Where(x => x.Choice != "Candidate").ToArray();
        var members = target.ContactIds.Union(source.ContactIds).ToArray();
        ValidateMembers(w, members);
        foreach (var id in members.Concat(decisions.Select(x => x.ContactId)))
        {
            var left = w.Decision(source.Id, id)?.Choice;
            var right = w.Decision(target.Id, id)?.Choice;
            if (members.Contains(id) && (left is "Reserve" or "Declined" || right is "Reserve" or "Declined") ||
                left is "Reserve" or "Declined" && right is "Reserve" or "Declined" && left != right)
                throw new DomainError($"Resolve the conflicting selection for {id} before merging.", 409);
        }
        var notes = string.Join("\n\n", new[] { target.Instructions, source.Instructions }.Where(x => x.Length > 0).Distinct());
        if (notes.Length > 6000) throw new DomainError("Combined instructions exceed 6000 characters. Edit before merging.");
        var digest = Rules.Hash(JsonSerializer.Serialize(new { source, target, decisions }));
        return new(source.Id, target.Id, members, source.ContactIds.Length + target.ContactIds.Length - members.Length,
            notes, target.ProductId ?? source.ProductId, decisions, digest);
    }

    private static object ApplyMerge(Workspace w, JsonElement p, Access actor)
    {
        Owner(actor);
        var target = Rules.Find(w.Campaigns, Rules.Required(p, "targetId"));
        var source = Rules.Find(w.Campaigns, Rules.Required(p, "sourceId"));
        var digest = Rules.Required(p, "digest", 64);
        var receipt = $"merge:{target.Id}:{digest}";
        if (!w.Audit.Any(x => x.EntityId == source.Id && x.Action == receipt))
        {
            var plan = MergePlan(w, p);
            if (plan.Digest != digest) throw new DomainError("Campaigns changed. Preview again.", 409);
            Archive(w, JsonSerializer.SerializeToElement(new { campaignId = source.Id, version = source.Version }), actor);
            target.ContactIds = plan.ContactIds;
            target.Audience = [.. plan.ContactIds];
            target.Instructions = plan.Instructions;
            target.ProductId = plan.ProductId;
            target.Version++;
            foreach (var row in plan.Decisions.Where(x => w.Decision(target.Id, x.ContactId)?.Choice != x.Choice))
                w.SelectionHistory.Add(new() { CampaignId = target.Id, ContactId = row.ContactId, Choice = row.Choice,
                    Reason = row.Reason, Evidence = row.Evidence, Actor = actor.Actor });
            Rules.Audit(w, actor.Actor, receipt, source.Id);
        }
        return new { target.Id, target.Version, target.ContactIds, members = target.ContactIds.Length, target.Instructions, digest };
    }
}
