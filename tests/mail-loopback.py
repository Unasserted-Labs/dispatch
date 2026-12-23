#!/usr/bin/env python3
"""End-to-end loopback SMTP/IMAP test. Linux, Python 3.10+, OpenSSL 1.1.1+.

Run python3 tests/mail-loopback.py after building Dispatch.Api in Release.
Both TLS listeners bind to 127.0.0.1. No relaying, persistent CA or external account.
"""
import base64
import contextlib
import email.policy
from email.message import EmailMessage
import shlex
import socketserver
import ssl
import subprocess
import tempfile
import threading
from pathlib import Path

from fixture import App

HOST = "127.0.0.1"
OWNER = "owner@example.invalid"
PEER = "aya@example.invalid"
PASSWORD = "local-synthetic-only"


class Session(socketserver.StreamRequestHandler):
    def send(self, line):
        self.wfile.write(line.encode("ascii") + b"\r\n")

    def handle(self):
        if self.server.role == "smtp":
            self.smtp()
        else:
            self.imap()

    def smtp(self):
        self.send("220 localhost test")
        authenticated = False
        for line in self.rfile:
            cmd = line.decode().strip()
            if cmd.startswith("EHLO "):
                self.send("250-localhost\r\n250 AUTH PLAIN")
            elif cmd.startswith("AUTH PLAIN"):
                if cmd == "AUTH PLAIN":
                    self.send("334 ")
                    payload = self.rfile.readline()
                else:
                    payload = cmd.split()[2]
                authenticated = base64.b64decode(payload).split(b"\x00")[-2:] == [OWNER.encode(), PASSWORD.encode()]
                self.send("235 authenticated" if authenticated else "535 rejected")
            elif cmd == "QUIT":
                self.send("221 goodbye")
                return
            elif not authenticated:
                self.send("530 authenticate")
            elif cmd == f"MAIL FROM:<{OWNER}>" or cmd == f"RCPT TO:<{PEER}>":
                self.send("250 ok")
            elif cmd == "RSET":
                self.send("250 reset")
            elif cmd == "DATA":
                self.send("354 begin")
                raw = self.read_data()
                self.server.sends.append(raw)
                if b"Refuse permanently" in raw:
                    self.send("550 permanent refusal")
                    continue
                if b"Refuse temporarily" in raw:
                    self.send("450 temporary refusal")
                    continue
                if b"Lost acknowledgement" in raw:
                    return  # DATA received but the provider never confirms acceptance.
                self.server.folders["Sent"].append(raw)
                self.send("250 accepted")
            else:
                self.send("550 rejected by local fixture")

    def read_data(self):
        lines = []
        for line in self.rfile:
            if line == b".\r\n":
                return b"".join(lines)
            lines.append(line[1:] if line.startswith(b"..") else line)
        raise EOFError("client closed before end of SMTP data")

    def imap(self):
        self.send("* OK [CAPABILITY IMAP4rev1] localhost")
        selected = []
        authenticated = False
        for line in self.rfile:
            tag, cmd, *args = shlex.split(line.decode())
            if cmd == "CAPABILITY":
                self.send("* CAPABILITY IMAP4rev1")
            elif cmd == "LOGIN":
                authenticated = args == [OWNER, PASSWORD]
                if not authenticated:
                    self.send(f"{tag} NO credentials")
                    continue
            elif cmd == "LOGOUT":
                self.send("* BYE closing")
                self.send(f"{tag} OK logout")
                return
            elif not authenticated:
                self.send(f"{tag} NO authenticate")
                continue
            elif cmd == "LIST":
                for folder in self.server.folders:
                    if args[-1].lower() in (folder.lower(), "*", "%"):
                        self.send(f'* LIST () "/" "{folder}"')
                if not args[-1]:
                    self.send('* LIST (\\Noselect) "/" ""')
            elif cmd == "STATUS":
                self.send(f'* STATUS "INBOX" (UNSEEN {len(self.server.folders["INBOX"])})')
            elif cmd == "CREATE":
                self.server.folders[args[0]] = []
            elif cmd in ("EXAMINE", "SELECT"):
                if args[0] == "Sent" and self.server.outage.is_set():
                    self.send(f"{tag} NO temporarily unavailable")
                    continue
                selected = self.server.folders[args[0]].copy()
                self.send("* FLAGS (\\Seen)")
                self.send(f"* {len(selected)} EXISTS")
                self.send(f"* OK [UIDVALIDITY {self.server.epoch}] local")
                self.send(f"* OK [UIDNEXT {len(selected)+1}] next")
                access = "READ-ONLY" if cmd == "EXAMINE" else "READ-WRITE"
                self.send(f"{tag} OK [{access}] opened")
                continue
            elif cmd == "FETCH":
                # The initial recent history page is bounded by a sequence number.
                start = int(args[0].split(":")[0])
                if "ENVELOPE" in line.decode().upper():
                    self.send(f'* {start} FETCH (UID {start} FLAGS () ENVELOPE (NIL "Header" NIL NIL NIL NIL NIL NIL NIL "<first@example.invalid>"))')
                else:
                    self.send(f"* {start} FETCH (UID {start})")
            elif cmd == "UID" and args[0] == "STORE":
                self.server.stored = args
            elif cmd == "UID" and args[0] == "FETCH":
                first, _, last = args[1].partition(":")
                for uid, body in enumerate(selected, 1):
                    # For a range N:* the most recent UID can be returned even when N is too high.
                    minimum = min(int(first), len(selected)) if last == "*" else int(first)
                    if uid < minimum or (last != "*" and uid > int(last or first)):
                        continue
                    if "ENVELOPE" in line.decode().upper():
                        self.send(f'* {uid} FETCH (UID {uid} ENVELOPE (NIL "Header" NIL NIL NIL NIL NIL NIL NIL "<first@example.invalid>"))')
                    elif "RFC822.SIZE" in line.decode().upper():
                        self.send(f"* {uid} FETCH (UID {uid} RFC822.SIZE {len(body)})")
                    else:
                        self.send(f"* {uid} FETCH (UID {uid} BODY[] {{{len(body)}}}")
                        self.wfile.write(body)
                        self.send(")")
            elif cmd not in ("NOOP", "CLOSE"):
                self.send(f"{tag} BAD unsupported")
                raise ValueError(f"Unsupported IMAP {cmd}")
            self.send(f"{tag} OK done")


