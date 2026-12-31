---
{
  "schema": 1,
  "id": "mailbox-workers",
  "kind": "fact",
  "scope": "Mailbox lifecycle",
  "title": "Switching accounts leaves queued work with its mailbox",
  "evidence": "b2edbdc and b9c298f. See src/Dispatch.Application/Mailbox.cs, MailboxWorker.cs in the same directory, README.md and tests/workspace.py at c42c473.",
  "origin": "test",
  "specialists": [
    "automation",
    "mailbox"
  ]
}
---

Each mailbox has a background worker. Foreground commands and MCP authentication follow the selected account. Switching cancels the previous selection's running inference job, while queued work and scheduled deliveries stay with that account. Older statements that only the selected mailbox runs are stale.

Pausing the agent alone leaves scheduled draft delivery active. The mailbox Pause blocks submissions and suspends the agent while sync continues. To test the difference, pause the agent, schedule a capture, restart and switch accounts before it comes due.
