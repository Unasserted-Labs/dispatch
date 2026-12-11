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

Each workspace contains contacts, saved filters, campaign folders, contact review proposals, campaigns with explicit contact membership, threads, messages, drafts, deliveries, quarantined inbox items, reply jobs, and an audit trail. Legacy groups remain for compatibility. Contacts are the durable relationship root. Threads belong to one contact and can optionally point to a parent thread belonging to that same contact. A thread can also belong to a campaign.

SQLite stores each workspace as a versioned JSON aggregate, plus application settings. A mutation loads a fresh aggregate and commits its updated state and queued work together in one transaction. A failed command or invalid batch does not retain partially changed workspace objects. An exclusive process lock prevents a second server from using the same directory.

This is a deliberately small local storage model. It is not an indexed relational CRM schema and is not optimized for very large histories or concurrent server instances. Future storage changes should preserve command semantics and the atomic relationship between state and durable jobs.

Workspace schema upgrades preserve original documents in SQLite before changing them. Unknown future schema versions are rejected. See [migration and repair](migration-and-campaign-repair.md) for how existing data and detached drafts are handled.

Entity updates require their current `version`. A stale version produces a conflict rather than overwriting newer work. Workspace revisions identify overall mutations. Audit entries record actors, operation names, and affected identifiers; they are operational history, not a cryptographically tamper-evident ledger.

## Contact organization and review

Tags are reusable contact properties. Combined language, region, tag, genre, and review-status filters select contacts; a saved filter is optional. Campaign membership stores explicit IDs and does not track later filter changes. Legacy group operations remain compatible and migrate to saved filters without deleting the source records.

Contact review separates address verification, recipient submission preferences, and the owner's outreach authorization. An agent can propose evidence and classification. Only the owner can accept or correct the proposal, authorize outreach, or clear suppression. A public business address with an unstated submission policy is representable without a false opt-in claim.

Eligibility requires an approved owner decision and no blocking restriction or suppression. An invalid address or explicit no-pitches preference blocks delivery. Address verification remains a distinct fact; migration does not invent verification for old contacts. Individual evidence and exceptions remain intact during bulk review.

## Campaign preparation

A campaign can start with a name, instructions, and explicit contacts. Groups and templates are optional. Contacts awaiting review may be members and receive drafts; eligibility gates delivery readiness rather than organization and writing. Templates expand to one unapproved draft per member, and preparation is repeatable without replacing personalized drafts.

Existing drafts can be explicitly attached by ID and version after checking their contact/thread relationship. Attachment does not rewrite content or create another message. Membership can change before release; released membership is protected. Folder and saved-filter changes do not alter an approved communication.

The campaign status read combines recipient counts, draft and delivery states, per-contact blockers, replies, and actionable next steps. The UI exposes Overview, Review, Delivery, and Replies. Contact evidence and the draft are presented together while authorization and message approval remain separate decisions.

## Approval and delivery

Preparation, approval, and release are separate transitions. Agent grants expose preparation only. The owner can approve reviewed drafts and release the selected versions to the durable queue.

Approval hashes include the draft identity/version, recipient, subject/body, schedule, material contact policy version, thread version, and transport identity. Tags, saved filters, folders, and unrelated research or relationship notes do not invalidate approval. Recipient identity, restrictions, authorization, or withdrawn evidence do. The delivery worker rechecks eligibility and approval immediately before submission. Switching from local capture to SMTP changes transport identity and requires a new review.

Preparation and content review do not require a sending provider. Capture remains the default local delivery transport. Real SMTP and IMAP are independently configured later.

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
