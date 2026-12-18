# Architecture

DISPATCH is a local modular monolith: one API process owns persistent workspace state, background work, and the delivery boundary. The UI and MCP bridge invoke the same application commands. External agents coordinate DISPATCH with other tools; DISPATCH has no dependency on ATLAS or its database.

## Code map

| Path | Responsibility |
|---|---|
| `src/Dispatch.Api/Domain` | Workspace entities, validation, eligibility, contact filters, versions, approval hashing. |
| `src/Dispatch.Api/Application` | Shared command/read service, inbox routing, delivery and reply workers. |
| `src/Dispatch.Api/Persistence` | SQLite workspace/settings storage and process ownership. |
| `src/Dispatch.Api/Mail` | Mail configuration, local capture/SMTP transport, IMAP synchronization. |
| `src/Dispatch.Api/Agents` | ChatGPT authentication, Responses API adapter, reply drafting with Microsoft Agent Framework. |
| `src/Dispatch.Api/Security` | Browser pairing and hashed, workspace-scoped agent grants. |
| `src/Dispatch.Api/Integrations` | Stdio MCP bridge, operation discovery, and example payloads. |
| `src/Dispatch.Web` | React/TypeScript application, API client, and Vite development server. |
| `packages/ui` | Local React primitives extracted from ATLAS; no external published package. |
| `src/Dispatch.AppHost` | Aspire development orchestration. |
| `src/Dispatch.ServiceDefaults` | ATLAS service-discovery, health, and OpenTelemetry conventions. |
| `scripts` | Local launch and standalone publishing. |

The logical modules currently share an API assembly. Splitting them into separate deployable services is unnecessary for this version.

## Runtime and interfaces

The normal API process starts three loops: delivery, inbox polling, and reply preparation. They run while the process is alive. The executable can open a browser or run with `--no-browser`; neither mode installs a background service.

The production-style local build embeds the React assets into the API assembly. Aspire development uses Vite on port 5174 and the API on port 5288. The shared UI package is a local package dependency, not a separately published registry package or a change to the ATLAS repository.

The HTTP interfaces are:

| Interface | Authentication and use |
|---|---|
| `GET /health`, `GET /alive` | Local health and liveness checks. |
| `POST /session` | Consume the private bootstrap link and establish the owner browser session. |
| `/api/workspaces`, `/api/action`, `/api/settings`, `/api/connections` | Paired owner browser. |
| `/auth/start`, `/auth/callback`, `/auth/disconnect`, `/api/models` | ChatGPT connection lifecycle; initiation and management require the owner. |
| `GET /agent/catalog`, `POST /agent/action` | Bearer grant scoped to exactly one workspace. |

Owner mutations require the `X-Dispatch-UI: 1` header. The server validates the loopback host and allowed browser origin. A separate stdio process started with `--mcp` forwards requests to the agent endpoints. It does not start another API or open the workspace database.

## Data model and persistence

EF Core initializes a new SQLite database named `dispatch-v2.db` in WAL mode. Migrations live in `Persistence/Migrations`. Prototype snapshots and groups have no compatibility layer. The data directory has an exclusive process lock. Back up the entire directory, including local data protection keys, with the process stopped.

Workspace-scoped rows hold contacts, channels, content observations, products and revisions, campaigns, ordered recipients, draft versions, delivery records, conversations, letters, mailbox occurrences, cursors, reply jobs, owner policies, inventory, coverage and attribution. Small value lists are stored as JSON. Worker lookups first check for queued deliveries or pending replies. A workspace command then loads its graph, checks versions, synchronizes membership rows and commits changes together. Network calls happen outside the transaction. The owner UI still loads a workspace snapshot, so a large mailbox can increase memory and query time.

Use the current entity version when updating a record. A stale version returns a conflict. For operations that support idempotency, keep the same request ID across retries and use a fresh one for changed selections.

## Contact organization and review

Tags are reusable contact properties. Combined language, region, tag, genre, and review-status filters select contacts; a saved filter is optional. Campaign membership stores explicit IDs and does not track later filter changes.

Contact review separates address verification, recipient submission preferences, and the owner's outreach authorization. An agent can propose evidence and classification. Only the owner can accept or correct the proposal, authorize outreach, or clear suppression. A public business address with an unstated submission policy is representable without a false opt-in claim.

Eligibility requires an approved owner decision and no blocking restriction or suppression. An invalid address or explicit no-pitches preference blocks delivery. Address verification remains a distinct fact. Individual evidence and exceptions remain intact during bulk review.

## Campaign preparation

A campaign can start with a name, instructions, and explicit contacts. A template is optional. Contacts awaiting review may be members and receive drafts; eligibility gates delivery readiness rather than organization and writing. Templates expand to one unapproved draft per member, and preparation is repeatable without replacing personalized drafts.

Existing drafts can be explicitly attached by ID and version after checking their contact/thread relationship. Attachment does not rewrite content or create another message. Membership can change before release; released membership is protected. Folder and saved-filter changes do not alter an approved communication.

The campaign status read combines recipient counts, draft and delivery states, per-contact blockers, replies, and actionable next steps. The UI exposes Overview, Review, Delivery, and Replies. Contact evidence and the draft are presented together while authorization and message approval remain separate decisions.

## Approval and delivery

