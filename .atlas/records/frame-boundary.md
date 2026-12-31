---
{
  "schema": 1,
  "id": "frame-boundary",
  "kind": "decision",
  "scope": "Desktop dependencies",
  "title": "Keep the native host replaceable behind FRAME",
  "evidence": "Owner FRAME direction, 2026-12-22. f9861f4, 98f1a3c and b2edbdc. See scripts/prepare-frame.py and src/Dispatch.Desktop/Dispatch.Desktop.csproj at c42c473. Compare PR #10 at 90f1ef9 and 396bb72.",
  "origin": "conversation",
  "specialists": [
    "desktop"
  ]
}
---

DISPATCH owns the mail workflow and web UI. Keep native tray and window behavior behind FRAME so a change in WebView implementation can stay out of mailbox code.

On main at c42c473 the preparation script builds a local feed from FRAME commit 227ab53. The desktop project requests version 0.1.0-dev.6. Check the script and project together when changing versions. A pull request description can lag the code.

The native Windows tray flyout and NuGet restore of FRAME 0.1.0-preview.1 are in PR #10, outside that baseline. Check the target revision before depending on either.

Match .atlas/dependencies/frame.md to the effective FrameVersion. Use the dev.6
copy for 227ab53. When moving to preview.1, replace it with the integration
copy for that release in the same change. The bridge behavior differs even
though both versions expose window.frameDesktop.
