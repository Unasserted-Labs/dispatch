# Architecture

DISPATCH v0 is a local modular monolith: one API process owns persistent workspace state, background work, and the delivery boundary. The UI and MCP bridge invoke the same application commands. External agents coordinate DISPATCH with other tools; DISPATCH has no dependency on ATLAS or its database.

## Code map

| Path | Responsibility |
|---|---|
| `src/Dispatch.Api/Domain` | Workspace entities, validation, eligibility, group matching, versions, approval hashing. |
| `src/Dispatch.Api/Application` | Shared command/read service, inbox routing, delivery and reply workers. |
| `src/Dispatch.Api/Persistence` | SQLite workspace/settings storage and process ownership. |
| `src/Dispatch.Api/Mail` | Mail configuration, local capture/SMTP transport, IMAP synchronization. |
| `src/Dispatch.Api/Agents` | ChatGPT authentication, Responses API adapter, reply drafting with Microsoft Agent Framework. |
| `src/Dispatch.Api/Security` | Browser pairing and hashed, workspace-scoped agent grants. |
| `src/Dispatch.Api/Integrations` | Stdio MCP bridge, operation discovery, and example payloads. |
| `src/Dispatch.Web` | React/TypeScript application, API client, and Vite development server. |
| `packages/ui` | Shared React primitives and visual tokens for the Unasserted application family. |
| `src/Dispatch.AppHost` | Aspire development orchestration. |
| `scripts` | Local launch and standalone publishing. |

The logical modules currently share an API assembly. Splitting them into separate deployable services is unnecessary for this version.

## Runtime and interfaces

The normal API process starts three loops: delivery, inbox polling, and reply preparation. They run while the process is alive. The executable can open a browser or run with `--no-browser`; neither mode installs a background service.

The production-style local build embeds the React assets into the API assembly. Aspire development uses Vite on port 5174 and the API on port 5288. The shared UI package is a local package dependency, not a separately published registry package or a change to the ATLAS repository.

The HTTP interfaces are:

| Interface | Authentication and use |
|---|---|
| `GET /health` | Local health check. |
| `POST /session` | Consume the private bootstrap link and establish the owner browser session. |
| `/api/workspaces`, `/api/action`, `/api/settings`, `/api/connections` | Paired owner browser. |
| `/auth/start`, `/auth/callback`, `/auth/disconnect`, `/api/models` | ChatGPT connection lifecycle; initiation and management require the owner. |
| `GET /agent/catalog`, `POST /agent/action` | Bearer grant scoped to exactly one workspace. |

Owner mutations require the `X-Dispatch-UI: 1` header. The server validates the loopback host and allowed browser origin. A separate stdio process started with `--mcp` forwards requests to the agent endpoints. It does not start another API or open the workspace database.

## Data model and persistence

Each workspace contains contacts, groups, campaigns, threads, messages, drafts, deliveries, quarantined inbox items, reply jobs, and an audit trail. Contacts are the durable relationship root. Threads belong to one contact and can optionally point to a parent thread belonging to that same contact. A thread can also belong to a campaign.

SQLite stores each workspace as a versioned JSON aggregate, plus application settings. A mutation loads a fresh aggregate and commits its updated state and queued work together in one transaction. A failed command or invalid batch does not retain partially changed workspace objects. An exclusive process lock prevents a second server from using the same directory.

This is a deliberately small local storage model. It is not an indexed relational CRM schema and is not optimized for very large histories or concurrent server instances. Future storage changes should preserve command semantics and the atomic relationship between state and durable jobs.

Entity updates require their current `version`. A stale version produces a conflict rather than overwriting newer work. Workspace revisions identify overall mutations. Audit entries record actors, operation names, and affected identifiers; they are operational history, not a cryptographically tamper-evident ledger.

## Contact eligibility and groups

Contacts begin with an `Unknown` contact basis. The owner can review a basis of `Invited`, `OptedIn`, or `ExistingRelationship`, together with a note. Suppressed contacts and those without a reviewed basis cannot enter a prepared campaign or receive approved mail. Research agents can record evidence and sources but cannot grant permission or remove suppression.

A group applies all configured region, language, tag, and genre filters. Comparisons are case-insensitive. An empty `contactIds` list makes the group dynamic; a populated list additionally restricts membership. Leave the other filters empty for a purely manual group. Each v0 campaign targets one group.

Preparing a campaign resolves eligible contacts, snapshots their IDs, and creates one unapproved draft/thread per contact. Preparation is idempotent after the first successful preparation. Subsequent group changes do not expand that audience. The v0 limit is 200 recipients per campaign.

## Approval and delivery

Preparation, approval, and release are separate transitions. Agent grants expose preparation only. The owner can approve reviewed drafts and release the selected versions to the durable queue.

Approval hashes include the draft identity/version, recipient, subject/body, schedule, contact version, thread version, and transport identity. Editing a draft or contact invalidates applicable approval. The delivery worker rechecks eligibility and approval immediately before submission. Switching from local capture to SMTP changes transport identity and requires a new review.

