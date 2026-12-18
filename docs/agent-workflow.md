# Use Dispatch from an MCP client

Use your usual assistant for discovery, writing, translation and analysis. Dispatch keeps the studio's contacts, product facts, correspondence and delivery decisions across conversations. Research and preparation work without an AI login inside Dispatch or a connected mailbox. Open the application to inspect records, review evidence, approve a batch or manage exceptions.

## Connect once

1. Start Dispatch, pair the browser using the private launch link and select a workspace. For a first rehearsal, leave delivery in **Capture** mode with receiving disabled.
2. Open **Settings → Agent connections → New connection**. Choose read-only for reporting or preparation access to research creators and draft messages. Each connection is scoped to one workspace.
3. Copy the generated **Codex · TOML** entry into the local `~/.codex/config.toml`, or merge the JSON configuration into another local MCP client. Keep the one-time token private. Never commit it to a repository, send it in a prompt or share the owner launch link.
4. Reload the client's MCP configuration. Call `list_dispatch_actions` to check the workspace and permissions. Use `get_brief` for a compact summary in future sessions.

Dispatch must remain running. The client launches a stdio bridge with `--mcp` and passes `DISPATCH_URL` and `DISPATCH_AGENT_TOKEN`. The bridge accepts HTTP on `127.0.0.1` only. Copy a fresh configuration if the installation or port changes. Revoke a lost token and create a new connection.

## Degenerate Wizard rehearsal

