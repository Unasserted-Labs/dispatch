---
{
  "schema": 1,
  "id": "mailbox-authority",
  "kind": "correction",
  "scope": "Delegation",
  "title": "Let the owner decide what each assistant can do",
  "evidence": "Owner automation discussions, 2026-12-20 and 2026-12-22. 9cc2330, 244a23f and b2edbdc. See src/Dispatch.Application/Grants.cs, tests/mcp.py and tests/agent.py.",
  "origin": "conversation",
  "specialists": [
    "automation"
  ],
  "key": "execution",
  "choice": "Owner sets limits for independent clients and optional automation",
  "supersedes": "owner-release"
}
---

The owner wanted less routine intervention while keeping control of replies. An external MCP client can work with the internal AI disconnected. A mailbox can also run its own background agent with no client attached, or use both.

The owner sets up connections, grants access and confirms live delivery. Each client has a revocable grant. The agent has a mailbox policy. Keep these decisions separate. Configuring a model alone authorizes no live mail.
