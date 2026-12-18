# Running a creator campaign

Use one workspace for the studio and a product for each game. Launch Dispatch, create a workspace-scoped connection in Settings, and connect a research client such as Codex through MCP. Creator discovery, source verification, writing and translation happen in that client. The preparation tools make no internal model calls. They keep the underlying contacts, evidence, products and drafted messages available after the chat ends.

## Product setup

In Products, record the game's name, store link, language list, public facts and asset URLs. Publish facts to the agent by approving that product. Keep tentative prices, unconfirmed release dates, unpublished asset links and negotiations out of public facts. Editing the product saves a revision and invalidates unsent approvals in linked campaigns. An unapproved product cannot provide outbound context.

## Example agent assignment

> Use Dispatch to prepare a Degenerate Wizard preview for review. First inspect the workspace and look for existing contacts. Find creators with recent videos about Slots & Daggers, CloverPit or Megabonk. For each suitable creator, record the actual source URL, title, observed views and publication date. Document the submission preferences separately, including any restrictions on generated artwork. Use a specific reference in a short pitch in their language, include an English summary, and offer a key on request. Stop after ten new drafts. Report exclusions and leave everything unsent.

## Workflow

1. Start with `get_brief` and `search_contacts`. Use `get_creator_context` for recent samples and previously verified coverage. A shared inbox or an existing channel bound to someone else calls for identity review.
2. Import contacts through `upsert_contacts`, then record channels and videos with `upsert_creator_evidence`. Channel identity uses a consistent source URL. Supply canonical links without referral parameters. Reimporting an unchanged sample leaves the observation history unchanged. A new observed view count appends a record. Contact permission is separate. Submit owner-facing source evidence with `propose_contact_review`.
3. Create a campaign with explicit members. Call `assign_product` with the campaign version and approved product ID. Agents can make the initial link. Changing an existing link requires the owner. Use `get_product_context` with the campaign ID for the approved facts, current campaign version and campaign-specific tracking link.
4. Call `preview_audience` before generating text. This pages through existing members in selection order. Optional filters evaluate language, activity age and case-insensitive title substrings. Median views use up to 20 recent matches. Missing evidence remains unknown. Respect the returned holds. These research preferences guide the client's selection and do not change campaign membership. A contact pending owner review can receive a local draft.
5. Use `prepare_wave` for small batches of distinct members with a unique request ID. Include an owner summary and source sample ID where available. The budget counts input recipients, including skipped contacts. Dispatch stores the opaque cursor and a receipt for the batch. It skips preexisting drafts and blocks suppressed, declined, restricted or previously contacted addresses. A failed transaction creates no partial wave. Retry identical input with the same request ID. On a changed selection read `preparation_status`, refresh the audience and use a new request ID.
6. In Campaigns, inspect evidence, verify contact permissions and review the exact messages. Agent proposals can never approve or release messages. Check the active delivery mode and sender before release.
7. Submit discovered coverage via `record_coverage`. The owner verifies it through Analytics before it contributes to `get_performance`. Owners may enter an attributed wishlist count per campaign per day. Repeating the same total has no additive effect.

## Example payloads

These inputs use synthetic addresses and placeholder IDs. Replace them with IDs returned by the workspace. The generic action bridge accepts the same operation names and input objects.

`upsert_creator_evidence`

```json
{
  "items": [{
    "contactId": "CONTACT",
    "platform": "YouTube",
    "url": "https://example.invalid/channel",
    "language": "ja",
    "samples": [{
      "url": "https://example.invalid/video",
      "title": "Slots & Daggers",
      "publishedAt": "2026-12-01T08:00:00Z",
      "views": 2500
    }]
  }]
}
```

`prepare_wave`

```json
{
  "campaignId": "CAMPAIGN",
  "version": 2,
  "requestId": "preview-001",
  "cursor": "page-2",
  "budget": 10,
  "items": [{
    "contactId": "CONTACT",
    "contentId": "SAMPLE",
    "subject": "ゲームのご紹介",
    "body": "Slots & Daggersの動画を拝見しました。スロットで魔法が決まるDegenerate Wizardにご興味があれば、Steamキーをお送りします。HotBoxed Studios",
    "summary": "References Slots & Daggers and offers a Steam key on request."
  }]
}
```

## Report definitions

Recipients count unique contacts in the selected campaigns. Submitted counts contacts with a submission accepted by SMTP. Replies count contacts with non-automated inbound correspondence in campaign threads. Capture and simulated messages do not increase those delivery metrics. Language grouping uses each contact's current profile language. Verified coverage counts URLs, and views sum the latest verified count per URL. Wishlist totals come from the owner's daily campaign imports. No import yields an unknown value. They do not establish individual creator attribution.