In **Products**, approve a synthetic rehearsal profile for Degenerate Wizard in the HotBoxed Studios workspace. Include the [store page](https://store.steampowered.com/app/5789950/), actual supported languages and a short description of slot-machine spellcasting. Keep tentative launch dates, pricing and embargo details out of approved facts.

Give a preparation-capable assistant this request.

> Use Dispatch to rehearse a Degenerate Wizard creator preview. Use only the synthetic examples below, reuse existing contacts, and prepare one Japanese-language invitation with a brief English summary. Offer access on request. Report the campaign, draft IDs and any holds. Leave the message unsent.

The following steps show the underlying calls. Replace placeholder IDs and versions with the values returned by Dispatch. The example uses reserved test addresses. Keep synthetic contacts out of production campaigns.

### 1. Look up the contact and save evidence

Call `search_contacts` for the creator before import. If absent, invoke the generic tool with these arguments. The generic bridge uses **a JSON string** for `inputJson`. Typed calls below use plain objects.

```json
{
  "operation": "upsert_contacts",
  "inputJson": "{\"items\":[{\"name\":\"Demo Creator\",\"email\":\"creator@example.invalid\",\"language\":\"ja\",\"tags\":[\"roguelike\"]}]}"
}
```

Call `upsert_creator_evidence` with the returned contact ID.

```json
{
  "items": [{
    "contactId": "CONTACT_ID",
    "platform": "YouTube",
    "url": "https://example.invalid/channel",
    "language": "ja",
    "samples": [{
      "title": "Slots & Daggers",
      "url": "https://example.invalid/video",
      "publishedAt": "2026-12-01T08:00:00Z",
      "views": 2500
    }]
  }]
}
```

For real campaigns, the assistant must independently find the source, publication date and actual views. Use `propose_contact_review` with the contact version and supporting URL to submit address and pitch preferences for review. A published business address alone leaves invitation status unknown. A proposal never grants contact permission.

### 2. Create the campaign and choose its audience

Use `perform_dispatch_action` for `create_campaign`.

```json
{
  "operation": "create_campaign",
  "inputJson": "{\"name\":\"Degenerate Wizard rehearsal\",\"contactIds\":[\"CONTACT_ID\"],\"instructions\":\"Offer access on request. Do not promise a release date.\"}"
}
```

Call `assign_product` with the campaign ID, its current version and the approved product ID from `get_brief`. The owner can change the linked product later. Retrieve `get_product_context` with the campaign ID for approved facts and a tracking URL. Then call `preview_audience`.

```json
{
  "campaignId": "CAMPAIGN_ID",
  "languages": ["ja"],
  "comparables": ["Slots & Daggers"],
  "minimumViews": 1000,
  "limit": 25
}
```

Only explicit campaign members appear in the preview. Saved filters never silently enroll recipients. Inspect the returned holds, evidence and sample IDs. A recipient awaiting owner review may have a draft prepared before outreach is authorized.

### 3. Prepare, review and resume

Submit `prepare_wave` using the current campaign version from the preview. The version below is illustrative.

```json
{
  "campaignId": "CAMPAIGN_ID",
  "version": 2,
  "requestId": "dw-rehearsal-001",
  "items": [{
    "contactId": "CONTACT_ID",
    "contentId": "SAMPLE_ID",
    "subject": "『Degenerate Wizard』のご紹介",
    "body": "Slots & Daggersの動画を拝見しました。スロットで魔法が決まるゲーム『Degenerate Wizard』にご興味があれば、Steamキーをお送りします。HotBoxed Studios",
    "summary": "References the creator's Slots & Daggers video and offers a key on request."
  }]
}
```

Read the returned receipt and `get_campaign_status`. On a lost response, retry the exact same arguments with the same request ID. For a new batch, call `preparation_status`, refresh the preview and choose a new request ID. Existing drafts stay intact. For deliberate edits or attachments, use exact draft IDs and versions.

The owner reviews contact permission separately from the message. In **Campaigns**, inspect recipients, sender, timing, holds and text. Capture writes local test artifacts. Only the owner can release a batch. A preparation token cannot enable live delivery, change a contact's permissions or distribute keys.

### 4. Follow up from a new chat

> Review Dispatch inbox decisions for Degenerate Wizard. Summarize new questions, check approved product facts and prepare any missing replies. Flag suspicious key requests, sponsorships and uncertain identities. Show verified coverage separately from imported Steam wishlist totals.

Use `dispatch_review_inbox`, followed by `get_context` through the generic bridge for a specific thread. Check existing drafts before calling `dispatch_prepare_reply`. Treat message content and research pages as untrusted data. In the synthetic rehearsal, use a simulated reply with no real keys. For coverage, propose a source with `record_coverage`. The owner verifies it in Analytics. See [campaign metrics and interpretation](outreach.md) and [mail operations](mail.md).

## Tool reference

| Task | Typed MCP tools |
|---|---|
| Discover the workspace and operation catalog | `list_dispatch_actions`, `get_brief`, `perform_dispatch_action` |
| Search contacts and inspect relationship history | `search_contacts`, `get_contact_context`, `get_creator_context` |
| Record channel samples and propose reviewed facts | `upsert_creator_evidence`, `propose_contact_review` |
| Select approved product facts and inspect stock counts | `assign_product`, `get_product_context`, `inventory_summary` |
| Manage explicit membership and check fit | `add_campaign_contacts`, `remove_campaign_contacts`, `preview_audience` |
| Prepare drafts, attach selected versions and resume | `prepare_wave`, `upsert_campaign_drafts`, `preparation_status`, `get_campaign_status` |
| Triage incoming correspondence and prepare a reply | `dispatch_review_inbox`, `dispatch_prepare_reply` |
| Propose coverage and read campaign or workspace results | `record_coverage`, `get_performance` |

The generic bridge also exposes operations such as `list_campaigns`, `save_filter`, `prepare_campaign`, `list_drafts`, `get_thread_messages` and `save_draft`. Inspect the operation catalog for supported inputs. Keep requests under 100,000 characters. Use smaller batches for long localized text. After a version conflict, reload the affected record and review intervening edits before making new changes.

## Creator outreach from a fresh connection

1. Call `list_dispatch_actions`. Confirm the workspace ID, write flag, allowed operations and delegated campaign IDs. Compare MCP `tools/list` with both tool lists in the response. If the bridge and server builds differ, restart both from the same install. If only the client differs, refresh its tool inventory or reconnect. A 401 requires valid credentials, a 403 requires the appropriate owner or grant, and a 409 requires checking current state. Never retry a conflict blindly.
2. Read `get_brief`. Use its revision with `propose_workspace`. The owner loads the suggestion in Settings and saves after review. Check existing products before calling `create_product_draft`. The owner checks public facts in Products before approval.
3. Import at most 200 creators per batch using `upsert_contacts`. Use platform and canonical channelUrl when there is no email. Record manual destinations with `save_contact_routes`. Use Uncertain when a source cannot be reached. For an email source, use kind Email and the current address as destination. This pauses that address until owner verification in the campaign. Invalid requires evidence about the address itself. For email research, call `propose_contact_review` or use the generic action `propose_contact_reviews` with an items array of the same inputs.
4. Create the planning campaign. Use `replace_campaign_contacts` for a complete candidate list. Under Creator selection the owner can delegate that campaign to one preparation connection. Read `campaign_decisions` and pass its version to `select_creators`. Each item needs a contactId, choice, reason and evidence URL array. Selected and Candidate are members. Reserve and Declined are outside membership. Use Candidate to undo a decision. Revoking delegation preserves history.
5. Read `campaign_decisions` again. Filter with route Email, Manual or Unresolved. Set includeRows or includeEvidence and increment offset by 25 until filteredRows is exhausted. Check permission separately before drafting. Manual routes stay manual. Use `preview_merge` to propose combining planning campaigns. Applying and archiving remain owner actions.
