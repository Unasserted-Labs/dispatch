# DISPATCH

DISPATCH is a local correspondence manager for contacts, campaigns, and email threads. People review and release messages; external agents can organize contacts and prepare drafts through MCP. An internal reply worker prepares suggestions when new correspondence arrives.

It runs independently of Research Atlas. An agent such as Codex can use ATLAS for research, bring a compact summary and source links into DISPATCH, and prepare outreach for review.

**The default delivery mode saves `.eml` files locally. It sends no external email.** Real SMTP delivery and IMAP monitoring require explicit configuration. The default AI provider is also a local demonstration template, with no model calls.

## What DISPATCH includes

- Persistent workspaces, contacts, research summaries, relationship notes, tags, languages, regions, and genres.
- Reusable tags, combined contact filters, optional saved filters, and explicit campaign membership.
- Campaign preparation before contact review, existing-draft attachment, an evidence-and-message review queue, and explicit release.
- Contact-rooted threads, conversation branches, original message history, and bounded agent context.
- Local mail capture, optional SMTP sending, and optional IMAP monitoring for new messages.
- Automatic reply preparation with Microsoft Agent Framework, using an explicitly selected ChatGPT connection or OpenAI API key.
- Workspace-scoped MCP connections with read-only or preparation access.
- The ATLAS app shell, resizable/collapsible sidebar, campaign folders, theme controls, settings layout, and local reusable components; a compiled local executable option.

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

1. Keep the default **Capture** delivery mode and **Demo** AI provider.
2. Add a contact with an example address, such as `creator@example.invalid`, research notes, source links, and reusable tags.
3. Filter and select contacts, then choose **Add to campaign**. Create a campaign directly; a permanent group is unnecessary.
4. Prepare personalized drafts immediately, or attach existing drafts. Contact review and a sending provider are not prerequisites for organizing or writing.
5. Open the campaign's **Review** tab. Review the contact evidence and the message together. Record your outreach decision, then approve the message separately.
6. Explicitly release selected approved messages. In Capture mode, Delivery entries become **Captured locally**, and `.eml` files appear in `captured-mail` under the data directory.
7. Use the inbound simulation controls to add an example response. A proposed reply appears inside its conversation for review; Demo replies are clearly marked placeholders.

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

The output includes the .NET runtime and built UI. The executable starts a local server and opens the **system browser**; v0 does not provide a native desktop window. Node.js and the .NET SDK are build requirements, not requirements for running the published executable.

For headless startup, pass `--no-browser` to the executable. The source scripts accept `-NoBrowser` in PowerShell and `--no-browser` in Bash:

```powershell
.\scripts\run-local.ps1 -NoBrowser
```

```bash
bash scripts/run-local.sh --no-browser
```

Headless mode only suppresses opening the browser. The worker still runs, and the private owner link remains available for pairing. **Sending, inbox polling, and reply preparation run only while the process is running.** Closing a browser tab leaves the process active; closing the terminal or stopping the executable stops it. V0 does not install an operating-system service.

## Configure AI

Choose a provider and model in Settings. Provider selection is explicit:

| Provider | Behavior |
|---|---|
| Demo | Produces a labeled local reply template; makes no inference request. |
| ChatGPT | Uses the connected account's granted, eligible ChatGPT plan usage. Sign in and load the account's model catalog. |
| OpenAI | Uses your configured OpenAI API key and separate API billing. |

For API-key use, set `OPENAI_API_KEY` or `OpenAI__ApiKey` in the process environment. During development you can instead set the `OpenAI:ApiKey` user secret on `src/Dispatch.Api/Dispatch.Api.csproj`.

