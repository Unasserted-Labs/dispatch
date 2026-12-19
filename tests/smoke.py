#!/usr/bin/env python3
"""Real HTTP/MCP integration checks. Uses isolated SQLite + capture mail, never SMTP or AI.

Run after `dotnet build src/Dispatch.Api -c Release`.
DISPATCH_TEST_DLL selects a DLL; DISPATCH_EXECUTABLE selects a published executable.
Set DISPATCH_EXPECT_UI=1 when testing a build with the embedded web app.
"""
from __future__ import annotations

import contextlib
import datetime as dt
import email
import email.policy
import http.cookiejar
import json
import os
from pathlib import Path
import queue
import re
import shutil
import socket
import sqlite3
import subprocess
import tempfile
import threading
import time
import urllib.error
import urllib.parse
import urllib.request

ROOT = Path(__file__).resolve().parents[1]


def require(value, message):
    if not value:
        raise AssertionError(message)


def eventually(check, message, timeout=20):
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        value = check()
        if value:
            return value
        time.sleep(0.15)
    raise AssertionError(message)


class App:
    def __init__(self, directory):
        self.directory = Path(directory)
        self.data = self.directory / "data"
        self.log_path = self.directory / "server.log"
        with socket.socket() as sock:
            sock.bind(("127.0.0.1", 0))
            self.port = sock.getsockname()[1]
        self.url = f"http://127.0.0.1:{self.port}"
        executable = os.environ.get("DISPATCH_EXECUTABLE")
        dll = Path(os.environ.get("DISPATCH_TEST_DLL", str(ROOT / "src/Dispatch.Api/bin/Release/net10.0/Dispatch.Api.dll"))).resolve()
        self.command = [str(Path(executable).resolve())] if executable else [os.environ.get("DOTNET_HOST_PATH") or shutil.which("dotnet") or "dotnet", str(dll)]
        require(executable or dll.is_file(), "Build the API first, or set DISPATCH_TEST_DLL / DISPATCH_EXECUTABLE.")
        self.environment = {key: value for key, value in os.environ.items() if not key.upper().startswith(("MAIL__", "DISPATCH__", "OPENAI", "DISPATCH_AGENT_"))}
        self.environment.update({"ASPNETCORE_ENVIRONMENT": "Production", "DOTNET_ENVIRONMENT": "Production", "DOTNET_NOLOGO": "1"})
        self.process = None
        self.jar = http.cookiejar.CookieJar()
        self.client = urllib.request.build_opener(urllib.request.ProxyHandler({}), urllib.request.HTTPCookieProcessor(self.jar))

    def start(self):
        self.log = self.log_path.open("a", encoding="utf-8")
        # CLI configuration wins over inherited settings and disables all external integrations.
        args = self.command + ["--no-browser", f"--Dispatch:Port={self.port}", f"--Dispatch:UiOrigin={self.url}", f"--Dispatch:DataDirectory={self.data}", "--Mail:LiveSendingEnabled=false", "--Mail:ReceiveEnabled=false", "--Mail:From=capture@dispatch.local"]
        self.process = subprocess.Popen(args, cwd=self.directory, env=self.environment, stdin=subprocess.DEVNULL, stdout=self.log, stderr=subprocess.STDOUT)

        def ready():
            if self.process.poll() is not None:
                raise AssertionError("DISPATCH exited during startup:\n" + self.log_path.read_text()[-12000:])
            try:
                return self.request("GET", "/health")[1].get("status") == "ok"
            except (urllib.error.URLError, TimeoutError, OSError):
                return False

        eventually(ready, "DISPATCH did not become ready", 30)
        self.request("GET", "/api/workspaces", expected=401)
        launch = eventually(lambda: (self.data / "owner-launch.txt").read_text().strip() if (self.data / "owner-launch.txt").exists() else None, "No private launch link")
        token = urllib.parse.parse_qs(urllib.parse.urlsplit(launch).fragment)["pair"][0]
        self.request("POST", "/session", {"token": token})
        self.request("POST", "/session", {"token": token}, expected=401)
        require(not (self.data / "owner-launch.txt").exists(), "Pairing must consume the private launch file")

    def stop(self):
        if self.process is not None and self.process.poll() is None:
            self.process.terminate()
            try:
                self.process.wait(timeout=12)
            except subprocess.TimeoutExpired:
                self.process.kill()
                self.process.wait(timeout=5)
        if hasattr(self, "log"):
            self.log.close()
        self.jar.clear()

    def request(self, method, path, body=None, expected=200, token=None, headers=None):
        request_headers = {"X-Dispatch-UI": "1", **(headers or {})}
        if body is not None:
            request_headers["Content-Type"] = "application/json"
        if token:
            request_headers["Authorization"] = "Bearer " + token
        req = urllib.request.Request(self.url + path, method=method, data=None if body is None else json.dumps(body).encode(), headers=request_headers)
        try:
            response = self.client.open(req, timeout=5)
        except urllib.error.HTTPError as error:
            response = error
        with response:
            raw = response.read()
            value = json.loads(raw) if "application/json" in response.headers.get("Content-Type", "") and raw else raw.decode("utf-8", errors="replace")
            require(response.status == expected, f"{method} {path}: expected {expected}, received {response.status}: {value}")
            return response.status, value

    def action(self, workspace, operation, data=None, expected=200, token=None):
        return self.request("POST", "/agent/action" if token else "/api/action", {"workspaceId": workspace, "operation": operation, "input": data or {}}, expected, token)[1]

    def snapshot(self, workspace):
        return self.action(workspace, "snapshot")