@contextlib.contextmanager
def servers(root, folders, sends):
    cert, key = root / "test.pem", root / "test.key"
    subprocess.run(["openssl", "req", "-x509", "-newkey", "rsa:2048", "-nodes", "-days", "1",
                    "-subj", "/CN=localhost", "-addext", "subjectAltName=IP:127.0.0.1",
                    "-keyout", key, "-out", cert], check=True, stderr=subprocess.DEVNULL)
    tls = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
    tls.load_cert_chain(cert, key)
    peers = {}
    with contextlib.ExitStack() as stack:
        for role in ("smtp", "imap"):
            server = stack.enter_context(socketserver.ThreadingTCPServer((HOST, 0), Session))
            server.daemon_threads = True
            server.role = role
            server.folders = folders
            server.sends = sends
            server.outage = threading.Event()
            server.epoch = 1
            peers[role] = server
            server.socket = tls.wrap_socket(server.socket, server_side=True)
            threading.Thread(target=server.serve_forever, daemon=True).start()
            stack.callback(server.shutdown)
        yield peers, str(cert)


def message(sender, recipient, body, message_id, parent=None, subtype="plain"):
    mime = EmailMessage(policy=email.policy.SMTP)
    mime["From"], mime["To"] = sender, recipient
    mime["Subject"], mime["Message-ID"] = "Re: Opening hours", f"<{message_id}@example.invalid>"
    if parent:
        mime["In-Reply-To"] = mime["References"] = parent
    mime.set_content(body, subtype=subtype)
    return mime.as_bytes()


def settings(server):
    return dict(host=HOST, port=server.server_address[1], username=OWNER, password=PASSWORD, sentFolder="Sent")


