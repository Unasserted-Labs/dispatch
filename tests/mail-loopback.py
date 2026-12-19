#!/usr/bin/env python3
"""End-to-end loopback SMTP/IMAP test. Linux, Python 3.10+, OpenSSL 1.1.1+.

Run python3 tests/mail-loopback.py after building Dispatch.Api in Release.
Both TLS listeners bind to 127.0.0.1. No relaying, persistent CA or external account.
"""
import base64
import contextlib
import datetime as dt
import email.policy
from email.message import EmailMessage
import shlex
import socketserver
import ssl
import subprocess
import tempfile
import threading
import time
import urllib.parse

from smoke import App, eventually, require

HOST = "127.0.0.1"
STUDIO = "creators@studio.invalid"
CREATOR = "aya@example.invalid"
PASSWORD = "local-synthetic-only"
WAVE = [f"test{i}@example.invalid" for i in range(10)]
ENVELOPES = {f"RCPT TO:<{address}>" for address in [CREATOR, *WAVE]}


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
                authenticated = base64.b64decode(payload).split(b"\x00")[-2:] == [STUDIO.encode(), PASSWORD.encode()]
                self.send("235 authenticated" if authenticated else "535 rejected")
            elif cmd == "QUIT":
                self.send("221 goodbye")
                return
            elif not authenticated:
                self.send("530 authenticate")
            elif cmd == f"MAIL FROM:<{STUDIO}>" or cmd in ENVELOPES:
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
                authenticated = args == [STUDIO, PASSWORD]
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
            elif cmd == "EXAMINE":
                if args[0] == "Sent" and self.server.outage.is_set():
                    self.send(f"{tag} NO temporarily unavailable")
                    continue
                selected = self.server.folders[args[0]].copy()
                self.send("* FLAGS (\\Seen)")
                self.send(f"* {len(selected)} EXISTS")
                self.send("* OK [UIDVALIDITY 1] local")
                self.send(f"* OK [UIDNEXT {len(selected)+1}] next")
                self.send(f"{tag} OK [READ-ONLY] opened")
                continue
            elif cmd == "UID" and args[0] == "FETCH":
                first, _, last = args[1].partition(":")
                for uid, body in enumerate(selected, 1):
                    # For a range N:* the most recent UID can be returned even when N is too high.
                    minimum = min(int(first), len(selected)) if last == "*" else int(first)
                    if uid < minimum or (last != "*" and uid > int(last or first)):
                        continue
                    if "RFC822.SIZE" in line.decode().upper():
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
def servers(app, folders):
    cert, key = app.directory / "test.pem", app.directory / "test.key"
    subprocess.run(["openssl", "req", "-x509", "-newkey", "rsa:2048", "-nodes", "-days", "1",
                    "-subj", "/CN=localhost", "-addext", "subjectAltName=IP:127.0.0.1",
                    "-keyout", key, "-out", cert], check=True, stderr=subprocess.DEVNULL)
    tls = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
    tls.load_cert_chain(cert, key)
    app.environment.update({"SSL_CERT_FILE": str(cert), "Mail__Password": PASSWORD})
    with contextlib.ExitStack() as stack:
        for role in ("smtp", "imap"):
            server = stack.enter_context(socketserver.ThreadingTCPServer((HOST, 0), Session))
            server.daemon_threads = True
            server.role = role
            server.folders = folders
            server.sends = app.sends
            server.outage = app.outage
            server.socket = tls.wrap_socket(server.socket, server_side=True)
            threading.Thread(target=server.serve_forever, daemon=True).start()
            stack.callback(server.shutdown)
            app.command += [f"--Mail:{role}Host={HOST}", f"--Mail:{role}Port={server.server_address[1]}"]
        yield


