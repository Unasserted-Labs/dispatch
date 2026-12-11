#!/usr/bin/env python3
"""Campaign/review/migration acceptance against the real server. No provider calls or mail delivery.

Uses the same DISPATCH_TEST_DLL / DISPATCH_EXECUTABLE overrides as smoke.py.
The 35-contact migration fixture is synthetic; it is not the user's unavailable local database.
"""
from __future__ import annotations

import contextlib
import datetime as dt
import hashlib
import json
import os
from pathlib import Path
import queue
import sqlite3
import subprocess
import tempfile
import threading

from smoke import App, require


def current(app, workspace, collection, item_id):
    return next(item for item in app.snapshot(workspace)[collection] if item["id"] == item_id)


def mcp_features(app, grant, workspace, campaign):
    configuration = grant.get("configuration")
    require(configuration and "dispatch" in configuration.get("mcpServers", {}), "A local installation must generate a usable MCP configuration")
    server = configuration["mcpServers"]["dispatch"]
    require(Path(server["command"]).is_absolute() and Path(server["command"]).is_file() and "--mcp" in server["args"], "MCP configuration must use the actual absolute launch command")
    require(server["env"]["DISPATCH_URL"] == app.url and server["env"]["DISPATCH_AGENT_TOKEN"] == grant["token"], "MCP configuration must use this server's actual custom port and new scoped token")
    for argument in server["args"]:
        if argument.endswith(".dll"):
            require(Path(argument).is_absolute() and Path(argument).is_file(), "A framework-dependent MCP launch must include the actual entry DLL")
    env = dict(app.environment, **server["env"])
    with (app.directory / "feature-mcp.log").open("w", encoding="utf-8") as log:
        process = subprocess.Popen([server["command"], *server["args"]], cwd=app.directory, env=env,
                                   stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=log,
                                   text=True, encoding="utf-8", bufsize=1)
        messages = queue.Queue()

        def consume():
            for line in process.stdout:
                messages.put(json.loads(line))

        reader = threading.Thread(target=consume, daemon=True)
        reader.start()

        def send(request_id, method, params):
            process.stdin.write(json.dumps({"jsonrpc": "2.0", "id": request_id, "method": method, "params": params}) + "\n")
            process.stdin.flush()
            response = messages.get(timeout=15)
            require(response.get("id") == request_id and "error" not in response, f"MCP request failed: {response}")
            return response["result"]

        try:
            send(1, "initialize", {"protocolVersion": "2025-06-18", "capabilities": {}, "clientInfo": {"name": "campaign-review-smoke", "version": "1"}})
            process.stdin.write('{"jsonrpc":"2.0","method":"notifications/initialized"}\n')
            process.stdin.flush()
            names = {tool["name"] for tool in send(2, "tools/list", {})["tools"]}
            expected = {"search_contacts", "propose_contact_review", "add_campaign_contacts", "remove_campaign_contacts", "upsert_campaign_drafts", "get_campaign_status", "get_contact_context"}
            require(expected <= names, "The high-level MCP workflow tools must be discoverable")
            require(not {"review_contact", "approve_draft", "queue_drafts"} & names, "Owner authorization must not become an MCP tool")
            result = send(3, "tools/call", {"name": "search_contacts", "arguments": {"query": "Alice", "limit": 10}})
            require(not result.get("isError"), "High-level contact search failed")
            data = json.loads(next(c["text"] for c in result["content"] if c["type"] == "text"))
            require(data["total"] == 1, "MCP search must stay scoped and return the intended contact")
            result = send(4, "tools/call", {"name": "get_campaign_status", "arguments": {"campaignId": campaign}})
            data = json.loads(next(c["text"] for c in result["content"] if c["type"] == "text"))
            require(data["id"] == campaign and "nextSteps" in data and "blockers" in data, "MCP status needs actionable blockers")
        finally:
            if process.poll() is None:
                process.terminate()
            try:
                process.wait(timeout=8)
            except subprocess.TimeoutExpired:
                process.kill()
                process.wait(timeout=5)
            process.stdin.close()
            reader.join(timeout=2)
            process.stdout.close()


