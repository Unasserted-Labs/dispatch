---
{
  "schema": 1,
  "id": "reply-or-initiate",
  "kind": "requirement",
  "scope": "MCP mail permissions",
  "title": "Check the difference between replying and starting a conversation",
  "evidence": "b2edbdc and b9c298f. See src/Dispatch.Application/Grants.cs, Drafts.cs and Outbox.cs in that directory, plus tests/workspace.py.",
  "origin": "test",
  "specialists": [
    "automation"
  ]
}
---

A client needs read and draft access for a send grant. By default it may submit only its own eligible reply to a safe inbound message. The thread fixes the recipient, and a changed conversation can invalidate the reply.

Starting a conversation requires the extra initiate permission even if the client can already prepare that draft. Enforce this for scheduled delivery too. A grant issued in capture mode cannot submit live mail.
