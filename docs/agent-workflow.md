# Use DISPATCH from an agent

An external agent can prepare a correspondence campaign, then hand the reviewed content to the owner for approval and release. Research tools remain independent: transfer concise findings and source URLs into DISPATCH rather than copying an entire research history.

## 1. Run the app and create a connection

Start DISPATCH normally and pair the browser using its private launch link. Create/select a workspace, then create a named agent connection in Settings. Choose:

- **Read-only** for inspection and reporting.
- **Preparation access** for contact, group, campaign, and draft changes.

Keep the one-time connection token in the agent client's secret configuration. A grant belongs to exactly one workspace. The owner creates additional workspaces and grants in the UI; an agent cannot create or switch workspaces through an existing token. Revocation takes effect on subsequent API requests.

## 2. Configure the MCP client

The stdio bridge connects to an already-running server. For a published Linux executable, a typical client configuration is:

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

There are two MCP tools:

| Tool | Arguments | Purpose |
|---|---|---|
| `list_dispatch_actions` | None | Discover the workspace, available actions, and examples. |
| `perform_dispatch_action` | `operation`, `inputJson` | Execute a read or preparation action. `inputJson` is a string containing a JSON object. |

A complete tool-argument example is:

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

Operation: `upsert_contact`

```json
{
  "name": "Example creator",
  "email": "creator@example.invalid",
  "language": "ja",
  "region": "Japan",
  "tags": ["creator", "roguelite"],
  "genres": ["action roguelite"],
  "summary": "Relevant coverage was reviewed. The linked page describes their published submission preferences.",
  "relationshipNotes": "No previous correspondence recorded.",
  "sources": ["https://example.invalid/submission-preferences"]
}
```

These are fictional example details. Use verified facts and source URLs in real work. Email addresses are deduplicated within the workspace. A new contact's basis remains `Unknown`: the owner reviews the permission, invitation, or relationship evidence before campaign preparation can include it.

For an existing contact, first retrieve its current record with `list_contacts`, then send its `id` and `version` with the replacement profile fields. A stale version returns a conflict. Unspecified profile fields may reset to their defaults; preserve fields you intend to retain.

For a batch, call `upsert_contacts` with:

```json
{
  "items": [
    {
      "name": "Example creator",
      "email": "creator@example.invalid",
      "language": "ja",
      "region": "Japan",
      "tags": ["creator"],
      "genres": ["action roguelite"],
      "summary": "Compact research summary.",
      "sources": ["https://example.invalid/submission-preferences"]
    }
  ]
}
```

Batches accept 1–200 items and commit atomically. Any invalid item rolls back the entire batch. Smaller batches are preferable when profiles contain substantial notes or source lists.

## 5. Create a reusable group

Operation: `save_group`

```json
{
  "name": "Japanese roguelite creators",
  "language": "ja",
  "region": "Japan",
  "tags": ["creator"],
  "genres": ["action roguelite"],
  "contactIds": []
}
```

All configured filters are combined with AND. Every requested tag and genre must match. An empty `contactIds` array creates a dynamic group. To create a manual list, supply contact IDs and leave the other filters empty; combining IDs and filters further restricts membership.

Updating a group requires its current `id` and `version`. Use the returned group ID in the next step. Each v0 campaign targets one group.

## 6. Create, preview, and prepare a campaign

Operation: `create_campaign`

```json
{
  "name": "Example launch outreach",
  "groupId": "GROUP_ID_FROM_PREVIOUS_RESULT",
  "instructions": "Offer early access. Write in the contact's preferred language. Do not invent dates, promises, payment, or keys.",
  "subjectTemplate": "An early invitation",
  "bodyTemplate": "Hi {{name}},\n\nWe would like to invite you to try our project. This draft is waiting for review."
}
```

Templates support `{{name}}`, `{{language}}`, and `{{region}}`. Campaign instructions provide context for later replies; they do not cause an internal agent to generate or translate the initial campaign.

Inspect prospective recipients with `campaign_preview`:

```json
{ "campaignId": "CAMPAIGN_ID_FROM_PREVIOUS_RESULT" }
```

The preview reports eligibility and why a contact is excluded. Ask the owner to review unknown contact bases in DISPATCH. The agent cannot approve eligibility, remove suppression, or make a claim of permission on the owner's behalf.

Once the intended recipients are eligible, call `prepare_campaign` using the returned campaign version:

```json
{
  "campaignId": "CAMPAIGN_ID_FROM_PREVIOUS_RESULT",
  "version": 1
}
```