def feature_checks(app):
    app.start()
    w = app.request("POST", "/api/workspaces", {"name": "Campaign review"})[1]["id"]
    other = app.request("POST", "/api/workspaces", {"name": "Other workspace"})[1]["id"]
    app.action(other, "upsert_contact", {"name": "Alice private", "email": "other@example.invalid"})
    # An unconfigured billable provider must not be touched by research, review or deterministic preparation.
    app.request("PUT", "/api/settings", {"aiProvider": "OpenAI", "model": "", "mailboxWorkspace": ""})
    grant = app.request("POST", "/api/connections", {"workspaceId": w, "name": "Research", "canWrite": True})[1]
    token = grant["token"]
    alice = app.action(w, "upsert_contact", {"name": "Alice", "email": "alice@example.invalid", "tags": ["creator"], "relationshipNotes": "Original English notes: keep this exact text."}, token=token)
    bob = app.action(w, "upsert_contact", {"name": "Bob", "email": "bob@example.invalid", "tags": ["creator"]}, token=token)
    carol = app.action(w, "upsert_contact", {"name": "Carol", "email": "carol@example.invalid", "tags": ["press"]}, token=token)
    evidence = [{"url": "https://example.invalid/contact", "note": "Published professional address; this does not establish opt-in."}]
    proposal = app.action(w, "propose_contact_review", {"contactId": alice["id"], "version": alice["version"], "addressStatus": "Verified", "submissionPreference": "Unknown", "evidence": evidence, "summary": "Address verification only."}, token=token)
    unchanged = current(app, w, "contacts", alice["id"])
    require(unchanged["addressStatus"] == "Unverified" and unchanged["outreachAuthorization"] == "Unreviewed" and unchanged["reviewEvidence"] == [], "An agent proposal cannot overwrite owner facts or authorize outreach")
    app.action(w, "review_contact", {"id": alice["id"], "version": alice["version"], "outreachAuthorization": "Approved"}, expected=403, token=token)
    app.action(w, "propose_contact_review", {"contactId": alice["id"], "version": alice["version"], "outreachAuthorization": "Approved", "summary": "Forbidden"}, expected=403, token=token)
    alice = app.action(w, "upsert_contact", {"id": alice["id"], "version": alice["version"], "email": alice["email"], "tags": ["creator", "priority"], "outreachAuthorization": "Approved", "addressStatus": "Verified", "reviewEvidence": evidence}, token=token)
    require(alice["outreachAuthorization"] == "Unreviewed" and alice["reviewEvidence"] == [], "Imported policy-shaped fields must be ignored")
    app.action(w, "review_contact", {"id": alice["id"], "version": alice["version"], "proposalId": proposal["id"], "outreachAuthorization": "Approved", "reviewNote": "A newer profile exists."}, expected=409)
    proposal = app.action(w, "propose_contact_review", {"contactId": alice["id"], "version": alice["version"], "addressStatus": "Verified", "submissionPreference": "Unknown", "evidence": evidence, "summary": "Current address evidence."}, token=token)
    alice = app.action(w, "review_contact", {"id": alice["id"], "version": alice["version"], "proposalId": proposal["id"], "addressStatus": "Verified", "submissionPreference": "Unknown", "outreachAuthorization": "Approved", "reviewEvidence": evidence, "reviewNote": "Owner authorizes a relevant professional invitation; no opt-in is inferred."})
    require(alice["contactBasis"] == "Unknown" and alice["outreachAuthorization"] == "Approved", "Owner authorization must remain distinct from a factual opt-in claim")
    campaign = app.action(w, "create_campaign", {"name": "Editable candidates", "contactIds": [alice["id"], bob["id"]]}, token=token)
    campaign = app.action(w, "prepare_campaign", {"campaignId": campaign["id"], "version": campaign["version"]}, token=token)
    state = app.snapshot(w)
    require(len(state["drafts"]) == 2 and state["deliveries"] == [], "Unreviewed contacts and missing templates must not block preparation or create a send")
    require(current(app, w, "contacts", alice["id"])["relationshipNotes"] == "Original English notes: keep this exact text.", "Review must preserve original notes")
    status = app.action(w, "get_campaign_status", {"campaignId": campaign["id"]}, token=token)
    require(any(b["code"] == "owner_review_required" for b in status["blockers"]) and any(b["code"] == "incomplete_draft" for b in status["blockers"]), "Status must expose review and content blockers independently")
    draft = next(d for d in state["drafts"] if d["contactId"] == alice["id"])
    draft = app.action(w, "save_draft", {"id": draft["id"], "version": draft["version"], "subject": "A specific invitation", "body": "Alice, this personalized pitch must remain exact."})
    draft = app.action(w, "approve_draft", {"id": draft["id"], "version": draft["version"]})
    approved_hash = draft["approvedHash"]
    alice = app.action(w, "upsert_contact", {"id": alice["id"], "version": alice["version"], "email": alice["email"], "tags": ["creator", "priority", "selected"], "region": "Japan", "language": "ja", "summary": "Updated research summary.", "relationshipNotes": "Original English notes: keep this exact text.", "sources": ["https://example.invalid/source"]}, token=token)
    require(current(app, w, "drafts", draft["id"])["approvedHash"] == approved_hash, "Nonmaterial organization/research updates must preserve approval")
    same = app.action(w, "save_draft", {"id": draft["id"], "version": draft["version"], "subject": draft["subject"], "body": draft["body"]})
    require(same["version"] == draft["version"] and same["approvedHash"] == approved_hash, "An identical save must not revoke approval or manufacture a new version")
    standalone = app.action(w, "save_draft", {"contactId": carol["id"], "subject": "Carol only", "body": "Existing personalized text for Carol."}, token=token)
    attached = app.action(w, "upsert_campaign_drafts", {"campaignId": campaign["id"], "version": campaign["version"], "items": [{"id": standalone["id"], "version": standalone["version"], "contactId": carol["id"]}]}, token=token)
    campaign = attached["campaign"]
    require(attached["drafts"][0]["body"] == standalone["body"] and attached["drafts"][0]["version"] == standalone["version"], "Attachment must preserve personalized content and draft version")
    repeated = app.action(w, "upsert_campaign_drafts", {"campaignId": campaign["id"], "version": campaign["version"], "items": [{"id": standalone["id"], "version": standalone["version"], "contactId": carol["id"]}]}, token=token)
    require(repeated["campaign"]["version"] == campaign["version"] and len(app.snapshot(w)["drafts"]) == 3, "Attachment retry must be idempotent")
    campaign = app.action(w, "prepare_campaign", {"campaignId": campaign["id"], "version": campaign["version"]}, token=token)
    require(current(app, w, "drafts", standalone["id"])["body"] == standalone["body"] and len(app.snapshot(w)["drafts"]) == 3, "Repeated preparation must never replace personalized drafts")
    campaign = app.action(w, "remove_campaign_contacts", {"campaignId": campaign["id"], "version": campaign["version"], "contactIds": [carol["id"]]}, token=token)
    require(current(app, w, "drafts", standalone["id"])["campaignId"] is None, "Removing a member must preserve and detach its draft")
    before = app.snapshot(w)
    app.action(w, "upsert_campaign_drafts", {"campaignId": campaign["id"], "version": campaign["version"], "items": [{"id": standalone["id"], "version": standalone["version"], "contactId": carol["id"]}, {"id": draft["id"], "version": draft["version"], "contactId": bob["id"]}]}, expected=409, token=token)
    after = app.snapshot(w)
    require(before["drafts"] == after["drafts"] and before["campaigns"] == after["campaigns"], "A mismatched bulk attachment must roll back every change")
    folder = app.action(w, "save_folder", {"name": "Release plans"})
    child = app.action(w, "save_folder", {"name": "Press", "parentId": folder["id"]})
    app.action(w, "save_folder", {"id": folder["id"], "version": folder["version"], "parentId": child["id"]}, expected=400)
    campaign = app.action(w, "move_campaign", {"campaignId": campaign["id"], "version": campaign["version"], "folderId": folder["id"]})
    app.action(w, "delete_folder", {"id": folder["id"], "version": folder["version"]})
    campaign = current(app, w, "campaigns", campaign["id"])
    require(campaign["folderId"] is None and current(app, w, "folders", child["id"])["parentId"] is None, "Deleting a folder must move all contents to its parent")
    require(current(app, w, "drafts", draft["id"])["approvedHash"] == approved_hash, "Membership and folders cannot change draft approval")
    saved = app.action(w, "save_filter", {"name": "Selected creators", "tagsAll": ["creator"], "tagsAny": ["selected", "press"], "tagsNone": ["archived"], "regions": ["Japan"], "outreachAuthorizations": ["Approved"]}, token=token)
    results = app.action(w, "search_contacts", {"filterId": saved["id"], "limit": 1}, token=token)
    require(results["total"] == 1 and results["items"][0]["id"] == alice["id"], "Composite saved filters must combine criteria accurately")
    app.action(other, "search_contacts", {"query": "Alice"}, expected=403, token=token)
    context = app.action(w, "get_contact_context", {"contactId": alice["id"]}, token=token)
    require(context["contact"]["id"] == alice["id"] and "other@example.invalid" not in json.dumps(context) and context["reviewHistory"], "Contact context must stay scoped and retain owner decision evidence")
    # Owner bulk review is atomic; factual restrictions cannot be bypassed by authorization.
    app.action(w, "review_contacts", {"items": [{"id": bob["id"], "version": bob["version"], "outreachAuthorization": "Approved", "reviewNote": "Owner's decision."}, {"id": carol["id"], "version": carol["version"], "submissionPreference": "NoPitches", "outreachAuthorization": "Approved", "reviewNote": "Invalid combination."}]}, expected=400)
    require(current(app, w, "contacts", bob["id"])["outreachAuthorization"] == "Unreviewed", "Failed bulk review must not partially authorize contacts")
    app.action(w, "review_contact", {"id": bob["id"], "version": bob["version"], "submissionPreference": "OptInOnly", "outreachAuthorization": "Approved", "reviewNote": "No opt-in assertion."}, expected=400)
    reviewed = app.action(w, "review_contacts", {"items": [{"id": bob["id"], "version": bob["version"], "outreachAuthorization": "Approved", "reviewNote": "Owner authorizes a relevant invitation."}, {"id": carol["id"], "version": carol["version"], "submissionPreference": "NoPitches", "outreachAuthorization": "Declined", "reviewNote": "Published no-pitches policy.", "reviewEvidence": evidence}]})
    require(reviewed[0]["addressStatus"] == "Unverified" and reviewed[0]["outreachAuthorization"] == "Approved", "Owner authorization must not fabricate address verification")
    # Removing evidence is material, unlike editing relationship notes or taxonomy.
    alice = app.action(w, "review_contact", {"id": alice["id"], "version": alice["version"], "reviewEvidence": []})
    require(current(app, w, "drafts", draft["id"])["approvedHash"] is None, "Withdrawal of owner evidence must invalidate approval")
    draft = app.action(w, "approve_draft", {"id": draft["id"], "version": draft["version"]})
    alice = app.action(w, "review_contact", {"id": alice["id"], "version": alice["version"], "suppressed": True, "suppressionReason": "Owner pause."})
    require(alice["outreachAuthorization"] == "Approved" and current(app, w, "drafts", draft["id"])["approvedHash"] is None, "Suppression must be separate from owner authorization and revoke unsent approval")
    malicious = app.action(w, "upsert_contact", {"id": alice["id"], "version": alice["version"], "email": alice["email"], "suppressed": False, "reviewNote": "Erase owner evidence", "submissionRestrictions": "Erase restrictions"}, token=token)
    require(malicious["suppressed"] and malicious["reviewNote"] == alice["reviewNote"], "Agents cannot clear suppression or overwrite owner review through imports")
    alice = app.action(w, "review_contact", {"id": alice["id"], "version": malicious["version"], "suppressed": False})
    due = (dt.datetime.now(dt.timezone.utc) + dt.timedelta(minutes=20)).isoformat()
    draft = app.action(w, "save_draft", {"id": draft["id"], "version": draft["version"], "notBefore": due})
    draft = app.action(w, "approve_draft", {"id": draft["id"], "version": draft["version"]})
    app.action(w, "queue_drafts", {"items": [{"id": draft["id"], "version": draft["version"]}]})
    alice = app.action(w, "upsert_contact", {"id": alice["id"], "version": alice["version"], "email": alice["email"], "relationshipNotes": "An organizational note after release."}, token=token)
    require(current(app, w, "drafts", draft["id"])["state"] == "Queued", "A note edit must not cancel an explicitly scheduled release")
    campaign = current(app, w, "campaigns", campaign["id"])
    app.action(w, "add_campaign_contacts", {"campaignId": campaign["id"], "version": campaign["version"], "contactIds": [carol["id"]]}, expected=409, token=token)
    app.action(w, "remove_campaign_contacts", {"campaignId": campaign["id"], "version": campaign["version"], "contactIds": [alice["id"]]}, expected=409, token=token)
    campaign = app.action(w, "move_campaign", {"campaignId": campaign["id"], "version": campaign["version"], "folderId": child["id"]})
    alice = app.action(w, "upsert_contact", {"id": alice["id"], "version": alice["version"], "email": alice["email"], "name": "Alice New Recipient"})
    require(current(app, w, "drafts", draft["id"])["approvedHash"] is None and all(d["state"] != "Queued" for d in app.snapshot(w)["deliveries"]), "A recipient identity change must revoke approval and cancel its queued delivery")
    require(app.snapshot(w)["replyJobs"] == [] and not list((app.data / "captured-mail").glob("*.eml")), "Preparation and review must not invoke a provider or send mail")
    mcp_features(app, grant, w, campaign["id"])
    bob_draft = next(d for d in app.snapshot(w)["drafts"] if d["contactId"] == bob["id"])
    bob_draft = app.action(w, "save_draft", {"id": bob_draft["id"], "version": bob_draft["version"], "subject": "Transport identity review", "body": "Approved only for the current sender settings."})
    bob_draft = app.action(w, "approve_draft", {"id": bob_draft["id"], "version": bob_draft["version"]})
    app.stop()
    # Capture mode remains enforced; a transport identity change still needs fresh human approval.
    app.environment["Mail__SmtpPort"] = "2525"
    app.start()
    require(current(app, w, "campaigns", campaign["id"])["folderId"] == child["id"] and len(app.snapshot(w)["savedFilters"]) == 1, "Campaign organization and saved filters must survive restart")
    status = app.action(w, "get_campaign_status", {"campaignId": campaign["id"]})
    require("stale_approval" in next(member for member in status["members"] if member["contactId"] == bob["id"])["blockers"] and status["transport"]["mode"] == "Capture", "Status must report an approval tied to different sender settings as stale")
    app.action(w, "queue_drafts", {"items": [{"id": bob_draft["id"], "version": bob_draft["version"]}]}, expected=409)
    refreshed = app.action(w, "approve_draft", {"id": bob_draft["id"], "version": bob_draft["version"]})
    require(refreshed["approvedHash"] != bob_draft["approvedHash"], "Owner reapproval must bind to the current transport identity")
    print("PASS: explicit campaigns, evidence review, material approval changes, protected release, folders, composite filters and high-level MCP")


