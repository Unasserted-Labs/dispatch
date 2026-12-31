---
{
  "schema": 1,
  "id": "mailbox-knowledge",
  "kind": "decision",
  "scope": "Agent knowledge",
  "title": "Give one mailbox agent explicit reference documents",
  "evidence": "Owner scope decision, 2026-12-22. b2edbdc. See src/Dispatch.Application/Workspace.cs, MailboxWorker.cs in that directory and README.md.",
  "origin": "conversation",
  "specialists": [
    "automation"
  ]
}
---

The owner chose one policy per mailbox and supplied documents for context. Learning from observation, spreadsheet integration and an ATLAS runtime connection were deferred. The ATLAS records in this repository describe engineering decisions.

Markdown, plain text, CSV and text PDFs supply excerpts ranked by word overlap. Up to five can reach the configured model, even a remote one. Treat uploads as potential disclosure. A reply generated with reference text stays a draft for review.
