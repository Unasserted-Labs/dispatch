---
{
  "schema": 1,
  "id": "bounded-inference",
  "kind": "principle",
  "scope": "Model execution",
  "title": "Recheck the mailbox after waiting for the model",
  "evidence": "219c93b and b9c298f. See src/Dispatch.Agents/AgentRuntime.cs, src/Dispatch.Application/MailboxWorker.cs and tests/Dispatch.Contracts/InFlightTests.cs.",
  "origin": "history",
  "specialists": [
    "automation"
  ]
}
---

The worker releases the mailbox lock during inference so the owner can act. Before applying the result, check that the job, conversation, policy, grant and restrictions still permit it. A revoked grant must win even if the model already produced a reply.

The model can propose actions. Its only history tool can request up to four earlier messages from that thread and correspondent once. Using history forces review. Keep sending and database access outside the model's tools.
