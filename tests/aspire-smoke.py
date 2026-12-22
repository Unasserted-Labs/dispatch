#!/usr/bin/env python3
"""Exercise the actual Aspire launch profile, dashboard, Vite proxy and owner pairing."""
import http.cookiejar
import json
import os
from pathlib import Path
import re
import signal
import socket
import subprocess
import sys
import tempfile
import time
import urllib.error
import urllib.parse
import urllib.request

ROOT = Path(__file__).resolve().parents[1]
API = "http://127.0.0.1:5288"
WEB = "http://127.0.0.1:5174"


def redact_launch_tokens(text):
    """Development dashboards can put a temporary access token in their URL."""
    return re.sub(r"([?&#](?:t|token|access_token|pair)=)[^\s&\"<>]+", r"\1[redacted]", text, flags=re.IGNORECASE)


def apphost_failure_context(started_at):
    """The CLI can return zero while its AppHost stops before opening the backchannel.

    Inspect only recent logs that identify this checkout, and emit exception
    types/known socket errors, never environment values or persisted log text.
    """
    directory = Path.home() / ".aspire" / "logs"
    project = str(ROOT / "src/Dispatch.AppHost/Dispatch.AppHost.csproj").replace("\\", "/").casefold()
    details = []
    try:
        candidates = sorted(directory.glob("cli_*.log"), key=lambda p: p.stat().st_mtime, reverse=True)[:5]
        for path in candidates:
            if path.stat().st_mtime < started_at - 2:
                continue
            with path.open("rb") as file:
                file.seek(max(0, path.stat().st_size - 131072))
                text = file.read().decode("utf-8", errors="replace")
            if project not in text.replace("\\", "/").casefold():
                continue
            for line in text.splitlines():
                if "[AppHost]" not in line:
                    continue
                exception = re.search(r"\b(System\.[\w.]+Exception)(?: \((\d+)\))?", line)
                if exception:
                    detail = exception.group(1) + (f" ({exception.group(2)})" if exception.group(2) else "")
                    for reason in ("Permission denied", "Operation not permitted", "Address already in use"):
                        if reason in line:
                            detail += ": " + reason
                    details.append(detail)
                for service in ("Aspire.Hosting.Cli.BackchannelService", "Aspire.Hosting.Backchannel.AuxiliaryBackchannelService"):
                    if service in line:
                        details.append("Startup service: " + service)
    except OSError:
        return []
    return list(dict.fromkeys(details))[:12]