class LoopbackApp(App):
    def start(self):
        self.log = self.log_path.open("a", encoding="utf-8")
        args = [*self.command, "--no-browser", f"--Dispatch:Port={self.port}", f"--Dispatch:UiOrigin={self.url}",
                f"--Dispatch:DataDirectory={self.data}", f"--Mail:From={STUDIO}", f"--Mail:Username={STUDIO}",
                "--Mail:ReceiveEnabled=true", "--Mail:LiveSendingEnabled=true", "--Mail:ImplicitTls=true",
                "--Mail:SentFolder=Sent", "--Mail:AppendSent=false", "--Mail:PollSeconds=2"]
        self.process = subprocess.Popen(args, cwd=self.directory, env=self.environment,
                                        stdin=subprocess.DEVNULL, stdout=self.log, stderr=subprocess.STDOUT)
        eventually(lambda: "DISPATCH_READY=" in self.log_path.read_text(), "API failed to start", 30)
        path = self.data / "owner-launch.txt"
        launch = eventually(lambda: path.read_text().strip() if path.exists() else None,
                            "Missing owner session")
        token = urllib.parse.parse_qs(urllib.parse.urlsplit(launch).fragment)["pair"][0]
        self.request("POST", "/session", {"token": token})


def message(sender, recipient, body, message_id, parent=None, subtype="plain"):
    mime = EmailMessage(policy=email.policy.SMTP)
    mime["From"], mime["To"] = sender, recipient
    mime["Subject"], mime["Message-ID"] = "Re: Degenerate Wizard", f"<{message_id}@studio.invalid>"
    if parent:
        mime["In-Reply-To"] = mime["References"] = parent
    mime.set_content(body, subtype=subtype)
    return mime.as_bytes()


