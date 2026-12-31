---
{
  "schema": 1,
  "id": "local-vs-hosted",
  "kind": "decision",
  "scope": "Hosting",
  "title": "Keep the local control surface private when self-hosting",
  "evidence": "f93f846. See docs/server.md and tests/server.py.",
  "origin": "history",
  "specialists": [
    "mailbox"
  ]
}
---

A headless host can serve the mailbox without a desktop session. Remote use adds a separate single-owner HTTPS listener bound to the configured origin. Keep MCP and OAuth setup on host loopback. Forwarding that local listener through a proxy would expose operations deliberately excluded from remote sessions. For a remote-only setup, choose mail and model connections that can be configured there.
