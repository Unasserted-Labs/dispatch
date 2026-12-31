---
{
  "schema": 1,
  "id": "provider-roles",
  "kind": "principle",
  "scope": "Provider integration",
  "title": "Choose reading, submission and inference independently",
  "evidence": "Owner provider direction, 2026-12-22. d0f49c7 and 39eb8e7. See src/Dispatch.Application/ProviderCatalog.cs, docs/providers.md and tests/Dispatch.Contracts/OpenAITests.cs.",
  "origin": "conversation",
  "specialists": [
    "mailbox"
  ]
}
---

A mailbox may need a reader alone or a sender with no internal model. Register only the roles an adapter implements. Keep permissions and delivery decisions in the application so adding a provider cannot redefine what a client may do.

Make the model and billing choice explicit. ChatGPT sign-in and OpenAI API billing have different eligibility and costs. A failed connection gives no authority to switch billing paths. Scripted AI exercises local behavior without proving real model quality.