def exercise(app, folders):
    app.start()
    result = app.request("POST", "/api/mail/test")[1]
    require("No message sent" in result["detail"] and not app.sends, "Connection test submitted mail")
    profile = app.request("GET", "/api/settings")[1]
    candidate = {**profile["mailbox"], "displayName": "Studio test", "password": PASSWORD}
    probe = app.request("POST", "/api/mail/test", candidate)[1]
    require("No message sent" in probe["detail"] and not app.sends, "Candidate test sent mail")
    require(app.request("GET", "/api/settings")[1]["revision"] == profile["revision"], "Test persisted changes")
    workspace = app.request("POST", "/api/workspaces", {"name": "HotBoxed Studios"})[1]["id"]
    action = lambda op, data: app.action(workspace, op, data)
    state = lambda: app.snapshot(workspace)
    app.request("PUT", "/api/settings", {"aiProvider": "Demo", "mailboxWorkspace": workspace, "mail": candidate, "confirmLive": True})
    contact = action("upsert_contact", {"name": "Aya", "email": CREATOR})
    action("review_contact", {"id": contact["id"], "version": contact["version"],
                              "addressStatus": "Verified", "submissionPreference": "OpenToPitches",
                              "contactBasis": "Invited", "outreachAuthorization": "Approved",
                              "reviewEvidence": [{"url": "https://example.invalid/contact", "note": "Invites demos."}]})
    eventually(lambda: "Last successful IMAP sync" in app.request("GET", "/api/settings")[1]["mailStatus"],
               "Mailbox did not initialize")
    require(not state()["messages"], "First poll imported old mail")

    def queue(**fields):
        draft = action("save_draft", {"subject": "Degenerate Wizard", **fields})
        selected = {"id": draft["id"], "version": draft["version"]}
        action("approve_draft", selected)
        delivery = action("queue_drafts", {"items": [selected]})[0]
        return draft["threadId"], delivery["id"]

    thread, _ = queue(contactId=contact["id"], body="こんにちは、Aya!")
    eventually(lambda: state()["messages"], "SMTP message was not submitted")
    sent = email.message_from_bytes(folders["Sent"][0], policy=email.policy.default)
    require(str(sent["To"]) == CREATOR and sent["From"].addresses[0].addr_spec == STUDIO and sent["From"].addresses[0].display_name == "Studio test" and "こんにちは" in sent.get_content(),
            "Unexpected SMTP message")
    reply = message(CREATOR, STUDIO, "<p>興味があります AAA11-333DD-ZZZZZ</p><script>hidden</script>",
                    "reply", sent["Message-ID"], subtype="html")
    folders["INBOX"].extend([reply, reply])
    eventually(lambda: any("興味" in m["body"] for m in state()["messages"]), "IMAP reply not imported")
    body = next(m["body"] for m in state()["messages"] if "興味" in m["body"])
    require("hidden" not in body and "AAA11" not in body and "<p>" not in body and "[key redacted]" in body,
            "Unsafe HTML or key exposed by imported mail")
    when = (dt.datetime.now(dt.timezone.utc) + dt.timedelta(hours=1)).isoformat()
    _, followup = queue(threadId=thread, body="Scheduled reply", notBefore=when)
    folders["Sent"].append(message(STUDIO, CREATOR, "Answered from webmail", "owner", "<reply@studio.invalid>"))
    eventually(lambda: any("Answered from webmail" in m["body"] for m in state()["messages"]),
               "Owner's external response was not reconciled")
    snapshot = state()
    require(any(d["id"] == followup and d["state"] == "Cancelled" for d in snapshot["deliveries"]),
            "Stale scheduled reply survived an owner response")
    require(len(snapshot["messages"]) == 3 and {m["threadId"] for m in snapshot["messages"]} == {thread},
            "Lost threading or duplicated a message")
    require(len(folders["Sent"]) == 2 and len(app.sends) == 1, "SMTP submitted unexpected messages")

    # SMTP 5xx is definitive, 4xx schedules delayed revalidation before any retry.
    _, rejected = queue(threadId=thread, body="Refuse permanently")
    eventually(lambda: any(d["id"] == rejected and d["state"] == "Rejected" for d in state()["deliveries"]),
               "Permanent refusal should not retry")
    _, deferred = queue(threadId=thread, body="Refuse temporarily")
    eventually(lambda: any(d["id"] == deferred and d["state"] == "Queued" and d["attempts"] == 1 and
                           dt.datetime.fromisoformat(d["dueAt"].replace("Z", "+00:00")) > dt.datetime.now(dt.timezone.utc)
                           for d in state()["deliveries"]), "Temporary refusal did not schedule a retry")
    require(len(app.sends) == 3, "Already retried a definitive or delayed failure")

    # Receipt lost after DATA. The next poll must never silently submit a replacement.
    _, uncertain = queue(threadId=thread, body="Lost acknowledgement")
    eventually(lambda: any(d["id"] == uncertain and d["state"] == "Unknown" for d in state()["deliveries"]),
               "An interrupted submission needs manual reconciliation")
    require(len(app.sends) == 4, "Expected exactly one ambiguous submission")
    app.stop()
    app.log_path.unlink()
    app.start()
    folders["INBOX"].append(message(CREATOR, STUDIO, "Please unsubscribe me.", "stop", "<owner@studio.invalid>"))
    eventually(lambda: state()["contacts"][0]["suppressed"], "No resumed Inbox sync or opt-out handling")
    require(len(app.sends) == 4 and len(state()["messages"]) == 4, "Replay after restart")
    require(any(d["id"] == deferred and d["state"] == "Cancelled" for d in state()["deliveries"]),
            "Revoked permission must cancel pending retries")

    # A copy from webmail belongs to the external recipient, not the studio sender.
    recipient = "newcontact@example.invalid"
    folders["Sent"].append(message(STUDIO, recipient, "Earlier webmail", "previous"))
    pending = eventually(lambda: next((q for q in state()["quarantine"] if q["to"] == recipient), None),
                         "Unknown Sent recipient was not held")
    action("upsert_contact", {"name": "Earlier correspondent", "email": recipient})
    action("import_quarantined", {"id": pending["id"], "version": pending["version"]})
    require(any(m["to"] == recipient and m["direction"] == "Outbound" for m in state()["messages"]),
            "Could not route a webmail message after importing its recipient")

    campaign(app, folders, action, state)


