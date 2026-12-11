# Existing workspaces and campaign repair

The refactor upgrades workspace documents from schema 1 to schema 2. It preserves contacts, summaries, sources, tags, relationship notes, drafts, message history, delivery history, and audit records. Translation development remains deferred; existing English review text in relationship notes stays exactly where it was stored.

## Automatic migration

The first read of a schema-1 workspace saves its original JSON into `workspace_migrations` in the existing SQLite database, then commits the upgrade transactionally. The backup key is `(workspace_id, from_schema)` and the original text is in `original_document`. Repeating a read does not repeat the migration. Unknown future schema versions are rejected without rewriting the document. The normal whole-data-directory backup remains the way to preserve an installation, including credential protection keys and captured mail.

| Existing data | Result |
|---|---|
| Contacts and source/research/relationship notes | Preserved, including unknown extension fields. |
| Existing owner-reviewed contact basis | Preserved as the existing outreach authorization decision. |
| Address verification | Remains `Unverified`; the old basis field did not establish this fact. |
| Groups | Retained for compatibility and copied into optional saved filters. |
| Campaign audience and explicit draft/thread campaign links | Used to establish explicit membership. |
| Draft with no campaign link | Remains unassigned until someone selects its exact ID for attachment. |
| Message content, schedule, and sender binding | Preserved. Migration creates no new approval or release. |
| Valid legacy approved/queued draft | Its old hash is checked against the actual recipient, context, and transport before translating to the new hash format. |
| Invalid/stale legacy approval | Revoked; an unsafe queued message is not released. |
| Already released campaign | Keeps its protected membership. Missing historical timestamps are not invented. |

The new approval hash tracks material contact policy separately from general record version. A tag change or unrelated note edit therefore no longer undoes message review. Identity, reviewed restrictions/evidence, authorization, message content, schedule, conversation context, or sending identity changes still require renewed review.

## The reported 35-contact campaign

The reported state was 35 researched contacts, 35 personalized individual drafts, 26 internal English review copies in relationship notes, 20 groups, and a campaign still targeting the original six-contact subset with zero attached drafts.

Code migration alone cannot infer which unassigned drafts belong to which campaign. The repair path deliberately requires explicit recipient and draft IDs. It never uses a matching campaign name, body text, language, or group label as proof of membership.

In the UI:

1. Filter/select the intended contacts in **Contacts**, then choose **Add to campaign** and select the intended campaign.
2. Open the campaign and attach the existing drafts for those recipients. Inspect the displayed recipient, subject, and draft before selecting it.
3. Verify that the campaign contains the intended contacts and personalized drafts. Open **Review** to see evidence, notes, and the message together.
4. Keep drafts unapproved and unscheduled until you explicitly decide otherwise. Attachment itself neither approves nor sends.

For an agent, use the same workspace-scoped operations:

1. `search_contacts` / `list_contacts`: retrieve the intended recipients and confirm sources and addresses.
2. `list_campaigns`: select the exact campaign ID and current version.
3. `list_drafts`: inspect each existing draft, contact ID, thread, current version, and state.
4. `add_campaign_contacts`: add explicit contact IDs, preserving any intended existing membership.
5. `upsert_campaign_drafts`: attach the exact drafts using their current versions.
6. `get_campaign_status`: verify membership, draft counts, blockers, and that nothing was released.

An explicit attachment payload is:

```json
{
  "campaignId": "ACTUAL_CAMPAIGN_ID",
  "version": 3,
  "items": [
    {
      "id": "ACTUAL_EXISTING_DRAFT_ID",
      "version": 1,
      "contactId": "MATCHING_CONTACT_ID"
    }
  ]
}
```

Use actual returned versions; the numbers above are illustrative. The response contains `campaign` and `drafts`. Use the returned campaign version for later changes. Omit `subject`, `body`, and `notBefore` when attaching without an edit. A batch commits atomically, validates recipient/thread matches, and does not create replacement text. The operation also adds the explicitly selected recipients if they are not members yet.

Attachment rejects an already assigned draft from another campaign, a released campaign, an in-flight/completed message, or a thread whose existing correspondence cannot safely be reassigned. These conflicts are shown for correction instead of silently moving history. A clean individual draft with its own unassigned thread can be attached as-is, including its original personalization and existing authorization state.

Removing a member before release preserves its contact, drafts, and history; it does not delete the relationship. Campaign membership is locked once delivery has been released, so editing a saved filter cannot modify an already authorized audience.

## Validation boundary

`tests/campaign-review-smoke.py` exercises a synthetic 35-contact/35-draft workspace, preserved review notes, group migration, explicit attachment, idempotent repeats, authorization boundaries, and material approval invalidation. Browser tests cover the corresponding owner workflow.

Those fixtures contain invented test recipients and use local capture. They do not read or modify a real user's database. Running CI is not evidence that an existing local campaign has already been repaired; verify its actual counts and associations after opening the new build.
