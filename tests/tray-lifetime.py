"""Isolated X11 check. Put the pinned FRAME benchmarks directory on PYTHONPATH."""
import os
from pathlib import Path
import socket
import subprocess
import sys
import tempfile
from time import sleep

from bench_apps import health, released, tree, wait_for, window, x11
from tray_driver import TrayDriver


def app_children(host, describe=False):
    # GTK image loaders can use bubblewrap even when no WebView exists.
    # Match actual WebKit processes and the specific renderer role. Never
    # print arguments. Resource benchmarks still include all helpers.
    children = []
    for pid, _ in tree(host.pid):
        if pid == host.pid:
            continue
        try:
            name = Path(f"/proc/{pid}/comm").read_text().strip()
            renderer = name.startswith("Dispatch") and b"--window" in Path(
                f"/proc/{pid}/cmdline").read_bytes().split(bytes(1))
        except (FileNotFoundError, ProcessLookupError):
            continue
        if describe:
            print("Child process", name, "window role", renderer, flush=True)
        if renderer or name.startswith("WebKit"):
            children.append(name)
    return children


with socket.socket() as sock:
    sock.bind(("127.0.0.1", 0))
    port = sock.getsockname()[1]

with tempfile.TemporaryDirectory() as profile:
    tray = TrayDriver()
    env = {k: v for k, v in os.environ.items() if not k.lower().startswith(
        ("dispatch__", "database__", "server__", "mail__", "openai"))}
    env.update(HOME=profile, XDG_CONFIG_HOME=profile + "/config", XDG_CACHE_HOME=profile + "/cache",
               XDG_DATA_HOME=profile + "/share", DOTNET_BUNDLE_EXTRACT_BASE_DIR=profile + "/bundle",
               Dispatch__Port=str(port), Dispatch__DataDirectory=profile + "/data")
    host = subprocess.Popen([str(Path(sys.argv[1]).resolve()), "--background"], cwd=profile, env=env,
                            start_new_session=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    try:
        wait_for(lambda: health(port), 60, "startup", host)
        tray.wait_for_icon()
        sleep(1)
        assert not app_children(host, describe=True), "Unexpected renderer at startup"
        assert not window("dispatch") and not window("dispatch", True), "Visible background window"
        tray.review()
        review = wait_for(lambda: window("dispatch", True), 20, "focused review", host)
        assert "Dispatch" in app_children(host, describe=True), "Expected a separate renderer"
        sleep(4)
        x11("xdotool", "windowactivate", "--sync", review[0], "mousemove",
            "--window", review[0], str(review[1] - 35), "28", "click", "1")
        wait_for(lambda: not app_children(host) and not window("dispatch", True), 15, "in-app close", host)
        assert health(port)
        tray.open()
        panel = wait_for(lambda: window("dispatch", True), 20, "tray overview", host)
        assert panel[1] < review[1], "Overview should be narrower than review"
        sleep(2)
        x11("xdotool", "windowactivate", "--sync", panel[0], "key", "alt+F4")
        wait_for(lambda: not app_children(host), 15, "panel released", host)
        tray.workspace()
        wait_for(lambda: window("dispatch"), 20, "full workspace", host)
        sleep(3)
        tray.quit()
        assert host.wait(timeout=20) == 0
        wait_for(lambda: released(port) and not app_children(host) and not window("dispatch"), 15, "owner and child shutdown")
        print("PASS tray-only launch, review close, reopen and quit with a live window")
    finally:
        if host.poll() is None:
            host.terminate()
            host.wait(timeout=15)
        tray.close()