def exercise(root, peers, cert, folders, sends):
    imap, smtp = settings(peers["imap"]), settings(peers["smtp"])
    with App(root, SSL_CERT_FILE=cert) as app:
        app.switch(OWNER)
        app.call("configure_mail", reader="none", sender="smtp", smtp=smtp)
        app.call("test_mail")
        app.call("sync_mail", expected=409)
        app.call("configure_mail", reader="imap", sender="none", imap=imap)
        app.call("test_mail")
        app.call("set_delivery", live=True, confirm=OWNER, expected=403)
        app.call("configure_mail", verify=True, reader="imap", sender="smtp", imap=imap, smtp=smtp)
        assert not app.call("get_status")["live"]
        assert PASSWORD not in str(app.call("get_status"))
        app.call("test_mail")
        assert app.call("sync_mail")["sentVisible"]
        assert app.call("get_status")["unread"] == len(folders["INBOX"])
        peers["imap"].outage.set()
        assert not app.call("sync_mail")["sentVisible"]
        peers["imap"].outage.clear()
        assert app.call("sync_mail")["sentVisible"]
        assert app.call("get_status")["unread"] == len(folders["INBOX"])
        assert not sends
        assert not app.call("search_contacts")
        threads = app.call("search_threads", query="予約")
        assert len(threads) == 1, threads
        thread = threads[0]["thread"]
        conversation = app.call("get_thread", thread=thread)
        assert len(conversation) == 2 and {m["direction"] for m in conversation} == {"inbox", "sent"}, conversation
        assert any(f["name"]=="INBOX" for f in app.call("refresh_folders"))
        assert any(f["name"]=="Receipts" for f in app.call("create_folder",name="Receipts"))
        assert app.call("browse_folder",folder="INBOX")[0]["subject"]=="Header"
        original = next(m["id"] for m in conversation if m["direction"]=="inbox")
        app.call("organize",id=original,kind="Read")
        assert "+FLAGS" in str(peers["imap"].stored)
        app.call("organize",409,id=original,kind="Move",folder="Receipts")
        assert "hidden" not in str(conversation) and "<p>" not in str(conversation)
        draft = app.call("save_draft", thread=thread, body="Yes, we are open.")
        assert app.call("submit_draft", id=draft["id"])["state"] == "Captured"
        assert not sends

    # A UID epoch change replays recent history without duplicating messages.
    peers["imap"].epoch += 1
    with App(root, SSL_CERT_FILE=cert) as app:
        app.call("sync_mail")
        assert len(app.call("get_thread", thread=thread)) == 3
        event = message(PEER, OWNER, "Will you open tomorrow?", "question", "<previous@example.invalid>")
        folders["INBOX"].extend([event, event])
        app.call("sync_mail")
        assert len(app.call("get_thread", thread=thread)) == 4

        # All delivery below terminates at the temporary loopback TLS SMTP capture.
        app.call("set_delivery", live=True, confirm=OWNER)
        for body, state in [("Yes, こんにちは!", "Accepted"), ("Refuse permanently", "Failed"),
                            ("Lost acknowledgement", "Unknown")]:
            draft = app.call("save_draft", thread=thread, body=body)
            assert app.call("submit_draft", live=True, id=draft["id"])["state"] == state
            assert app.call("submit_draft", live=True, id=draft["id"])["state"] == state
        assert len(sends) == 3
        received = email.message_from_bytes(sends[0], policy=email.policy.default)
        assert str(received["From"]) == OWNER and str(received["To"]) == PEER
        assert str(received["In-Reply-To"]) == "<question@example.invalid>" and "こんにちは" in received.get_content()
        app.call("sync_mail")
        assert len(app.call("get_thread", thread=thread)) == 7

    with App(root, SSL_CERT_FILE=cert) as app:
        assert app.call("submit_draft", live=True, id=draft["id"])["state"] == "Unknown"
        assert len(sends) == 3
        # Provider-side Sent evidence resolves an ambiguous result, with no retry.
        folders["Sent"].append(sends[-1])
        app.call("sync_mail")
        assert app.call("submit_draft", live=True, id=draft["id"])["state"] == "Accepted"
        assert len(sends) == 3


if __name__ == "__main__":
    with tempfile.TemporaryDirectory() as directory:
        root = Path(directory)
        folders = {"INBOX": [message(PEER, OWNER, "<p>予約?</p><script>hidden</script>", "first", subtype="html")],
                   "Sent": [message(OWNER, PEER, "Earlier response", "previous", "<first@example.invalid>")]}
        sends = []
        with servers(root, folders, sends) as (peers, cert):
            exercise(root, peers, cert, folders, sends)
    print("PASS loopback TLS IMAP Inbox/Sent, reply capture, SMTP outcomes, restart and reconciliation")
