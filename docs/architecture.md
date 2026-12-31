# Dispatch architecture

One .NET process owns the mailboxes. The React app uses a paired browser session. The stdio MCP server uses a revocable bearer token and forwards typed operations to the same local command handler. A worker for each account polls mail and processes due jobs even when both clients are closed. Shutdown stops work until the next launch.

## Local state

The default root is the operating system’s local application data directory under `Unasserted/DispatchMailboxV1`. To isolate a test run, pass `--Dispatch:DataDirectory=/path/to/test` and `--Dispatch:Port=5296`. The application always creates a `DispatchMailboxV1` child. Back up the entire directory with the process stopped. Windows key protection is bound to the current user. Restrict filesystem permissions and protect the backup.

The root contains a process lock, protection keys and, by default, a shared SQLite database with mailbox-scoped EF Core queries. The temporary launch link pairs one browser and is deleted after use. A restart requires a fresh link. Treat that file as a credential. Mail history, instructions and drafts are local plaintext. Provider secrets use Data Protection. Only a hash of each MCP token is retained.

The owner creates an account with a fixed email address. To change identities, create a fresh mailbox. Commands from an old tab must match the active mailbox ID. Switching accounts cancels the previous selection’s running inference. Queued jobs and scheduled deliveries stay with their original mailbox and can still run. Automatic mail polling runs about once a minute and continues when submissions are paused.

## Commands and permissions

| Surface | Available operations |
| --- | --- |
| Read | Status, setup status, effective capabilities, activity, local search, conversation, contacts and task outcomes |
| Draft | Save or replace a local draft. Changing a draft gives it a new ID. |
| Contacts | Save an address book entry. Owner-only restrictions survive edits. |
| Configure | Request owner setup, inspect or update versioned instructions and delayed checks, pause or resume the agent |
| Delegate | Assign one task, append context to a queued task or cancel it. Only the requester or owner can change it. |
| Send | Submit the client’s own same-thread draft to the original correspondent, subject to current delivery policy |
| Owner | Pair a browser, select accounts, enter credentials, authorize providers, grant scopes, set agent authority, control delivery, clear history and resolve decisions |

All grants require read. Delegating or sending requires draft. The owner chooses the ceiling for automation. A client without send permission can delegate only draft work and cannot change standing behavior for an automatic sender. If it supplied instructions or a schedule earlier, an owner must review and save them again before expanding authority. Recheck the original requester and standing permissions before acting.

## Mail and jobs

- Import bounded pages and their opaque checkpoints in one database transaction. Provider references and Message-ID checks prevent duplicates. Historical imports never queue replies. The UI reads pages of 25 conversations and 10 messages. Search uses locally cached text. Retention is based on import time.
- A new eligible message can trigger an immediate job and one delayed check. The delay is 5 minutes to 7 days, or zero to disable. An MCP assignment can use an explicit due time in Unix milliseconds. The queue stores the requester, thread, source message, instruction version, delivery mode and permission ceiling. Configuration changes cancel outstanding work. Pausing holds work.
- Each attempt requests one proposal using the latest message, instructions and task. A bounded GetThread request can consume a second model turn and force human review. Long messages and flagged requests go to review. Mail never defines tools or recipients. The model cannot open a network connection or edit the database through Dispatch. A text-only model can suggest a draft. Rule-based screening can miss unsafe content. Use draft-only mode where a wrong reply would matter.
- The runner releases its command lock during inference and checks the current account, grant, task, message and restrictions again. Automatic live replies need current Inbox and Sent visibility. A changed thread, manual reply or block cancels stale work. The mailbox budget limits attempts per hour. Retryable inference failures allow up to three attempts. The budget is a request count, not a currency cap.
- Submission records an immutable envelope and a durable submitting state before invoking the transport. Capture, provider acceptance, delivery confirmation, failure and uncertainty are distinct. The included live transports report acceptance, without proof of final delivery. Never automatically resubmit after an ambiguous outcome. A matching Sent item can resolve uncertainty. On restart, an interrupted submission becomes unknown. Other interrupted inference is cancelled for review.
- Activity records IDs, source, action and outcome. Inspect the associated thread or task for context. Opt-out detection is conservative and language-dependent. Owners can block an address from Contacts. Do not use this application for unsolicited bulk outreach.

## Verification

Build the UI first. Use a checkout with .NET 10, Node 22 and Python 3.12. The browser test uses Playwright Chromium. The loopback TLS fixture uses OpenSSL on Linux.

```sh
npm --prefix src/Dispatch.Web ci
npm --prefix src/Dispatch.Web run build
dotnet build tests/Dispatch.Contracts -c Release -p:DispatchEmbedUi=true
dotnet run --project tests/Dispatch.Contracts -c Release --no-build
python tests/verify.py
python tests/mail-loopback.py
python tests/server.py
npm --prefix tests/Dispatch.Browser ci
npm --prefix tests/Dispatch.Browser exec -- playwright install --with-deps chromium
npm --prefix tests/Dispatch.Browser test
```

To test an extracted standalone app, set `DISPATCH_EXECUTABLE` to its absolute path before running the Python and browser checks. The tests create temporary mailboxes. Only the TLS fixture authorizes SMTP delivery, to a local server with no relay. The provider suite uses controlled HTTP responses, including expired authorization, pagination and interrupted streams. See [live checks and provider limitations](providers.md#controlled-account-checklist).

For development with Aspire, install the CLI version in the [workflow](../.github/workflows/verify.yml) and run `dotnet run --project src/Dispatch.AppHost`. Vite proxies browser requests on port 5174. The API listens on 127.0.0.1 port 5288.