def legacy_hash(draft, contact, thread):
    identity = hashlib.sha256(b"capture|capture@dispatch.local||465|").hexdigest().upper()
    payload = {"Id": draft["id"], "Version": draft["version"], "To": draft["to"], "Subject": draft["subject"], "Body": draft["body"],
               "NotBefore": draft.get("notBefore"), "ContextVersion": draft["contextVersion"], "contactVersion": contact["version"], "threadVersion": thread["version"], "transportIdentity": identity}
    return hashlib.sha256(json.dumps(payload, ensure_ascii=True, separators=(",", ":")).encode()).hexdigest().upper()


def legacy_fixture(app):
    app.data.mkdir(parents=True)
    workspace = {"schemaVersion": 1, "id": "legacy-35", "name": "Synthetic legacy campaign work", "revision": 7, "instructions": "Preserve original research.",
                 "contacts": [], "groups": [], "campaigns": [], "threads": [], "messages": [], "drafts": [], "deliveries": [], "quarantine": [], "replyJobs": [],
                 "audit": [{"at": "2025-01-01T00:00:00+00:00", "actor": "owner", "action": "legacy_event", "entityId": "legacy-35"}], "unknownLegacyField": {"keep": "This extension must survive."}}
    notes = {}
    for i in range(35):
        contact = {"id": f"contact-{i}", "version": 3, "name": f"Creator {i:02}", "email": f"legacy{i:02}@example.invalid", "language": "ja", "region": "Japan", "tags": ["creator"], "genres": ["roguelite"],
                   "summary": f"Original research {i}.", "relationshipNotes": f"Original English note {i}\nKeep punctuation, phrasing, and line breaks exactly." if i < 26 else "",
                   "sources": ["https://example.invalid/source"], "contactBasis": "Invited", "basisNote": "Previously reviewed business invitation.", "suppressed": False}
        notes[contact["id"]] = contact["relationshipNotes"]
        thread = {"id": f"thread-{i}", "version": 2, "contactId": contact["id"], "campaignId": None, "subject": f"Personal subject {i}", "updatedAt": "2025-01-01T00:00:00+00:00"}
        draft = {"id": f"draft-{i}", "version": 4, "threadId": thread["id"], "contactId": contact["id"], "campaignId": None, "to": contact["email"], "subject": f"Personal subject {i}",
                 "body": f"Unique personalized pitch {i}. Do not replace this text.", "origin": "Imported personalized draft", "state": "Draft", "contextVersion": 2,
                 "approvedHash": None, "approvedBy": None, "approvedAt": None, "notBefore": None}
        if i in (0, 1, 2):
            draft.update(state="Queued" if i == 1 else "Approved", approvedBy="owner", approvedAt="2025-01-01T00:00:00+00:00")
            if i == 1:
                draft["notBefore"] = (dt.datetime.now(dt.timezone.utc).replace(microsecond=0) + dt.timedelta(minutes=20)).isoformat()
            draft["approvedHash"] = legacy_hash(draft, contact, thread) if i != 2 else "UNVERIFIABLE_HASH"
        if i == 1:
            workspace["deliveries"].append({"id": "legacy-queued", "version": 1, "draftId": draft["id"], "draftVersion": draft["version"], "approvedHash": draft["approvedHash"], "state": "Queued", "dueAt": draft["notBefore"], "detail": "Original scheduled queue item."})
        workspace["contacts"].append(contact)
        workspace["threads"].append(thread)
        workspace["drafts"].append(draft)
    workspace["groups"].append({"id": "old-group", "version": 2, "name": "Legacy creators", "region": "Japan", "language": "ja", "tags": ["creator"], "genres": ["roguelite"], "contactIds": [c["id"] for c in workspace["contacts"]]})
    workspace["campaigns"].append({"id": "old-released", "version": 5, "name": "Old protected snapshot", "instructions": "", "groupId": "old-group", "subjectTemplate": "Old", "bodyTemplate": "Old", "audience": ["contact-34"], "state": "Released"})
    workspace["threads"].append({"id": "historical-thread", "version": 2, "contactId": "contact-0", "subject": "Historical correspondence", "updatedAt": "2024-01-01T00:00:00+00:00"})
    workspace["messages"].append({"id": "historical-message", "version": 1, "threadId": "historical-thread", "direction": "Inbound", "subject": "Historical correspondence", "body": "Original correspondence stays unchanged.", "from": "legacy00@example.invalid", "to": "capture@dispatch.local", "messageId": "original@example.invalid", "at": "2024-01-01T00:00:00+00:00", "automatic": True, "simulated": True})
    raw = json.dumps(workspace, ensure_ascii=False)
    with contextlib.closing(sqlite3.connect(app.data / "dispatch.db")) as db, db:
        db.execute("CREATE TABLE workspaces(id TEXT PRIMARY KEY,name TEXT NOT NULL,revision INTEGER NOT NULL,document TEXT NOT NULL)")
        db.execute("INSERT INTO workspaces VALUES(?,?,?,?)", (workspace["id"], workspace["name"], workspace["revision"], raw))
    return workspace, notes, raw


