# DISPATCH

DISPATCH is a local creator outreach application. Use Codex or another MCP client to research creators, collect evidence and prepare campaigns in chat. Open the browser UI to inspect contacts, approve a batch, track conversations, reserve game keys and review results. No separate model login is required for MCP.

**New installations capture mail locally.** A release writes one `.eml` per message. External SMTP and IMAP are off, and the default Demo reply provider uses a local template.

**V2 starts fresh.** EF Core initializes `dispatch-v2.db`. There is no import from the prototype database. Create a new workspace and connection. Use a new data directory for isolated rehearsals.

- [Connect an agent and rehearse Degenerate Wizard](docs/agent-workflow.md)
- [Prepare a creator campaign and measure coverage](docs/outreach.md)
- [Configure and test a mailbox](docs/mail.md)
- [Review the architecture and approval boundaries](docs/architecture.md)

## Run locally

Install a stable **.NET 10 SDK**, **Node.js 22**, and npm. `global.json` starts at SDK `10.0.100` and rolls forward to an installed .NET 10 feature band. Python 3 is needed only for the integration checks.

From the repository root on Windows:

```powershell
.\scripts\run-local.ps1
```

On Linux:

```bash
bash scripts/run-local.sh
```

These scripts install the locked frontend dependencies, build the UI, and run the API with that UI embedded. The application listens on `http://127.0.0.1:5288` and opens a private browser launch link.

The launch link pairs that browser with the local owner session. If the browser does not open, the terminal prints the path to `owner-launch.txt`; open the URL inside it. The link is consumed after pairing. Restarting the application creates a new owner session and launch link. Use `127.0.0.1`, not `localhost`.

The scripts default `ASPNETCORE_ENVIRONMENT` to `Development` unless it is already set, so optional .NET user secrets are loaded. They inherit configured environment variables, including mail settings; running a script does not reset a previously enabled SMTP configuration.

### First walkthrough

1. Keep Capture and Demo selected. Create a workspace and approve a product with its public facts, store URL and supported languages. Leave unconfirmed release dates, assets and promotions out of approved facts.
2. In Settings, create a workspace preparation connection and copy the generated MCP configuration into your client. Ask it to collect example contacts, source URLs, recent videos and pitch preferences, then prepare a small wave in each creator's language. You can also enter examples manually using `example.invalid` addresses.
3. In Contacts, check the evidence. Confirm the address, invitation or opt-in, restrictions and your own outreach decision. Open the campaign and review the drafted messages. Preparation requires neither a provider nor an outreach decision.
4. Set a first-contact footer and a daily limit under Settings. Select **Review batch** in the campaign. Inspect the final bodies, evidence, addresses and held reasons. Deselect any rows you want to skip and approve the remaining selection once. A change to the preview requires a refresh.
5. Check Delivery and the local `captured-mail` folder. Simulate a response and inspect Inbox. A request for a key or a paid placement needs an owner decision. To test inventory, use only synthetic keys in Capture mode.
6. Use Analytics to verify coverage and enter campaign-level daily wishlist totals from your store reports. Unverified coverage stays separate.

Campaign membership is explicit and can be edited before release. Changing tags or saved filters never silently expands a campaign. Existing personalized drafts can be attached without generating replacements. Template variables are `{{name}}`, `{{language}}`, and `{{region}}`.

A public professional address, an invitation to submit games, and your decision to contact someone are recorded separately. **Review contact** shows the evidence beside those decisions; a published address does not need to be mislabeled as an opt-in. Research agents can propose classifications but cannot authorize outreach, approve messages, or release them.

Routine tag and research-note edits preserve message approval. Changing recipient identity, message content, material contact restrictions/evidence, or sending identity requires a new review. The delivery worker rechecks the approved communication immediately before submission.

### Develop with Aspire

```bash
npm install -g @microsoft/aspire-cli@17.0.1
aspire run
```