def main():
    # Windows CI may use cp1252 even though Aspire's diagnostics contain Unicode.
    sys.stdout.reconfigure(encoding="utf-8", errors="backslashreplace")
    with tempfile.TemporaryDirectory(prefix="dispatch-aspire-", ignore_cleanup_errors=True) as directory:
        data = Path(directory) / "data"
        log_path = Path(directory) / "apphost.log"
        env = dict(os.environ, Dispatch__DataDirectory=str(data), Dispatch__NoBrowser="true")
        client = urllib.request.build_opener(urllib.request.ProxyHandler({}),
                                            urllib.request.HTTPCookieProcessor(http.cookiejar.CookieJar()))

        def get(url):
            with client.open(url, timeout=3) as response:
                return response.read()

        def wait_for(check, description, process):
            print(f"Checking {description}", flush=True)
            last_error = None
            while time.monotonic() < deadline:
                if process.poll() is not None:
                    raise RuntimeError(f"AppHost exited with status {process.returncode} before {description}")
                try:
                    if check():
                        return
                except (OSError, ValueError) as error:
                    last_error = error
                time.sleep(0.5)
            raise RuntimeError(f"Timed out checking {description}: {last_error}")

        def dashboard():
            with socket.create_connection(("localhost", 15889), timeout=2):
                return True

        def health(url):
            return json.loads(get(url + "/health")).get("status") == "ok"

        # Keep ATLAS's default endpoints occupied while DISPATCH starts. This
        # catches accidental reuse without launching a second repository or DB.
        atlas_sentinels = []
        for port in (5173, 5188, 15888, 18889, 18890):
            sentinel = socket.socket()
            try:
                sentinel.bind(("127.0.0.1", port))
                sentinel.listen()
                atlas_sentinels.append(sentinel)
            except OSError:
                # An actual local ATLAS instance may already own this port.
                sentinel.close()

        with log_path.open("w", encoding="utf-8") as log:
            kwargs = {"creationflags": subprocess.CREATE_NEW_PROCESS_GROUP} if os.name == "nt" else {"start_new_session": True}
            started_at = time.time()
            # All readiness probes belong to a single launch. A stalled service
            # should not reset the deadline for every downstream dependency.
            deadline = time.monotonic() + 180
            process = subprocess.Popen(
                # Aspire 17 redirects dotnet run through its CLI, which runs the
                # development (Debug) AppHost. Do not pass a Release/no-build
                # combination; let the CLI build its normal development graph.
                ["dotnet", "run", "--project", "src/Dispatch.AppHost/Dispatch.AppHost.csproj",
                 "--launch-profile", "http"],
                cwd=ROOT, env=env, stdin=subprocess.DEVNULL, stdout=log, stderr=subprocess.STDOUT, **kwargs)
            try:
                wait_for(dashboard, "DISPATCH Aspire dashboard on 15889", process)
                wait_for(lambda: health(API), "API on 5288", process)
                wait_for(lambda: health(WEB), "Vite proxy on 5174", process)
                assert b'id="root"' in get(WEB + "/"), "Vite did not serve the React UI"
                launch = data / "DispatchMailboxV1" / "owner-launch.txt"
                wait_for(launch.exists, "private pairing link", process)
                url = urllib.parse.urlsplit(launch.read_text().strip())
                assert f"{url.scheme}://{url.netloc}" == WEB, "Owner link must target the Vite UI"
                token = urllib.parse.parse_qs(url.fragment)["pair"][0]
                request = urllib.request.Request(WEB + "/session", method="POST",
                    data=json.dumps({"token": token}).encode(),
                    headers={"Content-Type": "application/json", "X-Dispatch-UI": "1", "Origin": WEB})
                print("Pairing the browser through the Vite proxy", flush=True)
                with client.open(request, timeout=5) as response:
                    assert json.load(response)["paired"]
                request = urllib.request.Request(WEB + "/api/action", method="POST",
                    data=json.dumps({"operation": "get_status"}).encode(),
                    headers={"Content-Type": "application/json", "X-Dispatch-UI": "1", "Origin": WEB})
                with client.open(request, timeout=5) as response:
                    status = json.load(response)
                    assert not status["live"] and not status["enabled"]
                print("PASS: Aspire dashboard, API, Vite proxy and owner pairing while ATLAS ports are occupied")
            except Exception:
                log.flush()
                print(redact_launch_tokens(log_path.read_text(encoding="utf-8", errors="replace")[-24000:]))
                for detail in apphost_failure_context(started_at):
                    print("AppHost diagnostic: " + detail)
                raise
            finally:
                for sentinel in atlas_sentinels:
                    sentinel.close()
                print("Stopping the Aspire process tree", flush=True)
                if os.name == "nt":
                    try:
                        subprocess.run(["taskkill", "/PID", str(process.pid), "/T", "/F"], timeout=15,
                                       stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, check=False)
                    except subprocess.TimeoutExpired:
                        print("Windows process tree cleanup timed out", flush=True)
                        process.kill()
                else:
                    try:
                        os.killpg(process.pid, signal.SIGTERM)
                    except ProcessLookupError:
                        pass
                try:
                    process.wait(timeout=15)
                except subprocess.TimeoutExpired:
                    process.kill()
                    process.wait(timeout=5)


if __name__ == "__main__":
    main()
