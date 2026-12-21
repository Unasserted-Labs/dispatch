# DISPATCH

DISPATCH is a local app for creator outreach. Use Codex to organize contacts, record sources and draft personalized messages. Review the evidence, approve outreach and track replies in your browser.

## Install

| Package | Windows x64 | Linux x64 |
| --- | --- | --- |
| **DISPATCH** · local browser app | [Download ZIP](https://github.com/Unasserted-Labs/dispatch/releases/download/v0.1.0-beta.1/Dispatch-win-x64.zip) | [Download tar.gz](https://github.com/Unasserted-Labs/dispatch/releases/download/v0.1.0-beta.1/Dispatch-linux-x64.tar.gz) |

[v0.1.0-beta.1 release notes](https://github.com/Unasserted-Labs/dispatch/releases/tag/v0.1.0-beta.1) · [SHA-256 checksums](https://github.com/Unasserted-Labs/dispatch/releases/download/v0.1.0-beta.1/SHA256SUMS.txt) · [All releases](https://github.com/Unasserted-Labs/dispatch/releases)

Extract the archive to a folder you plan to keep. Run `Dispatch.exe` on Windows or `./Dispatch` on Linux. The package includes the runtime and web interface. You can try it without a mailbox, a separate AI account in DISPATCH or any development tools.

Your browser should open automatically. If it doesn't, look in the terminal for the path to `owner-launch.txt` and open the private, single-use link inside. **Keep DISPATCH running** while using Codex, polling mail or delivering scheduled messages.

## Get started with Codex

1. Select a workspace in DISPATCH. For a first run, use a test workspace and confirm delivery is in **Capture** mode. New installations save released messages as local `.eml` files with live sending and inbox sync disabled.
2. Open **Settings → Agent connections → New connection**. Name the connection and choose **Allow preparation** if you want Codex to edit contacts and prepare drafts. Uncheck it for read-only access. Select **Create connection**.
3. Choose **Codex · TOML** and click **Copy configuration**. The configuration contains a reusable token shown only once. Keep it out of chat, screenshots and version control.
4. Paste the generated sections at the end of your private [Codex configuration](https://developers.openai.com/codex/mcp/). On Windows, open `%USERPROFILE%\.codex\config.toml`. On Linux, use `~/.codex/config.toml`. Create the file if needed. If it already has a `[mcp_servers.dispatch]` entry, update that entry and its environment section instead of duplicating them.
5. Keep DISPATCH open and restart Codex on the same computer. Open a fresh local thread and try this read-only check.

> Call list_dispatch_actions. Tell me which workspace you can access and whether you can prepare drafts. Don't change anything.

Confirm the workspace name and permissions match your selection. The connection is tied to that workspace. Switching workspaces in the browser leaves the Codex connection unchanged.

### Try a draft

With **Allow preparation** enabled in a test workspace, try this prompt.

> Find or create the fictional contact Demo Creator at creator@example.invalid. Prepare one short draft asking whether they accept product previews. Leave it unapproved and show me the draft ID.

Check **Contacts** and **Inbox** for the result. Codex can propose contact decisions and prepare messages. Only the owner can authorize outreach, approve drafts and release mail. For a full rehearsal, follow the [sample campaign](docs/agent-workflow.md#sample-campaign-rehearsal).

## Inspect a workspace on main

Open **Overview** for campaign progress, delivery problems and replies that need a decision. Press **Ctrl+K** or **⌘K** to find a person, conversation, product, campaign or page. **Activity** shows recorded actions, mail and creator selections. Open **Analytics** from Overview for the workspace report or from a campaign for its own results.

## Before sending real mail

- [Configure and test your mailbox](docs/mail.md). Check the sender, live delivery setting and recipient permissions before release. Existing installations can retain live settings.
- Review [campaign preparation and tracking](docs/outreach.md). This beta supports one local owner, one configured mailbox and up to 200 members per campaign.
- [Back up the full data directory](docs/operations.md#storage-and-configuration), including the keys needed to restore protected data. V2 starts fresh and does not import the prototype database.

## More guides

[Provider settings and recovery](docs/operations.md) · [MCP configuration and examples](docs/agent-workflow.md) · [Architecture and permissions](docs/architecture.md) · [Build and test](docs/development.md)
