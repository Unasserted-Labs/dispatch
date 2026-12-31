---
{
  "schema": 1,
  "id": "synthetic-examples",
  "kind": "requirement",
  "scope": "Public examples and tests",
  "title": "Use fictional correspondence in the public project",
  "evidence": "Owner privacy direction, 2026-12-20. 6becaf2 replaced examples across the public project. See tests/mail-loopback.py at c42c473.",
  "origin": "conversation",
  "specialists": [
    "mailbox"
  ]
}
---

Keep real addresses, correspondence, operating instructions and credentials out of examples, fixtures and shared records. Recreate the decision or failure with invented messages. Local capture exercises the workflow, and loopback mail servers can reproduce protocol failures. Neither establishes delivery through a live account.