def mcp_checks(app, token, workspace):
    env = dict(app.environment, DISPATCH_URL=app.url, DISPATCH_AGENT_TOKEN=token)
    with (app.directory / "mcp.log").open("w", encoding="utf-8") as log:
        process = subprocess.Popen(app.command + ["--mcp"], cwd=app.directory, env=env, stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=log, text=True, bufsize=1)
        messages = queue.Queue()

        def consume():
            for line in process.stdout:
                try:
                    messages.put(json.loads(line))
                except json.JSONDecodeError:
                    messages.put({"malformed": line})

        threading.Thread(target=consume, daemon=True).start()

        def send(payload):
            process.stdin.write(json.dumps(payload) + "\n")
            process.stdin.flush()

        def result(request_id):
            deadline = time.monotonic() + 15
            while time.monotonic() < deadline:
                try:
                    response = messages.get(timeout=max(0.1, deadline - time.monotonic()))
                except queue.Empty:
                    break
                require("malformed" not in response, "MCP stdout contains non-protocol output")
                if response.get("id") == request_id:
                    require("error" not in response, f"MCP protocol error: {response}")
                    return response["result"]
            raise AssertionError("MCP response timed out")

        try:
            send({"jsonrpc": "2.0", "id": 1, "method": "initialize", "params": {"protocolVersion": "2025-06-18", "capabilities": {}, "clientInfo": {"name": "dispatch-smoke", "version": "1.0"}}})
            require(result(1).get("protocolVersion"), "MCP must negotiate a protocol")
            send({"jsonrpc": "2.0", "method": "notifications/initialized"})
            send({"jsonrpc": "2.0", "id": 2, "method": "tools/list", "params": {}})
            names = {tool["name"] for tool in result(2)["tools"]}
            required = {"campaign_decisions", "select_creators", "preview_merge", "replace_campaign_contacts",
                        "propose_workspace", "create_product_draft", "upsert_contacts", "save_contact_routes", "list_dispatch_actions", "perform_dispatch_action", "get_brief", "get_creator_context",
                        "preview_audience", "get_product_context", "upsert_creator_evidence", "prepare_wave",
                        "preparation_status", "inventory_summary", "record_coverage", "get_performance",
                        "dispatch_review_inbox", "dispatch_prepare_reply"}
            require(required <= names, f"Missing MCP tools {required - names}")
            send({"jsonrpc": "2.0", "id": 3, "method": "tools/call", "params": {"name": "list_dispatch_actions", "arguments": {}}})
            response = result(3)
            require(not response.get("isError"), "MCP catalog failed")
            catalog = json.loads(next(c["text"] for c in response["content"] if c["type"] == "text"))
            require(catalog["workspace"]["id"] == workspace, "MCP did not use its scoped workspace")
            require(set(catalog["bridge"]["tools"]) == names == set(catalog["server"]["tools"]), "MCP tool drift")
            require(catalog["bridge"]["build"] == catalog["server"]["build"], "Mismatched bridge")
            send({"jsonrpc": "2.0", "id": 4, "method": "tools/call", "params": {"name": "perform_dispatch_action", "arguments": {"operation": "approve_draft", "inputJson": "{}"}}})
            require(result(4).get("isError") is True, "MCP must reject approval")
            for i, tool in enumerate(("get_brief", "dispatch_review_inbox", "get_performance"), start=5):
                send({"jsonrpc": "2.0", "id": i, "method": "tools/call", "params": {"name": tool, "arguments": {}}})
                output = result(i)
                require(not output.get("isError") and "OTHER_WORKSPACE_SECRET" not in json.dumps(output), tool)
                require(isinstance(json.loads(output["content"][0]["text"]), dict), tool)
        finally:
            process.terminate()
            try:
                process.wait(timeout=8)
            except subprocess.TimeoutExpired:
                process.kill()
                process.wait(timeout=5)