DISPATCH supports **one saved ChatGPT connection in v0**. Authentication alone does not establish plan-usage permission or successful inference. Account eligibility and limits are controlled by OpenAI. DISPATCH does not fall back from a ChatGPT request to API billing. Review usage at [ChatGPT Settings → Usage](https://chatgpt.com/settings/usage).

The built-in AI worker prepares replies to incoming messages. It does not research recipients, automatically summarize every relationship, translate the whole inbox, or generate entire campaign strategies. Those workflows can be performed by an external agent using the preparation API.

## Configure email

Importing contacts, creating campaigns, writing drafts, reviewing evidence, and approving content work immediately without an email provider. Configure sending when you are ready for delivery, and receiving when you want inbox monitoring.

SMTP and IMAP configuration is read at application startup. Settings shows the active mode and status; it does not collect or return mailbox passwords.

| Environment variable | Default | Purpose |
|---|---|---|
| `Mail__LiveSendingEnabled` | `false` | Enable actual SMTP submission. |
| `Mail__ReceiveEnabled` | `false` | Enable monitoring of new IMAP inbox messages. |
| `Mail__From` | `capture@dispatch.local` | Single sender email address; configure your mailbox address for real mail. |
| `Mail__SmtpHost` | Empty | SMTP server hostname. |
| `Mail__SmtpPort` | `465` | Port 465 uses TLS on connect; other ports require STARTTLS. |
| `Mail__ImapHost` | Empty | IMAP server hostname. |
| `Mail__ImapPort` | `993` | Port 993 uses TLS on connect; other ports require STARTTLS. |
| `Mail__Username` | Empty | Shared mailbox login for SMTP and IMAP. |
| `Mail__Password` | Empty | Mailbox password or provider-supported app password. |

Set the corresponding `.NET` user-secret names with `:` instead of `__` for development, for example `Mail:Password`. Target the API project when using `dotnet user-secrets`. Published executables normally run outside the Development environment; use environment variables for them.

To activate a real mailbox, configure its sender, hosts, ports, and credentials, then explicitly enable the required flags and restart DISPATCH. Receiving and sending are independent: IMAP can be enabled while outgoing mail remains captured. Select the mailbox's destination workspace in Settings. V0 supports one configured mailbox and one destination workspace for incoming mail.

The first successful IMAP connection starts at the current inbox boundary. It monitors **new** mail and does not import historical messages. Unknown senders and ambiguous references are held for review. HTML-only messages, attachments, oversized content, and automated mail have limited handling; inspect those in the original mailbox.

Outgoing approval binds the reviewed content, recipient, schedule, conversation, and transport identity. Changing from Capture to SMTP or changing the sender requires reapproval. A reply invalidates pending outreach for that contact. An SMTP **Submitted** status means the SMTP server accepted the message; it does not prove inbox delivery or that the recipient read it.

If submission is interrupted, delivery can become **Unknown**. Check the original mailbox before preparing a replacement. DISPATCH does not automatically replay an uncertain send.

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

By default, data is stored beneath the current user's .NET local application-data directory at `Unasserted/Dispatch`, for example `%LOCALAPPDATA%\Unasserted\Dispatch` on Windows. Set `Dispatch__DataDirectory` to choose another directory. Only one DISPATCH server process can use a given directory.

The directory contains the SQLite database, captured messages, protected ChatGPT credentials and their protection keys, agent-token hashes, and the temporary private launch link. To back up or move an installation, stop DISPATCH and preserve the **whole directory**, including its protection keys. The database and local mail captures contain correspondence; they are not full-disk encrypted by DISPATCH.

| Environment variable | Purpose |
|---|---|
| `Dispatch__DataDirectory` | Override persistent local storage. |
| `Dispatch__Port` | Override the API port; default `5288`. |
| `Dispatch__UiOrigin` | Development browser origin; default is the API origin. Must use loopback HTTP with `127.0.0.1`. |
| `DISPATCH_API_URL` | Vite proxy target when developing against a different local API port. |
| `DISPATCH_URL` | Running API address used by the MCP bridge. |
| `DISPATCH_AGENT_TOKEN` | Scoped connection credential used by the MCP bridge. |

The application deliberately binds to loopback. Remote hosting, tunnels, multi-user accounts, and internet exposure are outside v0.

## Verify changes

From the repository root:

```bash
dotnet build src/Dispatch.Api/Dispatch.Api.csproj -c Release
npm --prefix src/Dispatch.Web ci --no-audit --no-fund
npm --prefix src/Dispatch.Web run build
python3 tests/smoke.py
python3 tests/campaign-review-smoke.py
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

DISPATCH is a single-user local application, with one configured mailbox, one saved ChatGPT connection, and up to 200 explicit recipients per campaign. Saved filters are optional. Legacy group operations remain available to older clients; campaigns do not implement multi-stage sequences or a visual workflow builder.

The application sends plain-text mail. Provider-specific OAuth, Gmail/Graph/Resend adapters, historical inbox import, attachment handling, full delivery/bounce tracking, automatic relationship summaries, translation review, Steam-key inventory, native desktop windows, hosted billing, and automatic message approval are not implemented.

Read [the architecture notes](docs/architecture.md) for module ownership, persistence, delivery states, and context boundaries, [the migration notes](docs/migration-and-campaign-repair.md) for existing workspaces and detached drafts, and [the UI source map](docs/atlas-ui-parity.md) for ATLAS parity.