def migration_checks(app):
    original, notes, raw = legacy_fixture(app)
    app.start()
    w = original["id"]
    state = app.snapshot(w)
    require(state["schemaVersion"] == 2 and len(state["contacts"]) == 35 and len(state["drafts"]) == 35, "Migration must preserve all 35 contacts and personalized drafts")
    require(sum(bool(c["relationshipNotes"]) for c in state["contacts"]) == 26 and all(c["relationshipNotes"] == notes[c["id"]] for c in state["contacts"]), "All 26 original English notes must survive byte-for-byte")
    require(all(d["body"] == original["drafts"][i]["body"] and d["campaignId"] is None for i, d in enumerate(state["drafts"])), "Migration must not overwrite draft text or guess campaign associations")
    require(state["unknownLegacyField"] == original["unknownLegacyField"] and state["messages"][0]["body"] == original["messages"][0]["body"] and state["audit"][0] == original["audit"][0], "Migration must preserve extensions and communication/audit history")
    require(all(c["outreachAuthorization"] == "Approved" and c["addressStatus"] == "Unverified" for c in state["contacts"]), "Migration may preserve an owner decision but must not fabricate verification")
    first = current(app, w, "drafts", "draft-0")
    queued = current(app, w, "drafts", "draft-1")
    require(first["state"] == "Approved" and first["approvalHashVersion"] == 2 and first["approvedHash"] != original["drafts"][0]["approvedHash"], "Verified legacy approval must translate to the new material hash without revocation")
    require(queued["state"] == "Queued" and state["deliveries"][0]["state"] == "Queued" and queued["approvedHash"] == state["deliveries"][0]["approvedHash"], "Verified queued legacy release must survive migration")
    require(current(app, w, "drafts", "draft-2")["state"] == "Draft", "An invalid legacy hash must not acquire new approval")
    require(len(state["groups"]) == 1 and len(state["savedFilters"]) == 1, "Legacy groups must be retained and made available as saved filters")
    result = app.action(w, "search_contacts", {"filterId": state["savedFilters"][0]["id"], "limit": 200})
    require(result["total"] == 35, "The migrated composite filter must preserve its original group semantics")
    status = app.action(w, "get_campaign_status", {"campaignId": "old-released"})
    require(not status["canEditMembership"], "An old released campaign without releasedAt must remain protected")
    app.action(w, "add_campaign_contacts", {"campaignId": "old-released", "version": 5, "contactIds": ["contact-0"]}, expected=409)
    removable = app.action(w, "create_campaign", {"name": "Explicitly emptied group selection", "groupId": "old-group"})
    removable = app.action(w, "remove_campaign_contacts", {"campaignId": removable["id"], "version": removable["version"], "contactIds": removable["contactIds"]})
    removable = app.action(w, "prepare_campaign", {"campaignId": removable["id"], "version": removable["version"]})
    require(removable["contactIds"] == [] and len(app.snapshot(w)["drafts"]) == 35, "An explicit membership removal must not be silently repopulated from an old group")
    with contextlib.closing(sqlite3.connect(app.data / "dispatch.db")) as db:
        backup = db.execute("SELECT original_document FROM workspace_migrations WHERE workspace_id=? AND from_schema=1", (w,)).fetchone()
    require(backup and backup[0] == raw, "Migration must keep an exact durable copy of the pre-migration document")
    contact = current(app, w, "contacts", "contact-0")
    contact = app.action(w, "upsert_contact", {"id": contact["id"], "version": contact["version"], "email": contact["email"], "tags": ["creator", "selected"]})
    require(current(app, w, "drafts", first["id"])["approvedHash"] == first["approvedHash"], "The first innocent post-migration edit must preserve valid approval")
    # Explicitly cancel the old schedule before repairing associations. No queued item is moved behind the owner's back.
    app.action(w, "cancel_draft", {"id": queued["id"], "version": queued["version"]})
    campaign = app.action(w, "create_campaign", {"name": "Explicit 35-draft repair"})
    selections = [{"id": d["id"], "version": d["version"], "contactId": d["contactId"]} for d in app.snapshot(w)["drafts"]]
    repaired = app.action(w, "upsert_campaign_drafts", {"campaignId": campaign["id"], "version": campaign["version"], "items": selections})
    campaign = repaired["campaign"]
    require(len(campaign["contactIds"]) == 35 and len(repaired["drafts"]) == 35, "All 35 exact draft/contact selections must attach in one atomic repair")
    campaign = app.action(w, "prepare_campaign", {"campaignId": campaign["id"], "version": campaign["version"]})
    repaired_state = app.snapshot(w)
    require(len(repaired_state["drafts"]) == 35 and all(d["body"] == original["drafts"][i]["body"] for i, d in enumerate(repaired_state["drafts"])), "Preparation after repair must preserve all existing personalized content")
    require(all(c["relationshipNotes"] == notes[c["id"]] for c in repaired_state["contacts"]), "Repair must not rewrite English notes")
    require(current(app, w, "drafts", first["id"])["approvedHash"] == first["approvedHash"], "Explicit campaign association alone cannot revoke a valid existing approval")
    app.stop()
    app.start()
    require(len(app.snapshot(w)["drafts"]) == 35 and len(app.snapshot(w)["migrationNotices"]) == len(state["migrationNotices"]), "Migration and repair must be durable and idempotent across restarts")
    with contextlib.closing(sqlite3.connect(app.data / "dispatch.db")) as db:
        require(db.execute("SELECT count(*) FROM workspace_migrations WHERE workspace_id=?", (w,)).fetchone()[0] == 1, "Migration backup must not be overwritten on restart")
    app.stop()
    # An unsupported future schema must fail closed without rewriting its document.
    with contextlib.closing(sqlite3.connect(app.data / "dispatch.db")) as db, db:
        future = json.loads(db.execute("SELECT document FROM workspaces WHERE id=?", (w,)).fetchone()[0])
        future["schemaVersion"] = 999
        future_raw = json.dumps(future)
        db.execute("UPDATE workspaces SET document=? WHERE id=?", (future_raw, w))
    failed = False
    try:
        app.start()
        app.process.wait(timeout=10)
        failed = True
    except (AssertionError, OSError):
        failed = True
    finally:
        app.stop()
    require(failed, "A future schema must fail safely rather than downgrade its data")
    with contextlib.closing(sqlite3.connect(app.data / "dispatch.db")) as db:
        require(db.execute("SELECT document FROM workspaces WHERE id=?", (w,)).fetchone()[0] == future_raw, "Future-schema rejection must leave original data untouched")
    print("PASS: synthetic 35-contact/35-draft/26-note migration, exact backup, preserved approvals/queues/history, explicit repair and future-schema rejection")


def main():
    for label, check in (("features", feature_checks), ("migration", migration_checks)):
        with tempfile.TemporaryDirectory(prefix=f"dispatch-{label}-") as directory:
            app = App(directory)
            try:
                check(app)
            except Exception:
                if app.log_path.exists():
                    print("Server diagnostics:\n" + app.log_path.read_text(encoding="utf-8")[-14000:])
                raise
            finally:
                app.stop()


if __name__ == "__main__":
    main()
