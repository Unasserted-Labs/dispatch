#!/usr/bin/env python3
"""Exercise the actual Aspire launch profile, dashboard, Vite proxy and owner pairing."""
import http.cookiejar
import json
import os
from pathlib import Path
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


def main():
    # Windows CI may use cp1252 even though Aspire's diagnostics contain Unicode.
    sys.stdout.reconfigure(encoding="utf-8", errors="backslashreplace")
    with tempfile.TemporaryDirectory(prefix="dispatch-aspire-", ignore_cleanup_errors=True) as directory:
        data = Path(directory) / "data"
        log_path = Path(directory) / "apphost.log"
        env = dict(os.environ, Dispatch__DataDirectory=str(data), Dispatch__NoBrowser="true",
                   Mail__LiveSendingEnabled="false", Mail__ReceiveEnabled="false", Mail__From="capture@dispatch.local")
        client = urllib.request.build_opener(urllib.request.ProxyHandler({}),
                                            urllib.request.HTTPCookieProcessor(http.cookiejar.CookieJar()))

        def get(url):
            with client.open(url, timeout=3) as response:
                return response.read()

        def wait_for(check, description, process, seconds=180):
            deadline = time.monotonic() + seconds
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

        with log_path.open("w", encoding="utf-8") as log:
            kwargs = {"creationflags": subprocess.CREATE_NEW_PROCESS_GROUP} if os.name == "nt" else {"start_new_session": True}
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
                launch = data / "owner-launch.txt"
                wait_for(launch.exists, "private pairing link", process)
                url = urllib.parse.urlsplit(launch.read_text().strip())
                assert f"{url.scheme}://{url.netloc}" == WEB, "Owner link must target the Vite UI"
                token = urllib.parse.parse_qs(url.fragment)["pair"][0]
                request = urllib.request.Request(WEB + "/session", method="POST",
                    data=json.dumps({"token": token}).encode(),
                    headers={"Content-Type": "application/json", "X-Dispatch-UI": "1", "Origin": WEB})
                with client.open(request, timeout=5) as response:
                    assert json.load(response)["paired"]
                assert json.loads(get(WEB + "/api/workspaces")), "No paired workspace through Vite"
                print("PASS: Aspire dashboard, API, Vite proxy and owner pairing using the DISPATCH launch profile")
            except Exception:
                log.flush()
                print(log_path.read_text(encoding="utf-8", errors="replace")[-24000:])
                raise
            finally:
                if os.name == "nt":
                    subprocess.run(["taskkill", "/PID", str(process.pid), "/T", "/F"],
                                   stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, check=False)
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
