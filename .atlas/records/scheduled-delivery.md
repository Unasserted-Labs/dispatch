---
{
  "schema": 1,
  "id": "scheduled-delivery",
  "kind": "procedure",
  "scope": "Outbox",
  "title": "Scheduling fixes the message and rechecks permission when due",
  "evidence": "b2edbdc and b9c298f. See src/Dispatch.Application/Outbox.cs and tests/workspace.py.",
  "origin": "history",
  "specialists": [
    "automation"
  ]
}
---

A scheduled draft already has its content and recipient. A delayed agent task still needs inference. Cancel the scheduled delivery before editing the message. Store its due time as an absolute instant in Unix milliseconds and keep the host running.

At release, check the original grant where applicable, delivery mode, connection and recipient. Live replies also need an up-to-date thread and visible Sent history. A revoked grant, changed transport or mode, or a delay over one hour returns the draft for review.
