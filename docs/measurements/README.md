# DISPATCH desktop comparison

[Local raw samples](dispatch-linux.ndjson) · [Paired packaged workflow](../../.github/workflows/desktop-comparison.yml) · [Desktop design](../engineering.md#7-desktop)

The first comparison used the same shared Debian 13 x64 environment, Xvfb, Openbox, software rendering and system WebKitGTK 2.54.3. The baseline is 9e7a718 (Photino.NET 4.0.16). The migration is f9861f4 (FRAME 0.1.0-dev.3, PhotinoX 5.7.0). Both were Release, framework-dependent, .NET 10.0.405 SDK with embedded React. The packaged workflow repeats the comparison using self-contained builds from the baseline and current PR head on a single Ubuntu machine. Its raw artifacts and tar.gz byte counts should be evaluated separately.

Each version launches twice, first with a clean directory then reusing it. Each launch opens the inbox, closes it, invokes the review tray item, expands, closes, reopens the full app and closes again. Finally Quit stops the host. Each phase settles for three seconds then samples five seconds of idle time. All 12 closes left one healthy owner process and all four exits released the port. No connected accounts or outbound mail.

| Observation | Original | FRAME |
|---|---:|---:|
| HTTP healthy, fresh / reused (ms) | 2,973 / 2,120 | 2,417 / 3,442 |
| First mapped window, fresh / reused (ms) | 3,364 / 2,459 | 3,002 / 3,914 |
| Reopen median, four windows (ms) | 530 | 706 |
| Active PSS median, six cycles (MiB) | 267.9 | 281.8 |
| Background PSS median, six cycles (MiB) | 144.4 | 154.4 |
| Active / background CPU medians (% of one core) | 0.6 / 0.8 | 1.3 / 1.5 |
| Active / background processes | 4 / 1 | 4 / 1 |
| Close to disappearance median (ms) | 84 | 154 |
| Tray quit to exit and port release median (ms) | 235 | 305 |

PSS divides shared mappings among owners. The probe walks the entire descendant tree plus the process group. The first mapped window can precede React readiness. These runs show similar memory reclamation and a higher cost of reopening in this environment. Background RSS medians were 174.1 and 174.7 MiB. PSS changes with other workload sharing. One active interval reached 12.4% CPU on the shared machine. Do not infer a stable CPU regression or a leak from these short runs.

The in-process FRAME sample retains WebView-related processes after closing a window. This provides a reason to preserve DISPATCH's child boundary. It is a different workload, so only the two DISPATCH columns above support a numerical app comparison. Revisit in-process windows if their lower startup cost outweighs retained memory and the loss of crash isolation.
