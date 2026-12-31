---
{
  "schema": 1,
  "id": "tray-review",
  "kind": "preference",
  "scope": "Desktop interaction",
  "title": "Let someone handle one conversation from the tray",
  "evidence": "Owner experience decisions, 2026-12-22. 160cad9, 0cfd8fd and b2edbdc. See src/Dispatch.Web/src/studio.css, src/Dispatch.Desktop/DesktopHost.cs and tests/Dispatch.Contracts/TrayStatusTests.cs at 396bb72.",
  "origin": "conversation",
  "specialists": [
    "desktop"
  ]
}
---

A routine interruption should take a glance at the overview and a focused review of one conversation. Keep notifications free of senders and message text. If the user needs the whole workspace, expand the same window and preserve the thread. A normal desktop launch can still open the full inbox.

On Windows use the cached mailbox summary for the native flyout. A glance should never wait for mail or start a WebView. Open inbox and Review next are explicit actions. Other desktop hosts use the compact web overview. Keep the ordinary tray menu available.

Keep these surfaces visually related through the shared warm palette and bundled type. Use a consistent attention mark where the owner needs to act.