def run(app):
    app.start()
    status = app.request("GET", "/api/settings")[1]
    require(status["mail"]["mode"].startswith("Capture"), "Tests require capture transport")
    require(status["app"]["aiProvider"] == "Demo", "Tests require non-billable demo drafting")
    app.request("GET", "/api/settings", expected=403, headers={"Origin": "https://untrusted.example"})

    if os.environ.get("DISPATCH_EXPECT_UI") == "1":
        html = app.request("GET", "/")[1]
        require('<div id="root"' in html, "Embedded UI HTML missing")
        assets = re.findall(r'(?:src|href)="(/assets/[^\"]+)"', html)
        require(any(path.endswith(".js") for path in assets), "Embedded UI bundle missing")
        for asset in assets:
            require(app.request("GET", asset)[1], "Embedded asset is empty")

    workspace = app.request("POST", "/api/workspaces", {"name": "Launch campaign"})[1]["id"]
    other = app.request("POST", "/api/workspaces", {"name": "Private workspace"})[1]["id"]
    app.action(other, "upsert_contact", {"name": "Private person", "email": "private@example.invalid", "summary": "OTHER_WORKSPACE_SECRET"})
    app.action(workspace, "save_workspace", {"name": "Launch campaign", "instructions": "Offer a preview; do not promise payments."})
    contact = app.action(workspace, "upsert_contact", {"name": "Aya", "email": "aya@example.invalid", "language": "ja", "region": "Japan", "tags": ["creator"], "genres": ["roguelite"], "summary": "Publishes roguelite videos.", "relationshipNotes": "Prefers short emails.", "sources": ["https://example.invalid/contact"], "contactBasis": "Invited", "basisNote": "Published invitation to submit relevant games."})
    contact_id = contact["id"]
    campaign = app.action(workspace, "create_campaign", {"name": "Preview launch", "contactIds": [contact_id], "instructions": "Offer optional access.", "subjectTemplate": "Preview for {{name}}", "bodyTemplate": "Hi {{name}}, here is an optional preview for {{region}}."})
    preview = app.action(workspace, "campaign_preview", {"campaignId": campaign["id"]})
    require(len(preview) == 1 and preview[0]["eligible"], "Audience filters must match eligible contacts")
    prepared = app.action(workspace, "prepare_campaign", {"campaignId": campaign["id"], "version": campaign["version"]})
    app.action(workspace, "prepare_campaign", {"campaignId": campaign["id"], "version": prepared["version"]})
    state = app.snapshot(workspace)
    require(len(state["drafts"]) == 1 and state["deliveries"] == [], "Preparation must be idempotent and must not queue")
    draft = state["drafts"][0]
    require("Aya" in draft["body"] and "{{" not in draft["body"], "Template variables must expand")

    grant = app.request("POST", "/api/connections", {"workspaceId": workspace, "name": "Research operator", "canWrite": True})[1]
    token = grant["token"]
    catalog = app.request("GET", "/agent/catalog", token=token)[1]
    require(catalog["workspace"]["id"] == workspace, "Agent catalog scope mismatch")
    require("approve_draft" not in catalog["catalog"]["preparation"], "Agents cannot approve")
    app.action(workspace, "approve_draft", {"id": draft["id"], "version": draft["version"]}, expected=403, token=token)
    app.action(workspace, "queue_drafts", {"items": [{"id": draft["id"], "version": draft["version"]}]}, expected=403, token=token)
    app.action(workspace, "snapshot", expected=403, token=token)
    app.action(other, "list_contacts", expected=403, token=token)
    app.request("GET", "/agent/catalog", token=token, expected=403, headers={"Origin": app.url})
    injected = app.action(workspace, "upsert_contact", {"name": "Agent prospect", "email": "agent@example.invalid", "contactBasis": "Invited", "basisNote": "Agent cannot approve this."}, token=token)
    require(injected["contactBasis"] == "Unknown", "An agent must not self-authorize a recipient")
    before_count = len(app.snapshot(workspace)["contacts"])
    app.action(workspace, "upsert_contacts", {"items": [{"name": "Rolled back", "email": "rollback@example.invalid"}, {"name": "Bad", "email": "not-an-email"}]}, expected=400, token=token)
    require(len(app.snapshot(workspace)["contacts"]) == before_count, "A failed bulk import must roll back all items")
    app.action(workspace, "upsert_contact", {**contact, "version": 999}, expected=409)
    app.action(workspace, "save_draft", {"id": draft["id"], "version": draft["version"], "subject": "Hello", "body": "A message", "notBefore": "not-a-date"}, expected=400)
    require(app.snapshot(workspace)["drafts"][0]["body"] == draft["body"], "Invalid scheduling must not partially edit a draft")

    approved = app.action(workspace, "approve_draft", {"id": draft["id"], "version": draft["version"]})
    require(approved["state"] == "Approved" and not app.snapshot(workspace)["deliveries"], "Approval alone must not send")
    edited = app.action(workspace, "save_draft", {"id": draft["id"], "version": draft["version"], "subject": draft["subject"], "body": "Revised invitation for Aya."})
    require(edited["state"] == "Draft" and edited["approvedHash"] is None, "Editing must revoke approval")
    app.action(workspace, "queue_drafts", {"items": [{"id": edited["id"], "version": edited["version"]}]}, expected=409)
    approved = app.action(workspace, "approve_drafts", {"items": [{"id": edited["id"], "version": edited["version"]}]})[0]
    queued = app.action(workspace, "queue_drafts", {"items": [{"id": approved["id"], "version": approved["version"]}]})
    again = app.action(workspace, "queue_drafts", {"items": [{"id": approved["id"], "version": approved["version"]}]})
    require(queued[0]["id"] == again[0]["id"], "Release retries must not create duplicate sends")
    eventually(lambda: any(d["state"] == "Captured" for d in app.snapshot(workspace)["deliveries"]), "Released message was not captured")
    state = app.snapshot(workspace)
    outbound = next(m for m in state["messages"] if m["direction"] == "Outbound")
    files = list((app.data / "captured-mail").glob("*.eml"))
    require(len(files) == 1, "Exactly one capture must exist after idempotent release")
    message = email.message_from_bytes(files[0].read_bytes(), policy=email.policy.default)
    require(message["To"] == contact["email"] and "Revised invitation" in message.get_content(), "Capture must contain the approved recipient and body")
    late_contact = app.action(workspace, "upsert_contact", {"name": "Late member", "email": "late@example.invalid", "language": "ja", "tags": ["creator"], "genres": ["roguelite"], "contactBasis": "Invited", "basisNote": "Published submissions invitation."})
    require(app.action(workspace, "campaign_status", {"campaignId": campaign["id"]})["recipients"] == 1, "A prepared audience must not silently expand")

    scheduled_at = (dt.datetime.now(dt.timezone.utc) + dt.timedelta(minutes=20)).isoformat()
    followup = app.action(workspace, "save_draft", {"threadId": draft["threadId"], "subject": "Follow-up", "body": "Scheduled follow-up", "notBefore": scheduled_at})
    app.action(workspace, "approve_draft", {"id": followup["id"], "version": followup["version"]})
    app.action(workspace, "queue_drafts", {"items": [{"id": followup["id"], "version": followup["version"]}]})
    require(len(list((app.data / "captured-mail").glob("*.eml"))) == 1, "Scheduled messages must not send early")
    incoming = {"from": contact["email"], "subject": "Re: Preview", "body": "Thanks! What is the release date?", "messageId": "reply-one@example.invalid", "externalId": "reply-one", "inReplyTo": outbound["messageId"]}
    response = app.action(workspace, "simulate_inbound", incoming)
    require(response["threadId"] == draft["threadId"], "A referenced reply must route to the original thread")
    require(app.action(workspace, "simulate_inbound", incoming).get("duplicate"), "Inbound ingestion must deduplicate retries")
    state = app.snapshot(workspace)
    require(next(d for d in state["deliveries"] if d["draftId"] == followup["id"])["state"] == "Cancelled", "Incoming replies must cancel queued follow-ups")
    eventually(lambda: any(d["origin"] == "Demo template" for d in app.snapshot(workspace)["drafts"]), "Inbound message did not produce a reviewable demo reply")
    state = app.snapshot(workspace)
    demo = next(d for d in state["drafts"] if d["origin"] == "Demo template")
    require(demo["state"] == "Draft" and demo["approvedHash"] is None, "Automatically generated replies must remain unapproved")
    context = app.action(workspace, "get_context", {"threadId": draft["threadId"]}, token=token)
    require(context["contact"]["id"] == contact_id and "OTHER_WORKSPACE_SECRET" not in json.dumps(context), "Context must stay inside the selected relationship")
    branch = app.action(workspace, "save_draft", {"contactId": contact_id, "parentThreadId": draft["threadId"], "subject": "Separate topic", "body": "A new branch"})
    thread = next(t for t in app.snapshot(workspace)["threads"] if t["id"] == branch["threadId"])
    require(thread["parentThreadId"] == draft["threadId"] and thread["campaignId"] == campaign["id"], "Branches must retain relationship and campaign lineage")
    app.action(workspace, "save_draft", {"contactId": late_contact["id"], "parentThreadId": draft["threadId"], "subject": "Bad branch", "body": "Wrong contact"}, expected=400)
    app.action(workspace, "cancel_draft", {"id": branch["id"], "version": branch["version"]})
    app.action(workspace, "simulate_inbound", {"from": contact["email"], "subject": "Automatic reply", "body": "Out of office", "automatic": True, "inReplyTo": outbound["messageId"]})
    state = app.snapshot(workspace)
    require(next(d for d in state["drafts"] if d["id"] == branch["id"])["state"] == "Cancelled", "Inbound events must not resurrect cancelled drafts")
    require(not any(j["state"] == "Pending" for j in state["replyJobs"]), "Automatic replies must not start a reply loop")

    unknown = app.action(workspace, "simulate_inbound", {"from": "unknown@example.invalid", "subject": "Hello", "body": "Could we talk?", "automatic": True})
    require(unknown["quarantined"], "Unknown senders must be held for contact review")
    item = app.snapshot(workspace)["quarantine"][0]
    app.action(workspace, "upsert_contact", {"name": "New correspondent", "email": "unknown@example.invalid"})
    routed = app.action(workspace, "import_quarantined", {"id": item["id"], "version": item["version"]})
    require(not routed["quarantined"] and not app.snapshot(workspace)["quarantine"], "A verified sender must be routable from quarantine")
    cross = app.action(workspace, "simulate_inbound", {"from": late_contact["email"], "subject": "Wrong reference", "body": "Must remain separate", "inReplyTo": outbound["messageId"]})
    require(cross["quarantined"], "Inbound references must not cross contact boundaries")
    app.action(workspace, "simulate_inbound", {"from": contact["email"], "subject": "Remove me", "body": "Please unsubscribe me.", "inReplyTo": outbound["messageId"]})
    state = app.snapshot(workspace)
    require(next(c for c in state["contacts"] if c["id"] == contact_id)["suppressed"], "Explicit opt-outs must suppress future outreach")
    app.action(workspace, "retry_reply", {"threadId": draft["threadId"]}, expected=400)
    app.action(workspace, "approve_draft", {"id": demo["id"], "version": demo["version"]}, expected=400)
    require(len(list((app.data / "captured-mail").glob("*.eml"))) == 1, "Inbox processing must never release generated drafts")

    readonly = app.request("POST", "/api/connections", {"workspaceId": workspace, "name": "Read-only agent", "canWrite": False})[1]
    app.action(workspace, "upsert_contact", {"name": "Forbidden", "email": "forbidden@example.invalid"}, expected=403, token=readonly["token"])
    mcp_checks(app, token, workspace)
    app.request("DELETE", "/api/connections/" + readonly["id"], expected=204)
    app.request("GET", "/agent/catalog", token=readonly["token"], expected=401)

    # Preparing OAuth redirect and cancelling it is entirely local; no provider call is made.
    auth = app.request("POST", "/auth/start", {"switchAccount": False})[1]
    auth_url = urllib.parse.urlsplit(auth["url"])
    auth_query = urllib.parse.parse_qs(auth_url.query)
    require(auth_url.hostname == "auth.openai.com" and auth_query["code_challenge_method"] == ["S256"], "Sign-in must use the official authorization host and PKCE")
    app.request("POST", "/auth/disconnect")
    app.request("GET", "/auth/callback?" + urllib.parse.urlencode({"state": auth_query["state"][0], "code": "cancelled", "client_id": "cancelled"}), expected=401)

    # Persist a pending scheduled message and emulate a separate interrupted send/job.
    pending = app.action(workspace, "save_draft", {"contactId": late_contact["id"], "subject": "Persisted schedule", "body": "Pending after restart", "notBefore": scheduled_at})
    app.action(workspace, "approve_draft", {"id": pending["id"], "version": pending["version"]})
    app.action(workspace, "queue_drafts", {"items": [{"id": pending["id"], "version": pending["version"]}]})
    app.stop()
    with contextlib.closing(sqlite3.connect(app.data / "dispatch-v2.db")) as db, db:
        db.execute("PRAGMA foreign_keys=ON")
        db.row_factory = sqlite3.Row
        require("document" not in {row["name"] for row in db.execute("PRAGMA table_info(Workspaces)")},
                "V2 must use relational rows")

        def clone(table, lookup, **changes):
            original = db.execute(f"SELECT * FROM {table} WHERE WorkspaceId=? AND {lookup}=?",
                                  (workspace, pending["id"])).fetchone()
            values = {**dict(original), **changes}
            del values["RowId"]
            columns = ", ".join(f'"{name}"' for name in values)
            slots = ", ".join("?" for _ in values)
            db.execute(f"INSERT INTO {table} ({columns}) VALUES ({slots})", tuple(values.values()))

        clone("Drafts", "Id", Id="interrupted-draft", State="Sending")
        clone("Deliveries", "DraftId", Id="interrupted-delivery", DraftId="interrupted-draft", State="Sending")
        db.execute("""INSERT INTO ReplyJobs
                    (WorkspaceId,Id,Version,ThreadId,ContextVersion,State,Detail)
                    VALUES (?, 'interrupted-job', 1, ?, 1, 'Running', '')""",
                   (workspace, pending["threadId"]))
        require(not db.execute("PRAGMA foreign_key_check").fetchall(), "Invalid workspace relationships")
    app.start()
    state = app.snapshot(workspace)
    require(next(c for c in state["contacts"] if c["id"] == contact_id)["suppressed"], "Contact policy must survive restart")
    require(next(d for d in state["deliveries"] if d["draftId"] == pending["id"])["state"] == "Queued", "Pending schedules must survive restart")
    require(next(d for d in state["deliveries"] if d["id"] == "interrupted-delivery")["state"] == "Unknown", "Interrupted delivery must require inspection, never automatic resend")
    require(next(j for j in state["replyJobs"] if j["id"] == "interrupted-job")["state"] == "Failed", "Interrupted AI work must not replay billable calls")
    app.request("GET", "/agent/catalog", token=token)
    app.action(workspace, "cancel_draft", {"id": pending["id"], "version": pending["version"]})
    require(len(list((app.data / "captured-mail").glob("*.eml"))) == 1, "Restart must not duplicate submission")

    # Routine contact organization must preserve approval and a clock-based schedule.
    due = dt.datetime.now(dt.timezone.utc) + dt.timedelta(seconds=4)
    timed = app.action(workspace, "save_draft", {"contactId": late_contact["id"], "subject": "Timed dispatch", "body": "Approved scheduled message", "notBefore": due.isoformat()})
    app.action(workspace, "approve_draft", {"id": timed["id"], "version": timed["version"]})
    app.action(workspace, "upsert_contact", {**late_contact, "relationshipNotes": "Updated before the scheduled dispatch."})
    invalidated = next(d for d in app.snapshot(workspace)["drafts"] if d["id"] == timed["id"])
    require(invalidated["state"] == "Approved" and invalidated["approvedHash"], "Routine relationship notes must preserve message approval")
    app.action(workspace, "approve_draft", {"id": timed["id"], "version": timed["version"]})
    app.action(workspace, "queue_drafts", {"items": [{"id": timed["id"], "version": timed["version"]}]})
    delivered = eventually(lambda: next((d for d in app.snapshot(workspace)["deliveries"] if d["draftId"] == timed["id"] and d["state"] == "Captured"), None), "Scheduled message was not delivered when due")
    require(dt.datetime.fromisoformat(delivered["completedAt"].replace("Z", "+00:00")) >= due, "A schedule must not execute before its approved timestamp")
    require(len(list((app.data / "captured-mail").glob("*.eml"))) == 2, "Scheduled release must capture exactly once")
    print("PASS: real HTTP workflow, approval/release boundary, inbox/replies, scoped MCP, scheduling, SQLite rollback and restart recovery")


