---
{
  "schema": 1,
  "id": "retained-reply-parent",
  "kind": "failure",
  "scope": "Mail retention",
  "title": "A retained reply draft can lose the message it answers",
  "evidence": "PR #7 review discussion 5011010398. At c42c473 see Expire and Purge in src/Dispatch.Application/Connections.cs and Draft and Submit in src/Dispatch.Application/Drafts.cs.",
  "origin": "history",
  "specialists": [
    "mailbox",
    "automation"
  ]
}
---

Retention and cache clearing can remove the source message while leaving a reply draft and its parent ID. Editing the saved text preserves that ID. Submission still checks the latest message in the thread and can reject the orphaned reply. A surviving draft count alone misses this failure. Check the ability to send a retained reply after cleanup, separately from a new conversation. Keep the stale-thread protection intact.
