---
{
  "schema": 1,
  "id": "frame-boundary",
  "kind": "decision",
  "scope": "Desktop dependencies",
  "title": "Keep the native host replaceable behind FRAME",
  "evidence": "Owner FRAME direction, 2026-12-22. f9861f4, 98f1a3c and b2edbdc. Compare scripts/prepare-frame.py at c42c473 with NuGet.Config, src/Dispatch.Desktop/Dispatch.Desktop.csproj and src/Dispatch.Web/src/desktop.ts at 396bb72. See docs/engineering.md.",
  "origin": "conversation",
  "specialists": [
    "desktop"
  ]
}
---

DISPATCH owns the mail workflow and web UI. Keep native tray and window behavior behind FRAME so a change in WebView implementation can stay out of mailbox code.

Use the effective FrameVersion in the desktop project. DISPATCH restores 0.1.0-preview.1 from NuGet.org. The local feed built from 227ab53 and the single pending call limit belonged to 0.1.0-dev.6. The bridge still looks like window.frameDesktop, so its name alone cannot identify the behavior.

Update .atlas/dependencies/frame.md from the matching FRAME export when changing versions. Serve FrameScript.Source from the matching package. Keep window commands ordered after mounted for UI readiness even when multiple calls can be pending.
