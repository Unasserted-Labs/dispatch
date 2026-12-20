# Run and maintain DISPATCH

## First walkthrough

1. Keep Capture and Demo selected. Create a workspace and approve a product with its public facts, store URL and supported languages. Leave unconfirmed release dates, assets and promotions out of approved facts.
2. In Settings, create a workspace preparation connection and copy the generated MCP configuration into your client. Ask it to collect example contacts, source URLs, recent videos and pitch preferences, then prepare a small wave in each creator's language. You can also enter examples manually using `example.invalid` addresses.
3. In Contacts, check the evidence. Confirm the address, invitation or opt-in, restrictions and your own outreach decision. Open the campaign and review the drafted messages. Preparation requires neither a provider nor an outreach decision.
4. Set a first-contact footer and a daily limit under Settings. Select **Review batch** in the campaign. Inspect the final bodies, evidence, addresses and held reasons. Deselect any rows you want to skip and approve the remaining selection once. A change to the preview requires a refresh.
5. Check Delivery and the local `captured-mail` folder. Simulate a response and inspect Inbox. A request for a key or a paid placement needs an owner decision. To test inventory, use only synthetic keys in Capture mode.
6. Use Analytics to verify coverage and enter campaign-level daily wishlist totals from your store reports. Unverified coverage stays separate.

Campaign membership is explicit and can be edited before release. Changing tags or saved filters never silently expands a campaign. Existing personalized drafts can be attached without generating replacements. Template variables are `{{name}}`, `{{language}}`, and `{{region}}`.

A public professional address, an invitation to submit games, and your decision to contact someone are recorded separately. **Review contact** shows the evidence beside those decisions; a published address does not need to be mislabeled as an opt-in. Research agents can propose classifications but cannot authorize outreach, approve messages, or release them.

Routine tag and research-note edits preserve message approval. Changing recipient identity, message content, material contact restrictions/evidence, or sending identity requires a new review. The delivery worker rechecks the approved communication immediately before submission.

## Configure AI

Choose a provider and model in Settings. Provider selection is explicit:

| Provider | Behavior |
|---|---|
| Demo | Produces a labeled local reply template; makes no inference request. |
| ChatGPT | Uses the connected account's granted, eligible ChatGPT plan usage. Sign in and load the account's model catalog. |
| OpenAI | Uses your configured OpenAI API key and separate API billing. |

To use an API key, open **Settings → AI & mailbox**, select **OpenAI API**, enter a model ID and key, then save. To forget the key, switch to Demo, check **Forget OpenAI API key on this device** and save. Alternatively, set `OPENAI_API_KEY` or `OpenAI__ApiKey` in the process environment. During development you can instead set the `OpenAI:ApiKey` user secret on `src/Dispatch.Api/Dispatch.Api.csproj`.

