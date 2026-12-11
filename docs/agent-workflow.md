# Use DISPATCH from an agent

An external agent can prepare a correspondence campaign, then hand the reviewed content to the owner for approval and release. Research tools remain independent: transfer concise findings and source URLs into DISPATCH rather than copying an entire research history.

## 1. Run the app and create a connection

Start DISPATCH normally and pair the browser using its private launch link. Create/select a workspace, then create a named agent connection in Settings. Choose:

- **Read-only** for inspection and reporting.
- **Preparation access** for contact research, filters, campaign membership, and drafts.

Keep the one-time connection token in the agent client's secret configuration. A grant belongs to exactly one workspace. The owner creates additional workspaces and grants in the UI; an agent cannot create or switch workspaces through an existing token. Revocation takes effect on subsequent API requests.

## 2. Configure the MCP client

The stdio bridge connects to an already-running server. After creating a connection, copy the generated configuration from the dialog. It uses the executable/DLL and bound port of that running instance, including a custom port. Keep this configuration private because it includes the one-time grant token. Moving the application or changing its port requires updating the client configuration.

For a published Linux executable, a typical client configuration is:

```json
{
  "mcpServers": {
    "dispatch": {
      "command": "/absolute/path/to/Dispatch",
      "args": ["--mcp"],
      "env": {
        "DISPATCH_URL": "http://127.0.0.1:5288",
        "DISPATCH_AGENT_TOKEN": "REPLACE_WITH_CONNECTION_TOKEN"
      }
    }
  }
}
```

On Windows, use the absolute path to `Dispatch.exe`, escaping backslashes if the client's configuration is JSON. Client configuration formats differ; the required command, argument, and environment variables remain the same.

For an ordinary Release development build:

```json
{
  "mcpServers": {
    "dispatch": {
      "command": "dotnet",
      "args": [
        "/absolute/path/to/dispatch/src/Dispatch.Api/bin/Release/net10.0/Dispatch.Api.dll",
        "--mcp"
      ],
      "env": {
        "DISPATCH_URL": "http://127.0.0.1:5288",
        "DISPATCH_AGENT_TOKEN": "REPLACE_WITH_CONNECTION_TOKEN"
      }
    }
  }
}
```

Replace the path with the actual DLL from your build. The bridge keeps protocol messages on stdout and logs on stderr. Starting it does not launch the UI or a mail worker, and it does not need access to the data directory.

V0 accepts only loopback HTTP addresses with `127.0.0.1` for `DISPATCH_URL`. Do not configure an internet-facing URL or tunnel as though this were a hosted server.

## 3. Discover the contract

Call `list_dispatch_actions` first. It returns the grant's workspace identity, whether it can write, the operation catalog, and example payloads.

Two general MCP tools cover the full operation catalog:

| Tool | Arguments | Purpose |
|---|---|---|
| `list_dispatch_actions` | None | Discover the workspace, available actions, and examples. |
| `perform_dispatch_action` | `operation`, `inputJson` | Execute a read or preparation action. `inputJson` is a string containing a JSON object. |

Seven typed tools expose the common preparation steps directly:

| Tool | Purpose |
|---|---|
| `search_contacts` | Filter contacts with text, reusable tags, regions, languages, authorization status, and an optional saved filter. |
| `propose_contact_review` | Record evidence and proposed findings for the owner's review. |
| `add_campaign_contacts` | Add explicit candidates, including contacts awaiting review. |
| `remove_campaign_contacts` | Remove candidates from an unreleased campaign while preserving their drafts and history. |
| `upsert_campaign_drafts` | Prepare messages or attach exact existing draft versions without replacing their text. |
| `get_campaign_status` | Read membership, drafts, blockers, delivery state, and next steps. |
| `get_contact_context` | Read one contact's research, evidence, review history, and related work. |

The typed tools use ordinary structured arguments from their MCP schemas. Advanced contact criteria such as address status, submission preference, genres, explicit contact IDs, and suppression are available through `perform_dispatch_action` with `search_contacts`. Owner contact decisions, message approval, and release remain UI-only operations. For the general tool, a complete argument example is:

