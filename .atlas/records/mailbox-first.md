---
{
  "schema": 1,
  "id": "mailbox-first",
  "kind": "correction",
  "scope": "DISPATCH product",
  "title": "Keep the mailbox useful when the assistant changes",
  "evidence": "Owner rewrite decision, 2026-12-22. f3f447f replaced the CRM. README.md at c42c473 covers the cutover.",
  "origin": "conversation",
  "specialists": [
    "mailbox"
  ],
  "key": "product-center",
  "choice": "Provider-independent mailbox",
  "supersedes": "campaign-workspace"
}
---

The owner chose a clean break to let any assistant work with the same inbox. Messages, lightweight contacts and activity belong to the mailbox. A workflow specific to one campaign can live in a client that uses those capabilities.

The new store starts fresh. Earlier CRM data, grants, settings and jobs remain separate, as do the early per-mailbox preview files. Back them up and stop older instances separately. Starting this build neither imports them nor stops their work.
