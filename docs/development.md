# Build and test DISPATCH

Run these commands from the repository root. For ready-to-run packages, see [Downloads](../README.md#install).

## Run locally

Install a stable **.NET 10 SDK**, **Node.js 22**, and npm. `global.json` starts at SDK `10.0.100` and rolls forward to an installed .NET 10 feature band. Python 3 is needed only for the integration checks.

From the repository root on Windows:

```powershell
.\scripts\run-local.ps1
```

On Linux:

```bash
bash scripts/run-local.sh
```

These scripts install the locked frontend dependencies, build the UI, and run the API with that UI embedded. The application listens on `http://127.0.0.1:5288` and opens a private browser launch link.

The launch link pairs that browser with the local owner session. If the browser does not open, the terminal prints the path to `owner-launch.txt`; open the URL inside it. The link is consumed after pairing. Restarting the application creates a new owner session and launch link. Use `127.0.0.1`, not `localhost`.

The scripts default `ASPNETCORE_ENVIRONMENT` to `Development` unless it is already set, so optional .NET user secrets are loaded. They inherit configured environment variables, including mail settings; running a script does not reset a previously enabled SMTP configuration.

## Develop with Aspire

```bash
npm install -g @microsoft/aspire-cli@17.0.1
aspire run
```

Aspire 17 requires its CLI bundle, including when building the AppHost as part of the solution. The pinned CLI matches the AppHost packages. See the [official CLI installation guide](https://aspire.dev/get-started/install-cli) for prerequisites and installation options.

The repository's `aspire.config.json` selects `src/Dispatch.AppHost`. In Visual Studio, select `Dispatch.AppHost` as the startup project and the `http` launch profile, just as in ATLAS. You can also start it with `dotnet run --project src/Dispatch.AppHost --launch-profile http` after installing the CLI.

DISPATCH reserves its own development ports so it can run alongside ATLAS:

| Resource | DISPATCH | ATLAS reference |
| --- | --- | --- |
| Aspire dashboard | 15889 | 15888 |
| Aspire OTLP (gRPC) | 18989 | 18889 |
| Aspire resource service | 18990 | 18890 |
| API | 5288 | 5188 |
| Vite | 5174 | 5173 |

Open the dashboard at `http://localhost:15889`. Wait for the API and Vite resources to start, then use the private owner launch link (if the browser opened before Vite was ready, refresh it). The API and browser use `127.0.0.1`. The regular local-run scripts do not require Aspire.

The API uses the same Aspire service-default conventions as ATLAS for service discovery, health checks, metrics, traces, and logs. It exports telemetry only when an OTLP endpoint is configured. Databases, application state, and ports remain independent.

CI also launches the real AppHost and checks the dashboard, API, Vite proxy and local browser pairing, with isolated data and external mail disabled.

For separate terminals, start Vite with `npm --prefix src/Dispatch.Web run dev`, and run the API with `Dispatch__UiOrigin=http://127.0.0.1:5174`. The Vite server proxies API and authentication requests to the local backend.

## Build a standalone executable

Windows:

```powershell
.\scripts\publish-standalone.ps1 -Runtime win-x64
.\artifacts\win-x64\Dispatch.exe
```

Linux:

```bash
bash scripts/publish-standalone.sh linux-x64
./artifacts/linux-x64/Dispatch
```

The output includes the .NET runtime and built UI. The executable starts a local server and opens the **system browser**. Node.js and the .NET SDK are build requirements, not requirements for running the published executable.

For headless startup, pass `--no-browser` to the executable. The source scripts accept `-NoBrowser` in PowerShell and `--no-browser` in Bash:

```powershell
.\scripts\run-local.ps1 -NoBrowser
```

```bash
bash scripts/run-local.sh --no-browser
```

Headless mode only suppresses opening the browser. The worker still runs, and the private owner link remains available for pairing. **Sending, inbox polling, and reply preparation run only while the process is running.** Closing a browser tab leaves the process active; closing the terminal or stopping the executable stops it. It runs as a foreground process.

## Verify changes

From the repository root:

```bash
dotnet build src/Dispatch.Api/Dispatch.Api.csproj -c Release
npm --prefix src/Dispatch.Web ci --no-audit --no-fund
npm --prefix src/Dispatch.Web run build
python3 tests/smoke.py
python3 tests/creator-workflow.py
python3 tests/upgrade-creators.py
python3 tests/campaign-review-smoke.py
python3 tests/outreach-smoke.py
python3 tests/inventory-smoke.py
python3 tests/campaign-release.py
# Linux with OpenSSL
python3 tests/mail-loopback.py
```

To build the whole solution, install `@microsoft/aspire-cli@17.0.1` as shown above, then run `dotnet build Dispatch.slnx -c Release`. On Windows, `python tests/smoke.py` is equivalent when Python is on PATH. Integration checks use isolated temporary data and local capture; no real mailbox or model account is required. Live SMTP/IMAP and ChatGPT authentication require separate testing with a configured account.

Browser checks use the real application with an isolated data directory. Build the embedded UI and install Playwright's browser before running them:

```bash
dotnet build src/Dispatch.Api/Dispatch.Api.csproj -c Release -p:DispatchEmbedUi=true
npm --prefix tests/Dispatch.Browser ci --no-audit --no-fund
node tests/Dispatch.Browser/node_modules/playwright/cli.js install chromium
npm --prefix tests/Dispatch.Browser test
```

Build the frontend first using the earlier commands. Linux environments may need Playwright's browser system dependencies. `PLAYWRIGHT_CHROMIUM_EXECUTABLE` can select an existing Chromium executable instead of the managed browser. Browser diagnostics are written under `tests/Dispatch.Browser/test-results`.