def campaign(app, folders, action, state):
    def ref(row):
        return {"id": row["id"], "version": row["version"]}

    contacts = action("upsert_contacts", {"items": [{"name": f"Creator {i}", "email": address}
                                                    for i, address in enumerate(WAVE)]})
    action("review_contacts", {"items": [
        {**ref(c), "addressStatus": "Verified", "submissionPreference": "OpenToPitches",
         "contactBasis": "Invited", "outreachAuthorization": "Approved",
         "reviewEvidence": [{"url": "https://example.invalid/press", "note": "Invites previews."}]}
        for c in contacts]})
    product = action("save_product", {"name": "Degenerate Wizard", "approved": True,
                     "storeUrl": "https://example.invalid/wizard", "facts": "Synthetic test."})
    wave = action("create_campaign", {"name": "TLS preview", "contactIds": [c["id"] for c in contacts],
                  "subjectTemplate": "Degenerate Wizard", "bodyTemplate": "Hello {{name}}!"})
    scope = {"campaignId": wave["id"]}
    wave = action("assign_product", {**scope, "version": wave["version"], "productId": product["id"]})
    action("prepare_campaign", {**scope, "version": wave["version"]})
    footer = "HotBoxed Studios · 123 Test Street · Reply STOP to opt out."
    action("save_mail_policy", {"version": 0, "footer": footer})
    preview = action("preview_release", scope)
    require({r["to"] for r in preview["rows"] if not r["reason"]} == set(WAVE), "Expected ten reviewed contacts")
    request = {**scope, **{k: preview[k] for k in ("digest", "expires", "requestId")},
               "items": [ref(r) for r in preview["rows"]]}
    before = len(app.sends)
    app.outage.set()
    eventually(lambda: "sync failed" in app.request("GET", "/api/settings")[1]["mailStatus"], "Sent outage ignored")
    receipt = action("approve_and_queue", request)
    ids = set(receipt["deliveryIds"])
    require(len(ids) == 10 and action("approve_and_queue", request) == receipt, "Duplicate queue request")
    time.sleep(2.5)  # Observe at least one delivery tick during the outage.
    require(len(app.sends) == before, "SMTP continued with stale Sent folder")
    app.outage.clear()
    eventually(lambda: {d["id"] for d in state()["deliveries"] if d["state"] == "Submitted" and d["id"] in ids}
               == ids, "Incomplete SMTP batch", 90)
    eventually(lambda: any(c["folder"] == "Sent" and c["lastUid"] == len(folders["Sent"])
                           for c in state()["mailboxCursors"]), "Sent sync did not catch up")
    sent = [email.message_from_bytes(raw, policy=email.policy.default) for raw in app.sends[before:]]
    require(len(sent) == 10 and {str(m["To"]) for m in sent} == set(WAVE), "Missing or duplicate SMTP recipient")
    require({str(m["X-Dispatch-Delivery"]) for m in sent} == ids and
            all(m.get_content().strip().endswith(footer) for m in sent), "Wrong receipt or missing footer")
    require(len([m for m in state()["messages"] if m["to"] in WAVE]) == 10, "Sent sync duplicated campaign mail")


if __name__ == "__main__":
    with tempfile.TemporaryDirectory() as directory:
        app = LoopbackApp(directory)
        app.sends = []
        app.outage = threading.Event()
        folders = {"INBOX": [message(CREATOR, STUDIO, "Old mail", "old")], "Sent": []}
        with servers(app, folders):
            try:
                exercise(app, folders)
            except Exception:
                if app.log_path.exists():
                    print(app.log_path.read_text()[-2000:])
                raise
            finally:
                app.stop()
    print("PASS local TLS SMTP/IMAP, Unicode, deduplication, threading, Sent, refusals, lost acknowledgement and 10-message campaign")