Aspire 17 requires its CLI bundle, including when building the AppHost as part of the solution. The pinned CLI matches the AppHost packages. See the [official CLI installation guide](https://aspire.dev/get-started/install-cli) for prerequisites and installation options.

The repository's `aspire.config.json` selects `src/Dispatch.AppHost`. In Visual Studio, select `Dispatch.AppHost` as the startup project and the `http` launch profile, just as in ATLAS. You can also start it with `dotnet run --project src/Dispatch.AppHost --launch-profile http` after installing the CLI.

DISPATCH reserves its own development ports so it can run alongside ATLAS:

| Resource | DISPATCH | ATLAS reference |
| --- | --- | --- |
| Aspire dashboard | 15889 | 15888 |
| Aspire OTLP (gRPC) | 18989 | 18889 |
| Aspire resource service | 18990 | 18890 |
| API | 5288 | 5188 |
| Vite | 5174 | 5173 |

Open the dashboard at `http://localhost:15889`. Wait for the API and Vite resources to start, then use the private owner launch link (if the browser opened before Vite was ready, refresh it). The API and browser use `127.0.0.1`. The regular local-run scripts do not require Aspire.

The API uses the same Aspire service-default conventions as ATLAS for service discovery, health checks, metrics, traces, and logs. It exports telemetry only when an OTLP endpoint is configured. Databases, application state, and ports remain independent.

CI also launches the real AppHost and checks the dashboard, API, Vite proxy and local browser pairing, with isolated data and external mail disabled.

For separate terminals, start Vite with `npm --prefix src/Dispatch.Web run dev`, and run the API with `Dispatch__UiOrigin=http://127.0.0.1:5174`. The Vite server proxies API and authentication requests to the local backend.

## Build a standalone executable

Windows:

```powershell
.\scripts\publish-standalone.ps1 -Runtime win-x64
.\artifacts\win-x64\Dispatch.exe
```

Linux:

```bash
bash scripts/publish-standalone.sh linux-x64
./artifacts/linux-x64/Dispatch
```

The output includes the .NET runtime and built UI. The executable starts a local server and opens the **system browser**. Node.js and the .NET SDK are build requirements, not requirements for running the published executable.

For headless startup, pass `--no-browser` to the executable. The source scripts accept `-NoBrowser` in PowerShell and `--no-browser` in Bash:

```powershell
.\scripts\run-local.ps1 -NoBrowser
```

```bash
bash scripts/run-local.sh --no-browser
```

Headless mode only suppresses opening the browser. The worker still runs, and the private owner link remains available for pairing. **Sending, inbox polling, and reply preparation run only while the process is running.** Closing a browser tab leaves the process active; closing the terminal or stopping the executable stops it. It runs as a foreground process.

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

Open **Settings → AI & mailbox**. Enter sender, login, password, SMTP and IMAP details. **Test connection** checks the form without sending or saving. Choose the receiving workspace and select **Save provider & mailbox**. Changes apply immediately. See the [mail guide](docs/mail.md) for optional host configuration and connection checks. Incoming sync can run with capture enabled. Live SMTP requires healthy Inbox and Sent synchronization for the selected workspace. An interrupted SMTP submission is marked **Unknown** for reconciliation. Check the mailbox before preparing a replacement.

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

See [the agent workflow guide](docs/agent-workflow.md) for client configuration, exact operations, payload examples, and the human review handoff.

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

## Verify changes

From the repository root:

```bash
dotnet build src/Dispatch.Api/Dispatch.Api.csproj -c Release
npm --prefix src/Dispatch.Web ci --no-audit --no-fund
npm --prefix src/Dispatch.Web run build
python3 tests/smoke.py
python3 tests/campaign-review-smoke.py
python3 tests/outreach-smoke.py
python3 tests/inventory-smoke.py
python3 tests/degenerate-wizard.py
# Linux with OpenSSL
python3 tests/mail-loopback.py
```

To build the whole solution, install `@microsoft/aspire-cli@17.0.1` as shown above, then run `dotnet build Dispatch.slnx -c Release`. On Windows, `python tests/smoke.py` is equivalent when Python is on PATH. Integration checks use isolated temporary data and local capture; no real mailbox or model account is required. Live SMTP/IMAP and ChatGPT authentication require separate testing with a configured account.

Browser checks use the real application with an isolated data directory. Build the embedded UI and install Playwright's browser before running them:

```bash
dotnet build src/Dispatch.Api/Dispatch.Api.csproj -c Release -p:DispatchEmbedUi=true
npm --prefix tests/Dispatch.Browser ci --no-audit --no-fund
node tests/Dispatch.Browser/node_modules/playwright/cli.js install chromium
npm --prefix tests/Dispatch.Browser test
```

Build the frontend first using the earlier commands. Linux environments may need Playwright's browser system dependencies. `PLAYWRIGHT_CHROMIUM_EXECUTABLE` can select an existing Chromium executable instead of the managed browser. Browser diagnostics are written under `tests/Dispatch.Browser/test-results`.

## Current boundaries

One local owner, one configured mailbox, one ChatGPT connection and up to 200 explicit campaign members. The process must stay running to poll mail and deliver queued messages. The included mail adapter uses password authentication over TLS and sends plain text. Use the original mailbox for attachments, detailed bounce inspection and uncertain delivery. The external agent handles research and translation. Steamworks attribution is entered manually. There is no direct key generation or automatic creator verification.

### Upgrading creator research

On startup with pending migrations and an existing database, Dispatch uses SQLite online backup and checks integrity and foreign keys before migrating. A failed check stops startup. Keep the private `backups/pre-upgrade-*.db` files with the rest of the protected data directory. They include correspondence. They do not contain the separate protection key ring.

The repair keeps all proposals. It supersedes evidence for replaced addresses, earlier owner-reviewed findings and duplicate pending work. Prohibitions take precedence over positive research. Tags alone preserve reviews. The upgrade never infers creator identity, selection or contact permission from tags or notes. Add manual routes only from verified research.

To roll back, stop Dispatch and preserve the entire current directory first. In a separate copy of that directory move the database and any matching `-wal` and `-shm` files aside. Copy the verified snapshot into that copy as `dispatch-v2.db`, keeping the original keys. Start the matching prior build against the copy with external mail disabled. Check contacts, campaigns, pending work and delivery history before reconnecting mail. Reconcile anything sent since the snapshot to prevent duplicate delivery.