DISPATCH supports **one saved ChatGPT connection**. Authentication alone does not establish plan-usage permission or successful inference. Account eligibility and limits are controlled by OpenAI. DISPATCH does not fall back from a ChatGPT request to API billing. Review usage at [ChatGPT Settings → Usage](https://chatgpt.com/settings/usage).

The built-in AI worker prepares replies to incoming messages. It does not research recipients, automatically summarize every relationship, translate the whole inbox, or generate entire campaign strategies. Those workflows can be performed by an external agent using the preparation API.

## Configure email

Open **Settings → AI & mailbox**. Enter sender, login, password, SMTP and IMAP details. **Test connection** checks the form without sending or saving. Choose the receiving workspace and select **Save provider & mailbox**. Changes apply immediately. See the [mail guide](mail.md) for optional host configuration and connection checks. Incoming sync can run with capture enabled. Live SMTP requires healthy Inbox and Sent synchronization for the selected workspace. An interrupted SMTP submission is marked **Unknown** for reconciliation. Check the mailbox before preparing a replacement.

Workspace delivery rules include a pause switch, a rolling 24-hour limit for live submissions, a first-contact footer and the incoming reply mode. Choose **Manual or MCP only** to disable automatic drafting, **Prepare drafts for review** for suggestions, or **Answer one exact FAQ automatically** for a single approved answer in a selected campaign. Exact matching is limited to direct replies in verified threads and is tied to the approved product and sender. Model output always requires review.

## Connect an external agent

Create a named connection in Settings for the chosen workspace. Select read-only or preparation access and copy the generated client configuration. It includes the actual executable/DLL path and current API port. Keep it private: it contains the token shown only at creation.

The MCP process is a small stdio bridge to the running application. For a standalone installation, configure your client to launch `Dispatch --mcp` (or `Dispatch.exe --mcp`) with:

```text
DISPATCH_URL=http://127.0.0.1:5288
DISPATCH_AGENT_TOKEN=<the connection token>
```

For a development build, the equivalent command is:

```bash
dotnet /absolute/path/to/dispatch/src/Dispatch.Api/bin/Release/net10.0/Dispatch.Api.dll --mcp
```

The main DISPATCH process must already be running. The bridge does not open another database or start a second mail worker. Agent connections cannot approve, release, send, change contact permission, clear suppression, select providers, or retrieve credentials.

See [the agent workflow guide](agent-workflow.md) for client configuration, exact operations, payload examples, and the human review handoff.

## Storage and configuration

By default, data is stored beneath the current user's .NET local application-data directory at `Unasserted/DispatchV2`, for example `%LOCALAPPDATA%\Unasserted\DispatchV2` on Windows. Set `Dispatch__DataDirectory` to choose another directory. Only one DISPATCH server process can use a given directory.

The directory contains the SQLite database, protected game keys, captured messages, protected ChatGPT credentials and their protection keys, agent-token hashes, and the temporary private launch link. To back up or move an installation, stop DISPATCH and preserve the **whole directory**, including its protection keys. The database and local mail captures contain correspondence; they are not full-disk encrypted by DISPATCH.

| Environment variable | Purpose |
|---|---|
| `Dispatch__DataDirectory` | Override persistent local storage. |
| `Dispatch__Port` | Override the API port; default `5288`. |
| `Dispatch__UiOrigin` | Development browser origin; default is the API origin. Must use loopback HTTP with `127.0.0.1`. |
| `DISPATCH_API_URL` | Vite proxy target when developing against a different local API port. |
| `DISPATCH_URL` | Running API address used by the MCP bridge. |
| `DISPATCH_AGENT_TOKEN` | Scoped connection credential used by the MCP bridge. |

The application deliberately binds to loopback. Remote hosting, tunnels, multi-user accounts, and internet exposure are outside this release.

## Current boundaries

One local owner, one configured mailbox, one ChatGPT connection and up to 200 explicit campaign members. The process must stay running to poll mail and deliver queued messages. The included mail adapter uses password authentication over TLS and sends plain text. Use the original mailbox for attachments, detailed bounce inspection and uncertain delivery. The external agent handles research and translation. Steamworks attribution is entered manually. There is no direct key generation or automatic creator verification.

### Upgrading creator research

On startup with pending migrations and an existing database, Dispatch uses SQLite online backup and checks integrity and foreign keys before migrating. A failed check stops startup. Keep the private `backups/pre-upgrade-*.db` files with the rest of the protected data directory. They include correspondence. They do not contain the separate protection key ring.

The repair keeps all proposals. It supersedes evidence for replaced addresses, earlier owner-reviewed findings and duplicate pending work. Prohibitions take precedence over positive research. Tags alone preserve reviews. The upgrade never infers creator identity, selection or contact permission from tags or notes. Add manual routes only from verified research.

To roll back, stop Dispatch and preserve the entire current directory first. In a separate copy of that directory move the database and any matching `-wal` and `-shm` files aside. Copy the verified snapshot into that copy as `dispatch-v2.db`, keeping the original keys. Start the matching prior build against the copy with external mail disabled. Check contacts, campaigns, pending work and delivery history before reconnecting mail. Reconcile anything sent since the snapshot to prevent duplicate delivery.
