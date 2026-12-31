---
{
  "schema": 1,
  "id": "guided-mail-setup",
  "kind": "decision",
  "scope": "Mail connections",
  "title": "Use provider guidance over a common mail setup",
  "evidence": "Owner setup decisions, 2026-12-22. d0f49c7 added the Gmail API. abeb9c5 replaced it. See docs/providers.md and src/Dispatch.Application/Connections.cs.",
  "origin": "conversation",
  "specialists": [
    "mailbox"
  ]
}
---

Requiring users to configure Google Cloud made a basic mailbox hard to support. Gmail and Yahoo now guide users through app passwords on the shared IMAP and SMTP flow. Accounts that disallow app passwords cannot use those presets. Custom setup can connect reading and sending separately.

Testing authenticates without sending a message. Replacing mail connections returns delivery to capture, disables automation and revokes existing grants. Changing how mail arrives can change message IDs, so check imports before enabling automation again.