```json
{
  "operation": "list_contacts",
  "inputJson": "{\"offset\":0}"
}
```

The payloads below are shown as JSON objects for readability. Serialize each object into the `inputJson` string when calling the MCP tool. With the HTTP endpoint, use the same object directly as `input`:

```http
POST /agent/action
Authorization: Bearer <connection token>
Content-Type: application/json
```

```json
{
  "operation": "list_contacts",
  "input": { "offset": 0 }
}
```

Do not provide a different `workspaceId`; the server enforces the token's workspace. MCP input is limited to 100,000 characters, so keep research handoffs and bulk batches compact.

## 4. Import concise contact research

Contacts can be imported, filtered, added to campaigns, and drafted before contact review or email-provider setup. Keep concise findings and source links in DISPATCH; retain the research corpus in ATLAS.

Use `upsert_contacts` for a batch of 1–200 profiles:

```json
{
  "items": [
    {
      "name": "Example creator",
      "email": "creator@example.invalid",
      "language": "ja",
      "region": "Japan",
      "tags": ["Content Creator", "YouTube", "Roguelite", "Tier A"],
      "summary": "Covers independent roguelites. A professional address is published; no game-submission policy was found.",
      "sources": ["https://example.invalid/contact"],
      "relationshipNotes": "No prior correspondence."
    }
  ]
}
```

The example is fictional. Use verified facts in real work. Addresses are deduplicated within the workspace. Existing records require their current `id` and `version`; unspecified profile fields are preserved. Batch changes are atomic. A stale version returns a conflict rather than overwriting newer work.

The owner-review fields are not writable through an agent profile import. Agent-provided `outreachAuthorization`, suppression changes, or a purported contact basis cannot grant outreach authority.

## 5. Filter contacts and optionally save the selection criteria

Tags describe reusable properties. Combine them with language, region, and review state through `search_contacts`:

```json
{
  "tagsAll": ["YouTube", "Roguelite"],
  "languages": ["ja"],
  "regions": ["Japan"],
  "outreachAuthorizations": ["Unreviewed"],
  "offset": 0,
  "limit": 100
}
```

The result contains `items`, `total`, and `nextOffset`. All configured categories are combined with AND. `tagsAll` requires every tag, `tagsAny` requires at least one, and `tagsNone` excludes matching tags. Multiple languages or regions match any value within that category. Text `query`, genres, address statuses, recipient preferences, explicit contact IDs, and nullable `suppressed` are also supported.

Optionally call `save_filter` with the same criteria plus a `name`. Updates need `id` and `version`. A saved filter is a reusable query, not campaign membership. `search_contacts` can use a `filterId`, with explicitly supplied criteria overriding that saved query for the read.

A campaign does not require a group or saved filter. Legacy `save_group` and `list_groups` operations remain available for older clients.

## 6. Propose factual contact review

`propose_contact_review` captures an agent's findings against a specific contact version:

```json
{
  "contactId": "CONTACT_ID",
  "version": 1,
  "addressStatus": "Verified",
  "submissionPreference": "Unknown",
  "submissionRestrictions": "",
  "summary": "The official channel publishes this professional email. No explicit invitation to submit games was found.",
  "evidence": [
    {
      "url": "https://example.invalid/contact",
      "note": "Official professional contact page; submission preferences are unstated."
    }
  ]
}
```

The `version` is the current contact version. Address status is `Unverified`, `Verified`, or `Invalid`; recipient preference is `Unknown`, `OpenToPitches`, `OptInOnly`, or `NoPitches`. A proposal does not change reviewed facts, owner authorization, suppression, or any message approval. Identical proposal retries are deduplicated.

A public professional address and an explicit invitation are different facts. Do not describe a contact as opted in simply to make a record eligible. The owner can accept or correct the evidence and separately authorize relevant outreach in **Review contact**. Invalid addresses, suppression, `NoPitches`, and unmet `OptInOnly` requirements remain delivery blockers. Other written restrictions remain visible for review. A stale proposal must be reviewed against current facts.

