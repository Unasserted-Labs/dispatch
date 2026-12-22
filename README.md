# Dispatch

**Give your AI an inbox.** Run Dispatch locally, connect a mailbox, then choose how to work. Use an MCP client, run an optional background agent, or do both. Mail, contacts and activity stay with the mailbox when you switch assistants.

[Desktop test builds](https://github.com/Unasserted-Labs/dispatch/actions/workflows/verify.yml) · [Connect a provider](docs/providers.md) · [Architecture and tests](docs/architecture.md) · [Follow one message](docs/engineering.md) · [Self-host](docs/server.md)

## Try the standalone app

1. Choose the successful **Verify DISPATCH** run for the desktop branch or pull request. Download `dispatch-win-x64`, `dispatch-linux-x64` or `dispatch-osx-arm64` from **Artifacts** and extract the ZIP. GitHub may require sign-in. The standalone build includes the .NET runtime and web UI.
2. On Windows, keep the extracted folder together. Start `DispatchDesktop.exe` for the GUI or `DispatchDesktop.exe --background` for the tray alone. Use `Dispatch.exe` for console commands and MCP. On Linux or macOS, run `chmod +x Dispatch` and then `./Dispatch`. Keep the process running. FRAME opens Inbox by default. Close the window to release the WebView while the tray keeps the mailbox running. Click the tray to reopen, or use its menu for focused review, optional **Start with Windows**, or Quit. Without a tray the last close exits. Use `--browser` for the system browser. See [desktop prerequisites](docs/engineering.md#7-desktop). For a headless launch use `--no-browser` and open the private URL in the printed launch file on this machine.
3. Confirm **Local capture**. Choose **Simulate message** in the empty inbox or **Simulate mail** under filters and add a fictional question. Open the thread, save a reply, then **Capture locally**. Check the result in **Activity**. No external account is needed.
4. For a real mailbox, use **Settings → Add mailbox** and follow the [IMAP, SMTP or Gmail guide](docs/providers.md). Review the address and permissions before choosing live delivery.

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

Use Git, Python 3, the .NET 10 SDK and Node.js 22. The scripts build the pinned FRAME packages locally. For direct dotnet or Aspire commands, run `python scripts/prepare-frame.py` first. Run `./scripts/run-local.sh` or `.\scripts\run-local.ps1`. The optional Aspire host supports Vite development. Build self-contained packages with `./scripts/publish-standalone.sh linux-x64` or `.\scripts\publish-standalone.ps1 win-x64`.

Read [how to add a provider](docs/providers.md#contribute-an-adapter) and [run the tests](docs/architecture.md#verification). Keep private accounts, credentials and instructions outside the repository.
