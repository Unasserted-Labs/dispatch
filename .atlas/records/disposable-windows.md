---
{
  "schema": 1,
  "id": "disposable-windows",
  "kind": "measurement",
  "scope": "Desktop lifetime",
  "title": "Release the WebView on close while the tray keeps working",
  "evidence": "f9861f4, c032dfb and 98f1a3c. See docs/measurements/README.md, src/Dispatch.Desktop/DesktopHost.cs and tests/tray-lifetime.py.",
  "origin": "test",
  "specialists": [
    "desktop"
  ]
}
---

A single host owns the mailbox and tray. Each window runs in a child so closing it can reclaim WebView memory and isolate crashes. Quit ends the host. Without a usable tray, closing the last window exits too.

The initial Linux comparison of 9e7a718 and f9861f4 found one healthy owner after all 12 closes. Median reopen rose from 530 to 706 ms. These were short runs on a shared machine with an earlier FRAME version. Window mapping can precede React readiness.