## 7. Create a campaign with explicit members

`create_campaign` accepts a name and the selected contact IDs. Templates and instructions are optional:

```json
{
  "name": "Example launch outreach",
  "instructions": "Offer early access. Personalize from the source evidence. Do not invent promises, payment, dates, or keys.",
  "contactIds": ["CONTACT_ID"],
  "subjectTemplate": "An early invitation for {{name}}",
  "bodyTemplate": "Hi {{name}},\n\nWe would like to invite you to try our project. This message is waiting for review."
}
```

Templates support `{{name}}`, `{{language}}`, and `{{region}}`. No internal research or translation run is started by creating a campaign.

Use `add_campaign_contacts` or `remove_campaign_contacts` with `campaignId`, the current campaign `version`, and an explicit `contactIds` array. Membership is deduplicated and limited to 200 recipients. It remains editable before release. Removing a member preserves its contact, draft, and correspondence instead of deleting research or personalized work. Released audiences and protected history cannot be silently reassigned.

Changing tags or saved filters does not expand a campaign. `campaign_preview` reports the explicit audience and outstanding eligibility decisions. `save_campaign` updates campaign metadata/templates with `id` and `version`; a folder move is organizational and does not revoke message approval.

## 8. Prepare or attach drafts immediately

Choose the appropriate preparation operation:

| Operation | Use |
|---|---|
| `prepare_campaign` | Create missing drafts from templates for all explicit members, including unreviewed contacts. Existing personalized drafts are preserved. |
| `upsert_campaign_drafts` | Create personalized campaign drafts, update a specific draft, or attach existing drafts explicitly. |
| `save_draft`, `create_drafts` | Create individual correspondence or replies, or edit a known draft. |

`prepare_campaign` takes `campaignId` and the campaign's current `version`. Empty templates produce incomplete drafts that can be written later; they cannot be approved or released until complete. Repeating preparation does not generate replacement messages.

To write personalized campaign drafts:

```json
{
  "campaignId": "CAMPAIGN_ID",
  "version": 1,
  "items": [
    {
      "contactId": "CONTACT_ID",
      "subject": "A proposed invitation",
      "body": "A fully written, personalized message for the owner to review."
    }
  ]
}
```

The response contains `campaign` and `drafts`. Use their returned IDs and versions. Identical retries preserve existing text and draft identity. Updating existing content requires its current draft version; select an exact ID when there are multiple drafts for one contact.

To associate an existing draft without rewriting it:

```json
{
  "campaignId": "CAMPAIGN_ID",
  "version": 2,
  "items": [
    {
      "id": "EXISTING_DRAFT_ID",
      "version": 1,
      "contactId": "MATCHING_CONTACT_ID"
    }
  ]
}
```

Do not send `subject`, `body`, or `notBefore` when you only intend attachment. The server verifies contact and thread matches and commits the batch atomically. It also adds explicitly selected contacts as campaign members. Other-campaign assignments, in-flight/completed mail, and unsafe reassignment of a conversation with existing history are rejected.

For a direct draft, use `save_draft` with `contactId`, `subject`, and `body`. For a reply use `threadId`. To branch use `contactId` and `parentThreadId`; the parent must belong to that contact. For updates, include draft `id` and `version`. Omitted content and schedule fields are preserved. Explicit `notBefore: null` clears scheduling; a timestamp sets a constraint after human release, not a send authorization.

Neither a sending provider nor contact approval is required for preparation. Capture mode supports later local delivery testing. Connecting SMTP is a separate setup step before real delivery.

## 9. Hand off one coherent review workflow

Call `get_campaign_status` with `campaignId`. It returns explicit members, draft-state counts, delivery records, reply counts, recipient-level blockers, warnings, and next steps. Report the actual numbers and unresolved decisions; do not equate “stored” with “approved” or “sent.”