The external agent can propose decisions, prepare drafts and check status. Owner controls are enforced by the shared command service. `preview_release` returns an expiring digest of current campaign, policy, sender, evidence and rendered messages. `approve_and_queue` rechecks this preview and selected versions in one transaction. A receipt handles identical retries, even after a restart. Held rows cannot enter a batch. Individual approval and queueing remain available for correspondence and separately reviewed inventory.

The first-touch campaign guard checks for verified invitation or opt-in evidence, owner authorization, restrictions, earlier correspondence, duplicates, product approval when linked, incomplete drafts and the live footer. A workspace pause holds queued mail. The rolling live cap defaults to 25. Approval hashes bind the draft, recipient, material policy, schedule, thread, linked product revision, inventory reservation, footer and transport. The worker revalidates before claiming a delivery.

An owner imports inventory under a product. A workspace-specific HMAC detects duplicates. ASP.NET Data Protection protects key material and the HMAC secret. The worker substitutes a reserved value just before transport. Captures require synthetic inventory. Live reservations require an incoming message in the recipient's thread. Drafts and history keep an opaque placeholder. Keep raw keys out of ordinary profiles, free text, notes and agent input.

| State | Meaning |
|---|---|
| Draft | Editable, unapproved content. |
| Approved | Owner reviewed this content and context; it is still held. |
| Queued | The owner released this version; it waits until its due time. |
| Sending | A worker claimed the delivery and is attempting submission. |
| Captured | Saved locally as an `.eml` file; no external email. |
| Submitted / Sent | SMTP accepted the delivery; the corresponding draft is marked Sent. |
| Cancelled | A pending draft/delivery was canceled or its approval became invalid. |
| Rejected | SMTP refused the message. Review and approve a new version before resubmitting. |
| Unknown | Submission may have occurred, but success could not be confirmed. |

`notBefore` is a UTC scheduling constraint after explicit approval and release. It does not grant permission by itself. Sending is paced by the worker rather than firing every queued message in one network burst.

SMTP submission cannot be guaranteed exactly once. A crash or connection failure during sending can leave uncertainty. Startup recovery marks in-flight work Unknown and avoids automatic replay; the user must inspect the mailbox before deciding whether to prepare a replacement. Stable delivery IDs and message IDs support inspection without pretending to prove remote delivery.

## Inbound mail and reply preparation

The [mail adapter](mail.md) monitors Inbox and Sent with independent cursors and a bounded optional history import. Transport requires both folders to be healthy before live submission. Temporary refusals can retry twice with a delay. Ambiguous acknowledgements are never automatically replayed. The owner can test authentication and folder access with `POST /api/mail/test` without sending mail.

Routing uses sender identity and message references. Unknown contacts and conflicting references go to quarantine. HTML becomes text, attachment content stays in webmail, and recognized game keys are masked. A new inbound message or a webmail response supersedes pending work for that recipient. Explicit or possible opt-outs suppress outreach. Interest, key requests, sponsorship, coverage and uncertain opt-outs enter the decision queue.

Ordinary new replies can create a job carrying the thread version. Manual mode disables jobs. The default worker produces a draft with a local demonstration template or an explicitly configured model. A narrowly scoped FAQ rule can queue the owner's exact text once for a matching direct reply. The model has no delivery tools. Stale generated responses are discarded and interrupted jobs require explicit retry.

## Context boundaries

`get_context` includes the selected contact profile, research summary, relationship notes, source links, workspace instructions, campaign instructions, and the current thread. It returns at most 12 recent messages, with each body excerpt capped at 1,800 characters, and reports omitted history. It also exposes a small list of other thread headers for the same contact.

Original message bodies remain available through the paginated `get_thread_messages` read. Other contacts and the raw research corpus are excluded. Relationship summaries and notes are stored explicitly; the app does not maintain automatic rolling summaries.

## Authentication and credentials

Owner browser access uses a one-time local launch token followed by an HTTP-only session cookie. Agent credentials are generated per named workspace connection, shown once, stored as hashes, and revocable by the owner.

ChatGPT credentials use ASP.NET Data Protection and local protection keys. The application uses the official dynamic-registration, PKCE, and ID-token validation flow, checks granted plan-usage permission, serializes token refresh, and uses the account's model catalog. One saved connection is supported. Do not interpret a Connected indicator as proof that an inference request has succeeded.

Both ChatGPT and API-key inference use a stateless, streamed Responses request. Provider selection is explicit; failure does not switch billing paths. The adapter requires successful stream completion before returning a usable draft. The user can manage ChatGPT usage at `https://chatgpt.com/settings/usage`.

The owner can configure mailbox and API credentials in Settings. A protected SQLite setting takes precedence over host defaults. Saving waits for active mailbox operations, replaces the runtime and triggers a fresh sync before live sending. The browser and agent API do not return them. Protect the whole data directory, including database, captures, and protection keys; credential protection is not full-database encryption.

Official integration references:

- [OpenAI: registration and sign-in](https://developers.openai.com/siwc/token-sharing-open-source/sign-in)
- [OpenAI: models and inference](https://developers.openai.com/siwc/token-sharing-open-source/models-and-inference)
- [OpenAI: errors and recovery](https://developers.openai.com/siwc/token-sharing-open-source/errors-and-recovery)
- [OpenAI: preview limitations](https://developers.openai.com/siwc/token-sharing-open-source/preview-limitations)
- [Aspire development documentation](https://aspire.dev/)

## Scope

DISPATCH runs locally with one owner and one active mailbox. Larger deployments, mailbox OAuth adapters, automatic Steamworks data ingestion, multi-stage sequences, and hosted service operation remain outside this release.
