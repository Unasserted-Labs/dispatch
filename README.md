# Dispatch

**Give your AI an inbox.** Run Dispatch locally, connect a mailbox, then choose how to work. Use an MCP client, run an optional background agent, or do both. Mail, contacts and activity stay with the mailbox when you switch assistants.

[DISPATCH v0.2.0-beta.1](https://github.com/Unasserted-Labs/dispatch/releases/tag/v0.2.0-beta.1) · [Desktop test builds](https://github.com/Unasserted-Labs/dispatch/actions/workflows/verify.yml) · [Connect a provider](docs/providers.md) · [Architecture and tests](docs/architecture.md) · [Follow one message](docs/engineering.md) · [Self-host](docs/server.md)

## Try the standalone app

1. Download [Windows x64](https://github.com/Unasserted-Labs/dispatch/releases/download/v0.2.0-beta.1/Dispatch-win-x64.zip) or [Linux x64](https://github.com/Unasserted-Labs/dispatch/releases/download/v0.2.0-beta.1/Dispatch-linux-x64.tar.gz) and extract the full archive. The standalone build includes the .NET runtime and web UI. For macOS, [build locally](#develop).
2. Keep the extracted folder together. On Windows, start `DispatchDesktop.exe` for the GUI or `DispatchDesktop.exe --background` for the tray alone. Use `Dispatch.exe` for console commands and MCP. On Linux, run `chmod +x Dispatch`. On macOS, run `chmod +x Dispatch frame_tray`. Start either Unix build with `./Dispatch`. Keep the process running. FRAME opens Inbox by default. Close the window to release the WebView while the tray keeps the mailbox running. On Windows, click the tray for a native status flyout. Right-click for focused review, optional **Start with Windows**, or Quit. Without a tray the last close exits. Use `--browser` for the system browser. See [desktop prerequisites](docs/engineering.md#7-desktop). For a headless launch use `--no-browser` and open the private URL in the printed launch file on this machine.
3. Confirm **Local capture**. Choose **Simulate message** in the empty inbox or **Simulate mail** under filters and add a fictional question. Open the thread, save a reply, then **Capture locally**. Check the result in **Activity**. No external account is needed.
4. For a real mailbox, use **Settings → Add mailbox** and follow the [mail setup guide](docs/providers.md). Review the address and permissions before choosing live delivery.

This is a breaking change. The earlier CRM database, grants, settings and scheduled jobs stay in their original location. Dispatch creates new data under `DispatchMailboxV1`. The per-mailbox preview files from PR #7 also remain separate. Back up the folder before switching. There is no legacy import. Stop older instances separately if they are still running. Older releases do not contain this rewrite.

## Connect Codex or another MCP client

1. In **Settings → MCP clients**, select **Connect MCP client**. Read access includes message contents, contacts and activity. Grant only the extra permissions needed. Start with **Prepare drafts**.
2. Copy the one-time **Codex · TOML** configuration into your private `~/.codex/config.toml`, or select **Other clients · JSON** for a compatible stdio client. Keep the token out of chats and source control.
3. Restart the client. Leave the main Dispatch process running. The second process launched with `--mcp` connects to the active mailbox using the grant.

Try this with the internal AI disconnected.

> Use Dispatch to check my permissions and find the simulated question. Read the thread, draft a concise reply and give me its draft ID. Leave it unsent.

**Revoke** in Settings disables a grant. Switching mailboxes changes which grants are accepted. Replacing mail connections revokes the mailbox’s existing grants. A grant issued in capture mode cannot send live mail.

## Try unattended work

In **Agent**, connect **Scripted AI**. Preview a thread, then enable **Run on incoming mail**, **Automatic replies** and **Enable automation**. Save with local capture still on. Close the MCP client and simulate a new support question ending in a question mark. Expect one captured reply. Simulate a contract negotiation and look under **Needs review**.

Scripted AI is a deterministic test provider. Choose a [real model](docs/providers.md#optional-ai) to apply Markdown instructions. Previews can consume model usage and never submit mail. Remote AI and external clients may receive mailbox data. Live delivery requires a separate owner confirmation.

Use **Pause** in the top bar to block submissions while sync continues. Pausing the agent only stops automated work. Check **Activity** and the affected thread before resuming. An **Unknown** result may already have reached the provider. Verify it in Sent before taking further action.

## Develop

Install the .NET 10 SDK and Node.js 22. Run `bash scripts/run-local.sh` or `.\scripts\run-local.ps1`. The .NET SDK restores `UnassertedLabs.Frame.Desktop` and its dependencies from NuGet.org. The optional Aspire host supports Vite development. The integration tests also require Python 3.

Build self-contained packages with `bash scripts/publish-standalone.sh linux-x64` or `.\scripts\publish-standalone.ps1 win-x64`. For macOS, use `bash scripts/publish-standalone.sh osx-arm64` on Apple silicon or substitute `osx-x64` for Intel. See [desktop prerequisites](docs/engineering.md#7-desktop) before launching the app.

Read [how to add a provider](docs/providers.md#contribute-an-adapter) and [run the tests](docs/architecture.md#verification). Keep private accounts, credentials and instructions outside the repository.

## Working from the tray

On Windows, click the icon or activate it with the keyboard to see review counts and sync status. Escape, another click or clicking away closes the flyout. Only **Open inbox** and **Review next** require a renderer. On Linux the primary action still opens Overview when the workspace is closed. Review next opens the first pending conversation. Use the tray menu to quit. Each connected mailbox continues polling and running its own agent in the background. Switching accounts cancels inference in progress on the previous selection. Queued work stays with its mailbox.

- **Agent** stores one policy per mailbox. Attach Markdown, plain text, CSV or a text PDF. The local store ranks excerpts by word overlap and sends up to five excerpts to the configured AI. With knowledge attached, review generated drafts before sending. Keep sensitive material out of cloud model inputs.
- **Folders** refreshes the provider directory. Browse headers on demand. Use File or create task on an inbox message to mark it read, label it on Gmail, move it on MOVE-capable servers or create a local task. Agent filing permissions start disabled. Local capture controls outbound delivery only. Filing is a real provider change.
- **Tasks** contains personal work and proposed filing actions. Dismissing a suggestion leaves the provider unchanged.
- **Scheduled** shows saved draft deliveries. Cancel first to edit content. Delivery uses local time converted to an absolute instant. Keep the host running. A delay exceeding one hour, changed connection, revoked grant or failed preflight returns the item for review. Check Sent before retrying uncertain deliveries.
- MCP clients can schedule_draft, reschedule_email, cancel_scheduled and list_scheduled. Set due to Unix milliseconds and live to the current delivery mode. A grant requires read, draft, send and initiate to start new conversations. Existing send-only permissions remain limited to eligible replies.