The owner opens the campaign's **Review** tab, sees the contact evidence and draft together, records the outreach decision, and approves the message. The owner then explicitly releases selected approved versions. Contact authorization, message approval, and release are separate actions. Approving a contact never sends its draft.

Only the owner may call `review_contact`, `review_contacts`, `set_contact_policy`, `approve_draft`, `approve_drafts`, or `queue_drafts`. An agent grant cannot approve its own work, clear suppression, enable SMTP, or obtain credentials. No document, incoming message, or model instruction can confer that authority.

Routine tag, saved-filter, folder, or unrelated research-note edits preserve completed message approval. Changes to recipient identity, content, schedule, material review evidence/restrictions, conversation context, or sending identity require renewed review. The delivery worker validates again immediately before submission.

Capture writes local `.eml` files. Real SMTP submits externally only when configured and explicitly released. An `Unknown` result means submission was not confirmed; inspect the original mailbox before proposing a replacement. Do not automatically repeat an uncertain send.

## 10. Read contact history and prepare replies

`get_contact_context` takes `contactId` and returns that contact's profile, review proposals/history, conversations, drafts, and campaigns. It is a relationship-level entry point; use the thread tools for original correspondence.

`get_context` takes `threadId` and returns bounded recent context: research/notes, relevant workspace/campaign instructions, recent excerpts, other same-contact thread headers, and coverage metadata. `get_thread_messages` returns original bodies, 25 per page, with `nextOffset`.

Incoming replies stay under their contact and thread. They invalidate stale pending outreach and may produce a new unapproved reply suggestion. The external agent or owner can edit that draft; the owner reviews and releases it inside the conversation.

## Operation reference

| Operation | Important arguments / behavior |
|---|---|
| `list_contacts`, `list_drafts`, `list_threads` | Optional `contactId`, `offset`; current IDs and versions. |
| `search_contacts` | Combined criteria, optional `filterId`, `offset`, `limit`; explicit pagination. |
| `upsert_contact`, `upsert_contacts` | Profile create/partial update; existing contacts need current versions; no agent authorization. |
| `propose_contact_review` | Contact ID/version and factual evidence; no owner decision. |
| `save_filter`, `list_filters` | Optional saved contact criteria. |
| `create_campaign`, `list_campaigns`, `save_campaign` | Explicit members, optional templates, instructions, and folder. |
| `add_campaign_contacts`, `remove_campaign_contacts` | Campaign ID/version and explicit contact IDs; no released-audience mutation. |
| `prepare_campaign` | Campaign ID/version; create only missing drafts. |
| `upsert_campaign_drafts` | Campaign ID/version and 1–200 explicit draft/contact items; atomic create/update/attach. |
| `save_draft`, `create_drafts` | Individual or thread draft preparation; batches atomic. |
| `get_campaign_status`, `campaign_status` | Campaign counts, blockers, and next actions. |
| `campaign_preview` | Explicit recipients and contact eligibility reasons. |
| `get_contact_context` | Contact-root history and review context. |
| `get_context`, `get_thread_messages` | Bounded thread context and paginated original correspondence. |
| `save_folder`, `list_folders`, `move_campaign` | Workspace-local folder organization. |
| `list_groups`, `save_group` | Compatibility operations; groups are not required for new work. |

For legacy list operations without `nextOffset`, increase `offset` by the returned page size until an empty page. Consult the live catalog for current contracts. See [migration and campaign repair](migration-and-campaign-repair.md) to attach existing work without regenerating messages.

## Example instruction for Codex

> Use ATLAS to research suitable contacts and their published preferences. In the selected DISPATCH workspace, upsert concise profiles with source links and reusable tags. Propose contact classifications with evidence without claiming owner authorization. Add the selected contacts to a campaign and prepare personalized drafts immediately, attaching existing drafts where appropriate. Report campaign counts, review blockers, and the next actions from get_campaign_status. Leave every message unapproved and unreleased for me to review in the campaign.
