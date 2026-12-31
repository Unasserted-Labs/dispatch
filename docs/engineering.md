# Following one message through Dispatch

## 1. Boundaries

Start at Dispatch.Api/Program.cs. The HTTP owner endpoint and the MCP stdio bridge both reach Mailbox.Execute. The owner uses a paired browser session. MCP uses a grant tied to one mailbox. Read Dispatch.Application/Grants.cs before adding an operation. The application calls the provider registry, Dispatch.Infrastructure (mail), Dispatch.Agents (model) and Dispatch.Persistence. Domain holds the shared validation rules. These libraries deploy together.

## 2. Storage

The default database is DispatchMailboxV1/dispatch.sqlite under the configured data directory. New installations need no database service. Keep this directory private. Message bodies are stored as plain text. Protect the data protection keys alongside backups. The older per-mailbox SQLite preview files are separate and are not imported automatically. Switching providers selects another store and does not transfer data.

To use PostgreSQL set Database__Provider=PostgreSQL and supply Database__ConnectionString via the host's secret configuration. Use a dedicated database and a role that can migrate its schema. Run one host per database, with a persistent private data directory. The selection controls foreground commands and MCP access. Each mailbox retains its own worker. Account metadata and the current selection are in Accounts. Global query filters scope every other entity to a mailbox, including credentials and work. Each short operation uses a fresh context. Atomic groups reuse a context until commit. Sequence is the deterministic tie-breaker for messages with identical timestamps.

From src/Dispatch.Persistence with dotnet-ef 10 installed, generate both migration sets on each schema change (Bash).

```sh
export DesignTimeTools=true
dotnet ef migrations add ChangeSqlite --context SqliteContext -o Migrations/Sqlite
dotnet ef migrations add ChangePostgres --context PostgresContext -o Migrations/Postgres
```

Run python tests/verify.py after a Release build. Repeat with DISPATCH_TEST_POSTGRES set to a disposable server connection without Database. Tests create randomly named databases and require create database permission. Use an ephemeral server.

## 3. Worker loop

MailboxWorker starts a Run loop for each account. It calls TickHere before waiting for more work. Sync calls the configured reader, normalizes messages and stores each page with its checkpoint. Import checks duplicates and restrictions before Trigger queues inbound or scheduled work. The worker takes a due job, checks the current grants and conversation, claims the queued row and releases the mailbox gate during inference. It checks everything again after inference. A changed thread, mailbox, policy, pause or revoked grant can still block execution.

Draft creation and its job reference commit together. Submit atomically claims the draft and commits Submitting before any provider call. Only the thread and its original peer determine the recipient for automatic mail. A lost acknowledgement becomes Unknown. Sent evidence can reconcile it, but there is no blind retry. Restart recovery cancels interrupted reasoning and preserves uncertain delivery for inspection.

One bounded channel coalesces change notifications. Between operations the worker sleeps until the earliest of sync, cleanup, and job due time. Jobs survive process restarts in the database. All four stages share one serialized worker per mailbox, so a slow provider can delay subsequent work. Use tests/agent.py and InFlightTests.cs to see timing, restarts and revocation during inference.

## 4. Agent execution

MicrosoftAgentRuntime constructs a fresh ChatClientAgent for each task. ProposalClient adapts the existing provider contract to IChatClient, keeping provider-specific billing and structured responses intact. The only function exposed is GetThread. The model may request it once, without specifying any identifiers. Dispatch rechecks the job, limits history to four short messages with the same peer, checks the hourly budget again and lets the framework run one more turn. Replies using this extra context always require review. Preview and text-only models have no history access.

A single agent policy per mailbox handles immediate, delayed and explicitly delegated jobs. Agent settings contain Markdown instructions. Changing instructions invalidates stale jobs. The model has no tool to send messages. External MCP clients can operate independently of this agent and are constrained by their grants.

## 5–6. Studio UI and expanded workspace

Dispatch.Web/src/studio.css defines Tailwind theme tokens and locally bundled fonts. styles.css applies the shared desktop and narrow layouts. App.tsx owns the shell and refreshes the paired owner's mailbox. Inbox.tsx composes a conversation list and reader. The review filter includes drafts, delivery problems and explicit agent decisions. Capture vs live delivery and automation vs draft-only are separate settings. Ctrl+K finds threads, contacts and views.

To verify, run the Vite production build, embed it in the Release API with -p:DispatchEmbedUi=true and run npm --prefix tests/Dispatch.Browser test with Playwright Chromium installed. The browser suite writes screenshots under its test-results directory.

## 7. Desktop

The host owns ASP.NET Core, mailbox processing and a FRAME tray. A desktop launch opens the full inbox. Use `--background` to start with just the tray, `--browser` for the system browser or `--no-browser` for a local headless process. On Windows, primary activation toggles an icon-anchored native flyout on the tray thread. The Linux and macOS fallback opens `/overview` when the workspace is closed. The menu opens Inbox, opens `/focus/review` in a small window or quits the host. Notifications contain no sender or message text. The host keeps working after the last window closes. Quit from the tray to stop all children and release the port.

