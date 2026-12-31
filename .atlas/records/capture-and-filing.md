---
{
  "schema": 1,
  "id": "capture-and-filing",
  "kind": "requirement",
  "scope": "Agent actions",
  "title": "Local capture still allows real mailbox changes",
  "evidence": "Owner filing and reply discussion, 2026-12-22. b2edbdc and b9c298f. See Delivery in src/Dispatch.Application/Connections.cs, SaveConfig in Configuration.cs and ApplyProposal in Workspace.cs. README.md and tests/mail-loopback.py.",
  "origin": "conversation",
  "specialists": [
    "automation",
    "mailbox"
  ]
}
---

Capture redirects outbound delivery only. Filing can still move a real message and a model request can still share mail externally. Agent actions start off. The owner can enable review or automatic execution separately for each action. Dismissing a filing suggestion leaves the provider unchanged.

Switching between Capture and Live turns off AutoSend and cancels queued and running agent jobs. It preserves individual action permissions, so automatic filing can continue. Review those permissions separately before enabling automatic replies again.

The action path requires an owner task and owner policy. Compose and Forward also require an allowed target. Submitting either automatically requires Auto for that action, a send-capable job and no attached knowledge documents. Otherwise an eligible draft stays for review.
