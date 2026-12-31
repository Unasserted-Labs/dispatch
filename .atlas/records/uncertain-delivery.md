---
{
  "schema": 1,
  "id": "uncertain-delivery",
  "kind": "failure",
  "scope": "Submission",
  "title": "A lost acknowledgement can hide a successful send",
  "evidence": "9ac3e25 and b2edbdc. See src/Dispatch.Application/Drafts.cs, Mailbox.cs in the same directory and tests/mail-loopback.py.",
  "origin": "test",
  "specialists": [
    "automation"
  ]
}
---

Persist the submission claim before calling the transport. If the process dies after handing mail to the provider, or its acknowledgement is lost, a retry can send a duplicate. Keep the result Unknown and check Sent. A matching outbound import can reconcile it to Accepted. Even acceptance does not establish delivery to the recipient.

The loopback test loses an acknowledgement and supplies Sent evidence later. Preserve the check that the provider sees no second submission.