The API composes the service and FRAME session in `Program.cs`. `DesktopIntegration` wires mailbox events to the tray, hands over a read-only snapshot when the listener is ready and detaches those handlers before disposal. `Dispatch.Desktop` contains the resident tray presenter (`DesktopHost`) and isolated process entry point (`DesktopRenderer`). It has no reference to the mailbox or persistence projects.

Each web window runs its own FRAME loop in a child. The parent gives it a one-minute pairing capability on private standard input and keeps the pipe open. EOF signals shutdown, including after an owner crash. Opening a window costs another process, but closing it releases the WebView as well as its native caches. Separate processes also keep GTK's tray and WebView event loops independent.

During foreground startup FRAME prepares a child which waits for a private launch line. A background launch leaves the renderer absent. Windows registers the notification icon before EF recovery. The tray initially displays a starting state. FRAME defers Open requests until the local listener is ready. The worker publishes a cached, immutable summary of the current mailbox. A change of mailbox clears it. The tray reads no mail, addresses, provider errors or credentials and never takes the sync lock.

The owner checks migrations once under the mailbox-directory lease, reuses provider options and still recovers each existing account. New empty accounts skip recovery. The initial retention pass sets the next cleanup deadline. Set `DISPATCH_TRACE_STARTUP=1` for elapsed phase markers on standard error when using the console launcher.

The embedded UI and `/frame.js` come from the same loopback listener. The bridge accepts `mounted`, `compact`, `focusTask`, `expand` and `close`. The first acknowledges an authenticated React render. Expanding resizes the original window before React changes routes. The WebView cannot navigate to an arbitrary host. The only external popup destination is the exact ChatGPT usage page. OAuth starts and finishes in the same paired browser because the callback checks an HTTP-only state cookie. Use the private `DispatchMailboxV1/owner-launch.txt` link on this computer. The browser launcher passes a private HTML redirect filename to the operating system to keep the secret out of process arguments. The app removes both launch files on browser pairing. No bridge command reads cookies or provider credentials.

On Windows the SDK creates a GUI apphost, `DispatchDesktop.exe`, and a console apphost, `Dispatch.exe`, for the same self-contained application directory. The former also handles `--background` without a terminal. The latter retains interactive CLI and redirected MCP stdio. Generated grants point to the console executable.

Windows requires the WebView2 Runtime 122.0.2365.46 or later. Linux needs WebKitGTK 4.1 (2.40 or later), GTK 3, libnotify.so.4, a graphical desktop with legacy status icons and notify-send for notifications. On Ubuntu install libwebkit2gtk-4.1-0, libnotify4 and libnotify-bin. macOS uses WKWebView and an AppKit status menu. Keep the executable `frame_tray` beside `Dispatch`, including for a single-file publish. Without a usable tray the last close stops the owner. The Linux crash test runs with an isolated XEmbed panel in CI.

DesktopSession elects one owner before the mailbox or launch files are touched. Reopening an active role requests focus. Background duplicates exit silently. On Windows the tray offers **Start with Windows** for the packaged GUI launcher, disabled until selected. Fixed lifecycle events rotate under `%LOCALAPPDATA%/UnassertedLabs.Dispatch.Desktop/logs`. The GUI suppresses console logging. Headless and MCP entry points bypass the desktop session.

Linux CI checks out a pinned FRAME revision for the X11 driver, benchmarks and simulated document backend. After testing the packaged application, the verification workflow overrides `FrameVersion` and uses a separate NuGet configuration for the simulated backend. It verifies the renderer’s `mounted` reply without a production WebView.

## 8. Remote owner

RemoteOwner adds an opt-in second listener with HTTPS, an exact origin and a private owner key. The local owner pairing flow and MCP stay on loopback. The browser uses a separate secure cookie for remote sessions. See [deployment](server.md) and tests/server.py for configuration and negative tests.

## 9. Distribution

The [desktop project](../src/Dispatch.Desktop/Dispatch.Desktop.csproj) pins `UnassertedLabs.Frame.Desktop` to `0.1.0-preview.1`. Normal restores use NuGet.org. Desktop brings in the core, native host and tray packages. The owner serves `FrameScript.Source` from the restored core package at `/frame.js` so the page and renderer use the same bridge version. The Dockerfile uses `DispatchHeadless=true` to exclude all GUI projects and packages.

Windows and Linux x64 standalone builds use selective ReadyToRun compilation for DISPATCH, FRAME, EF Core and SQLite. This trades some on-disk size for less work before the first request. Linux single-file publishing disables composite compilation to avoid recompiling the entire runtime and optional dependencies. For a comparison build, pass `-p:PublishReadyToRun=false` to `dotnet publish`. Headless server images and development builds keep their normal defaults.

The publish scripts build React and embed the output in the self-contained application. Distribute the complete publish directory, including the licenses. GitHub Actions runs the contract and browser suites, publishes Windows and Linux builds, and exercises a real Linux window, PostgreSQL database and HTTPS container. The macOS job is disabled. Verify native menus, OAuth and notifications with a test account and the target OS before distribution.