def connection_settings(app):
    def read():
        return app.request("GET", "/api/settings")[1]

    initial = read()
    mailbox = dict(initial["mailbox"], smtpHost="smtp.example.invalid", imapHost="imap.example.invalid",
                   username="studio", password="synthetic-pass-982", **{"from": "press@example.invalid"})
    data = {"mail": mailbox, "revision": initial["revision"], "aiProvider": "Demo", "apiKey": "synthetic-key-521"}
    app.request("PUT", "/api/settings", {**data, "mail": {**mailbox, "smtpPort": 70000}}, expected=400)
    app.request("PUT", "/api/settings", {**data, "mail": {**mailbox, "liveSending": True}}, expected=400)
    require(read()["revision"] == initial["revision"], "Failed save changed configuration")
    response = app.request("PUT", "/api/settings", data)[1]
    app.request("PUT", "/api/settings", data, expected=409)
    current = read()
    require(current["mail"]["from"] == mailbox["from"] and current["mail"]["mode"].startswith("Capture"),
            "Settings did not update without restarting")
    require(current["passwordConfigured"] and current["apiKeyConfigured"], "Secrets not saved")
    app.request("POST", "/api/mail/test", {**current["mailbox"], "smtpHost": "other.example.invalid"}, expected=400)
    app.request("PUT", "/api/settings", {"revision": current["revision"],
                                        "mail": {**current["mailbox"], "displayName": "Studio"} })
    app.stop()
    for secret in (mailbox["password"], data["apiKey"]):
        require(secret not in json.dumps([response, current]), "Secret in owner API response")
        for path in [app.log_path, *app.data.glob("dispatch-v2.db*")]:
            require(secret.encode() not in path.read_bytes(), "Plaintext credential persisted")
    app.start()
    current = read()
    require(current["mailbox"]["displayName"] == "Studio" and current["passwordConfigured"] and
            current["apiKeyConfigured"], "Restart or partial edit lost saved settings")
    app.request("PUT", "/api/settings", {"revision": current["revision"], "clearApiKey": True,
                                        "mail": {**current["mailbox"], "clearPassword": True}})
    require(not read()["passwordConfigured"] and not read()["apiKeyConfigured"], "Secrets not cleared")


def main():
    with tempfile.TemporaryDirectory(prefix="dispatch-smoke-") as directory:
        app = App(directory)
        try:
            run(app)
            connection_settings(app)
        except Exception:
            if app.log_path.exists():
                print("Server diagnostics:\n" + app.log_path.read_text()[-14000:])
            raise
        finally:
            app.stop()


if __name__ == "__main__":
    main()
