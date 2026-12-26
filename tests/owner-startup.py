"""Compare two Release apphosts with local SQLite and no browser or provider."""
from http.client import HTTPConnection, HTTPException
import argparse
import json
import os
from pathlib import Path
import socket
from statistics import median
import subprocess
import tempfile
import time


def owner_memory(pid):
    import psutil
    process = psutil.Process(pid)
    if os.name == 'nt':
        return dict(private_kib=process.memory_info().private // 1024)
    return dict(pss_kib=process.memory_full_info().pss // 1024)


def measure(exe, profile, memory):
    with socket.socket() as s:
        s.bind(('127.0.0.1', 0))
        port = s.getsockname()[1]
    env = {k: v for k, v in os.environ.items() if not k.lower().startswith(
        ('dispatch__', 'database__', 'server__', 'mail__', 'openai', 'aspnetcore_'))}
    env.update(Dispatch__DataDirectory=str(profile / 'data'), Dispatch__Port=str(port),
               DOTNET_BUNDLE_EXTRACT_BASE_DIR=str(profile / 'bundles'), DOTNET_ENVIRONMENT='Production')
    start = time.monotonic()
    with subprocess.Popen([exe, '--no-browser'], env=env, cwd=profile,
                          stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL) as app:
        try:
            while time.monotonic() - start < 45:
                if app.poll() is not None:
                    raise RuntimeError(f'Owner exited during startup ({app.returncode})')
                # A refused connection on Windows can take seconds. Bound only the
                # connect phase so the first successful request can finish normally.
                client = HTTPConnection('127.0.0.1', port, timeout=.035)
                try:
                    client.connect()
                    client.sock.settimeout(2)
                    client.request('GET', '/health')
                    reply = client.getresponse()
                    if reply.status == 200 and json.load(reply) == {'status': 'ok'}:
                        elapsed = round(1000 * (time.monotonic() - start), 2)
                        return dict(health_ms=elapsed, **(owner_memory(app.pid) if memory else {}))
                except (OSError, HTTPException):
                    pass
                finally:
                    client.close()
                time.sleep(.01)
            raise TimeoutError('Owner health check')
        finally:
            if app.poll() is None:
                app.terminate()
                try:
                    app.wait(timeout=15)
                except subprocess.TimeoutExpired:
                    app.kill()
                    raise


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('baseline', type=Path)
    parser.add_argument('candidate', type=Path)
    parser.add_argument('--pairs', type=int, default=6)
    parser.add_argument('--memory', action='store_true', help='Sample the owner at health (requires psutil)')
    args = parser.parse_args()
    if args.pairs < 2 or args.pairs % 2:
        parser.error('Choose an even number of pairs to balance launch order')
    builds = {key: getattr(args, key).resolve(strict=True) for key in ('baseline', 'candidate')}
    rows = []
    for pair in range(args.pairs):
        with tempfile.TemporaryDirectory() as temp:
            for build in builds:
                (Path(temp) / build).mkdir()
            for phase in ('fresh', 'restart'):
                for order, build in enumerate(list(builds)[::1 if pair % 2 == 0 else -1]):
                    result = measure(builds[build], Path(temp) / build, args.memory)
                    row = dict(pair=pair, profile=phase, build=build, order=order, **result)
                    rows.append(row)
                    print(json.dumps(row), flush=True)
    for phase in ('fresh', 'restart'):
        for build in builds:
            values = [r['health_ms'] for r in rows if r['profile'] == phase and r['build'] == build]
            print(json.dumps(dict(profile=phase, build=build, n=len(values), median_health_ms=median(values))))
