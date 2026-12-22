"""Exercise the actual process with isolated data and loopback requests."""
import http.cookiejar
import json
import os
import socket
import subprocess
import time
import urllib.error
import urllib.request
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
EXECUTABLE = os.getenv('DISPATCH_EXECUTABLE')
COMMAND = [str(ROOT / EXECUTABLE)] if EXECUTABLE else ['dotnet', str(ROOT / 'src/Dispatch.Api/bin/Release/net10.0/Dispatch.Api.dll')]


class App:
    def __init__(self, path, **env):
        self.path = Path(path)
        if connection := os.getenv("DISPATCH_TEST_POSTGRES"):
            import hashlib
            database = "test_" + hashlib.sha256(str(path).encode()).hexdigest()[:16]
            env.update(Database__Provider="PostgreSQL", Database__ConnectionString=connection+";Database="+database)
        with socket.socket() as sock:
            sock.bind(('127.0.0.1', 0))
            self.port = sock.getsockname()[1]
        self.url = f'http://127.0.0.1:{self.port}'
        self.http = urllib.request.build_opener(urllib.request.ProxyHandler({}),
                                                urllib.request.HTTPCookieProcessor(http.cookiejar.CookieJar()))
        self.launch = self.path / 'DispatchMailboxV1/owner-launch.txt'
        self.launch.unlink(missing_ok=True)
        self.process = subprocess.Popen(COMMAND + ['--no-browser', f'--Dispatch:DataDirectory={self.path}',
                                            f'--Dispatch:Port={self.port}'], env={**os.environ, **env})
        try:
            for _ in range(300):
                if self.process.poll() is not None:
                    raise RuntimeError('Application exited')
                if self.launch.exists():
                    try:
                        self.http.open(self.url + '/health', timeout=2).close()
                        break
                    except OSError:
                        pass
                time.sleep(.1)
            self.token = self.launch.read_text().split('#pair=')[1]
            self.post('/session', {'token': self.token})
            self.box = self.call('get_status')['mailboxId']
        except BaseException:
            self.stop()
            raise

    def post(self, path, data, expected=200, **headers):
        req = urllib.request.Request(self.url + path, json.dumps(data).encode(),
                {'Content-Type': 'application/json', 'X-Dispatch-UI': '1', **headers})
        try:
            response = self.http.open(req, timeout=40)
        except urllib.error.HTTPError as error:
            response = error
        with response:
            body = json.load(response)
            assert response.code == expected, (response.code, body)
            return body

    def call(self, operation, expected=200, **args):
        return self.post('/api/action', {'operation': operation, 'input': args,
                         'mailboxId': getattr(self, 'box', '')}, expected)

    def switch(self, email):
        self.box = self.call('create_mailbox', email=email)['mailboxId']

    def stop(self):
        self.process.terminate()
        self.process.wait(timeout=15)

    def __enter__(self):
        return self

    def __exit__(self, *args):
        self.stop()
