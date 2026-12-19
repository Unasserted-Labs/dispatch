using Dispatch.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Dispatch.Api.Persistence.Migrations;

[DbContext(typeof(DispatchDbContext))]
[Migration("20261218062000_RepairProposals")]
public sealed class RepairProposals : Migration
{
    protected override void Up(MigrationBuilder builder)
    {
        // Preserve history and owner findings. A tag edit alone never expires a proposal.
        builder.Sql("""
            UPDATE ContactReviewProposals AS p SET Status = 'Superseded', Version = Version + 1
            WHERE p.Status = 'Pending' AND EXISTS (
                SELECT 1 FROM Contacts c WHERE c.WorkspaceId = p.WorkspaceId AND c.Id = p.ContactId
                AND (c.Email <> p.Email OR (c.ReviewedAt IS NOT NULL
                    AND julianday(c.ReviewedAt) >= julianday(p.ProposedAt) AND c.Version > p.ContactVersion))
            );
            """);
        // Prefer prohibitions over later positive research, then keep the newest for equal risk.
        builder.Sql("""
            WITH ranked AS (
                SELECT RowId, row_number() OVER (
                    PARTITION BY WorkspaceId, ContactId, Email
                    ORDER BY CASE
                        WHEN SubmissionPreference = 'NoPitches' THEN 3
                        WHEN AddressStatus = 'Invalid' THEN 2
                        WHEN SubmissionPreference = 'OptInOnly' OR length(SubmissionRestrictions) > 0 THEN 1
                        ELSE 0 END DESC, RowId DESC
                ) AS position FROM ContactReviewProposals WHERE Status = 'Pending'
            )
            UPDATE ContactReviewProposals SET Status = 'Superseded', Version = Version + 1
            WHERE RowId IN (SELECT RowId FROM ranked WHERE position > 1);
            """);
        builder.Sql("""
            UPDATE Contacts AS c SET PolicyVersion = PolicyVersion + 1
            WHERE EXISTS (SELECT 1 FROM ContactReviewProposals p
                WHERE p.WorkspaceId = c.WorkspaceId AND p.ContactId = c.Id AND p.Status = 'Pending'
                AND (p.AddressStatus = 'Invalid' OR p.SubmissionPreference IN ('NoPitches','OptInOnly')
                     OR length(p.SubmissionRestrictions) > 0));
            """);
    }

    protected override void Down(MigrationBuilder builder) =>
        throw new NotSupportedException("Restore the verified pre-upgrade backup to recover prior proposal states.");
}