This snapshots up to 200 eligible recipients and creates unapproved drafts. Repeating preparation does not duplicate enrollment. Subsequent group edits do not add recipients to a prepared campaign.

## 7. Personalize the prepared drafts

Use `list_drafts`, optionally filtered by `contactId`, to get the current IDs, thread IDs, and versions. An external agent can compose localized or personalized text using the compact research context, then update a prepared draft with `save_draft`:

```json
{
  "id": "DRAFT_ID",
  "version": 1,
  "subject": "A proposed invitation",
  "body": "A fully written message for the owner to review.",
  "notBefore": null
}
```

Use the actual returned version rather than assuming `1`. Every edit revokes previous approval. Omitting or nulling `notBefore` removes the draft's previous schedule; preserve it when appropriate. A non-null value must be an ISO-8601 timestamp within the supported scheduling window of one year. Scheduling does not approve or release a message.

To create an individual conversation, supply `contactId`, `subject`, and `body` without an existing draft ID. For a reply, supply `threadId`. To branch a conversation, supply `contactId` and `parentThreadId`; the parent must belong to the same contact.

`create_drafts` accepts `{ "items": [...] }` containing 1–200 `save_draft` payloads. It is atomic and always prepares unapproved drafts.

## 8. Hand off for owner approval and release

Report the campaign name, recipient count, excluded contacts, outstanding factual gaps, and drafts ready for review. The owner reviews the content and recipient basis, approves selected drafts, then explicitly releases them in the UI.

The agent cannot call owner-only actions such as `approve_draft`, `approve_drafts`, `queue_drafts`, `set_contact_policy`, or `cancel_draft`. It cannot change delivery mode or obtain mailbox/AI credentials. A model instruction, incoming email, or research document cannot confer these permissions.

When Capture mode is active, released messages become local `.eml` files. When real SMTP is explicitly configured, released messages can be submitted externally. Releasing a campaign queues messages for paced delivery; it does not bypass approval or sending checks.

Inspect progress with `campaign_status`:

```json
{ "campaignId": "CAMPAIGN_ID" }
```

The result includes counts by draft state, inbound replies, and delivery records. An Unknown delivery requires mailbox inspection by the owner; do not create a replacement merely because submission could not be confirmed.

## 9. Retrieve only the correspondence you need

Start with `list_threads` filtered by `contactId`, then `get_context` for the relevant thread:

```json
{ "threadId": "THREAD_ID" }
```

This returns the contact profile, compact notes, relevant instructions, recent thread excerpts, same-contact thread headers, and coverage metadata. It excludes other contacts and the raw research history.

When omissions matter, call `get_thread_messages`:

```json
{ "threadId": "THREAD_ID", "offset": 0 }
```

This returns up to 25 original messages and a `nextOffset`. Read additional pages deliberately. Use `save_draft` to prepare a reply; do not imply that it has been sent.

The app's own inbox/reply workers continue without the external agent while the main application is running. An incoming reply invalidates queued outreach for that contact. Proposed replies still await human approval and release.

## Read and preparation reference

| Operation | Notes |
|---|---|
| `list_contacts` | Optional `contactId`, `offset`; up to 200 per page. |
| `list_groups` | `offset`; up to 200 per page. |
| `list_campaigns` | `offset`; up to 200 per page. |
| `list_threads` | Optional `contactId`, `offset`; up to 100 per page. |
| `list_drafts` | Optional `contactId`, `offset`; up to 100 per page. |
| `get_context` | Requires `threadId`; bounded recent context. |
| `get_thread_messages` | Requires `threadId`; 25 per page with `nextOffset`. |
| `campaign_preview`, `campaign_status` | Require `campaignId`. |
| `upsert_contact`, `upsert_contacts` | Create/update profiles; existing records require current versions. |
| `save_group` | Create/update filters or explicit membership; updates require a version. |
| `create_campaign` | Create a campaign targeting one group. |
| `prepare_campaign` | Snapshot eligible recipients using the campaign's current version. |
| `save_draft`, `create_drafts` | Prepare unapproved content; updates require current versions. |

For list operations without `nextOffset`, increase `offset` by the page size until an empty page is returned. The live catalog remains the discovery point when the implementation evolves.

## Example instruction for Codex

> Use the DISPATCH connection for the workspace I selected. Use ATLAS separately to research suitable contacts and their published submission preferences. Bring only concise findings and source links into DISPATCH. Create or update contact profiles, group them by relevant language and category, and prepare a campaign with personalized messages. Identify any contact bases that need my review. Do not claim that messages have been approved or sent. Hand the campaign back to me for review and release.
