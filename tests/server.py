"""Exercise the TLS listener and prove it cannot use desktop pairing or MCP routes."""
from fixture import COMMAND
from pathlib import Path
import http.client
import json
import os
import secrets
import socket
import ssl
import subprocess
import tempfile
import time

def port():
    with socket.socket() as sock:
        sock.bind(('127.0.0.1', 0))
        return sock.getsockname()[1]

with tempfile.TemporaryDirectory() as tmp:
    root = Path(tmp)
    key = secrets.token_hex(32)
    (root/'key').write_text(key)
    def openssl(*args):
        subprocess.run(['openssl', *args], check=True, cwd=tmp, stderr=subprocess.DEVNULL)
    openssl('req','-x509','-newkey','rsa:2048','-nodes','-days','1','-subj','/CN=localhost',
            '-addext','subjectAltName=DNS:localhost','-keyout','server.key','-out','server.crt')
    openssl('pkcs12','-export','-out','server.pfx','-inkey','server.key','-in','server.crt','-passout','pass:test')
    tls = ssl.create_default_context(cafile=str(root/'server.crt'))
    remote = port()
    origin = 'https://localhost:'+str(remote)
    env = dict(os.environ, Dispatch__DataDirectory=tmp, Dispatch__Port=str(port()), Server__Origin=origin,
               Server__KeyFile=str(root/'key'),Server__Certificate=str(root/'server.pfx'),Server__CertificatePassword='test')
    proc = subprocess.Popen(COMMAND+['--no-browser'],env=env)
    try:
        for i in range(250):
            if proc.poll() is not None:
                raise RuntimeError('Server exited')
            try:
                with socket.create_connection(('127.0.0.1',remote),timeout=1): break
            except OSError:
                time.sleep(.1)
        def post(path,expected,body=None,cookie='',source=origin):
            conn=http.client.HTTPSConnection('localhost',remote,context=tls,timeout=10)
            conn.request('POST',path,json.dumps(body or {'operation':'get_status'}),
                        {'Content-Type':'application/json','Origin':source,'Cookie':cookie,'X-Dispatch-UI':'1'})
            response=conn.getresponse()
            data=response.read()
            assert response.status==expected,(path,response.status,data[:100])
            conn.close()
            return response.getheader('Set-Cookie','')
        post('/api/action',401)
        post('/session',401,{'token':'incorrect'})
        post('/session',403,{'token':key},source='https://example.org')
        header=post('/session',200,{'token':key})
        assert all(w in header.lower() for w in ['secure','httponly','samesite=strict'])
        cookie=header.split(';')[0]
        post('/api/action',200,cookie=cookie)
        post('/api/action',403,cookie=cookie,source='http://127.0.0.1')
        post('/agent/action',403,cookie=cookie)
        post('/api/action',403,{'operation':'create_grant'},cookie)
        post('/session/logout',200,cookie=cookie)
        post('/api/action',401,cookie=cookie)
        print('PASS TLS, owner authentication, origin checks, session revocation and local-only MCP')
    finally:
        proc.terminate()
        proc.wait(timeout=20)
