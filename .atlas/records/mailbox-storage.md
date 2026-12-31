---
{
  "schema": 1,
  "id": "mailbox-storage",
  "kind": "decision",
  "scope": "Persistence",
  "title": "Keep SQLite easy to start and PostgreSQL interchangeable",
  "evidence": "Owner database direction, 2026-12-22. bf78b1a. See src/Dispatch.Persistence/DispatchDbContext.cs, docs/engineering.md and tests/verify.py.",
  "origin": "conversation",
  "specialists": [
    "mailbox"
  ]
}
---

SQLite lets a local user start without a database service. Keep mailbox data scoped to the account even in a shared database. Schema changes need both migration sets and isolation checks on both providers.

Choosing PostgreSQL changes the store, without copying the SQLite data. Keep one host per database and preserve the private data directory with its protection keys. Protect the database itself too. Mail content can remain readable even when credentials are protected.