| State | Meaning |
|---|---|
| Draft | Editable, unapproved content. |
| Approved | Owner reviewed this content and context; it is still held. |
| Queued | The owner released this version; it waits until its due time. |
| Sending | A worker claimed the delivery and is attempting submission. |
| Captured | Saved locally as an `.eml` file; no external email. |
| Submitted / Sent | SMTP accepted the delivery; the corresponding draft is marked Sent. |
| Cancelled | A pending draft/delivery was canceled or its approval became invalid. |
| Unknown | Submission may have occurred, but success could not be confirmed. |

`notBefore` is a UTC scheduling constraint after explicit approval and release. It does not grant permission by itself. Sending is paced by the worker rather than firing every queued message in one network burst.

SMTP submission cannot be guaranteed exactly once. A crash or connection failure during sending can leave uncertainty. Startup recovery marks in-flight work Unknown and avoids automatic replay; the user must inspect the mailbox before deciding whether to prepare a replacement. Stable delivery IDs and message IDs support inspection without pretending to prove remote delivery.

## Inbound mail and reply preparation

The IMAP adapter opens the inbox read-only. The first successful connection establishes a cursor at the existing inbox boundary; historical messages are not automatically imported. Credentials identify one mailbox, which the owner assigns to a workspace.

Routing uses the sender plus `In-Reply-To`/`References`. Cross-contact or ambiguous references are quarantined. Unknown senders are also held for owner review. Matching subjects alone do not merge conversations. Message identifiers prevent ordinary synchronization duplicates.

New correspondence invalidates queued outreach for that contact and supersedes obsolete reply work. A small set of explicit opt-out phrases suppresses the contact. This is intentionally limited phrase matching, not a guarantee that every possible language or phrasing is recognized; manual suppression remains available.

Automated messages, delivery-report MIME, HTML-only mail, and truncated content do not trigger automatic reply drafting. Attachments and remote images are not rendered. Oversized messages are held as notices so the user can inspect the original mailbox.

A durable reply job records the thread context version. The worker rejects stale work before generation and before saving its result. Restarted or failed model work is not silently repeated. The owner can inspect the pause reason and explicitly retry where appropriate.

`ReplyWriter` uses a Microsoft Agent Framework `ChatClientAgent` with no tools. It produces plain-text suggestions or a no-reply suggestion. It cannot deliver mail. Campaign drafts are produced from templates or written by users/external agents; there is no internal campaign-research or strategy agent.

## Context boundaries

`get_context` includes the selected contact profile, research summary, relationship notes, source links, workspace instructions, campaign instructions, and the current thread. It returns at most 12 recent messages, with each body excerpt capped at 1,800 characters, and reports omitted history. It also exposes a small list of other thread headers for the same contact.

Original message bodies remain available through the paginated `get_thread_messages` read. Other contacts and the raw research corpus are excluded. Relationship summaries and notes are stored explicitly; v0 does not maintain automatic rolling summaries.

## Authentication and credentials

Owner browser access uses a one-time local launch token followed by an HTTP-only session cookie. Agent credentials are generated per named workspace connection, shown once, stored as hashes, and revocable by the owner.

ChatGPT credentials use ASP.NET Data Protection and local protection keys. The application uses the official dynamic-registration, PKCE, and ID-token validation flow, checks granted plan-usage permission, serializes token refresh, and uses the account's model catalog. V0 retains one saved connection. Do not interpret a Connected indicator as proof that an inference request has succeeded.

Both ChatGPT and API-key inference use a stateless, streamed Responses request. Provider selection is explicit; failure does not switch billing paths. The adapter requires successful stream completion before returning a usable draft. The user can manage ChatGPT usage at `https://chatgpt.com/settings/usage`.

Mailbox secrets come from environment variables or development user secrets. The browser and agent API do not return them. Protect the whole data directory, including database, captures, and protection keys; credential protection is not full-database encryption.

Official integration references:

- [OpenAI: registration and sign-in](https://developers.openai.com/siwc/token-sharing-open-source/sign-in)
- [OpenAI: models and inference](https://developers.openai.com/siwc/token-sharing-open-source/models-and-inference)
- [OpenAI: errors and recovery](https://developers.openai.com/siwc/token-sharing-open-source/errors-and-recovery)
- [OpenAI: preview limitations](https://developers.openai.com/siwc/token-sharing-open-source/preview-limitations)
- [Aspire development documentation](https://aspire.dev/)

## Deferred work

Remote connectivity, hosted service operation, multiple mailboxes, multi-user access, a native desktop shell, provider-specific OAuth adapters, full mailbox history import, translation review, automated relationship summaries, campaign sequences, key inventory, and automatic approval are outside this version. These can evolve behind the existing module boundaries without coupling DISPATCH to a research application.
