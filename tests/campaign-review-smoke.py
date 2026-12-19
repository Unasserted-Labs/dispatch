#!/usr/bin/env python3
"""Campaign/review acceptance against the real server. No provider calls or mail delivery.

Uses the same DISPATCH_TEST_DLL / DISPATCH_EXECUTABLE overrides as smoke.py.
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
    require(current(app, w, "contactReviewProposals", proposal["id"])["status"] == "Pending", "A tag must preserve evidence")
    original = proposal
    proposal = app.action(w, "propose_contact_review", {"contactId": alice["id"], "version": alice["version"], "addressStatus": "Verified", "submissionPreference": "Unknown", "evidence": evidence, "summary": "Current address evidence."}, token=token)
    require(current(app, w, "contactReviewProposals", original["id"])["status"] == "Superseded", "Retain previous evidence as history")
    app.action(w, "review_contact", {"id": alice["id"], "version": alice["version"], "proposalId": original["id"]}, expected=409)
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
    inbox = app.action(w, "save_draft", {"contactId": bob["id"], "subject": "Standalone", "body": "Unchanged message"})
    selection = {"id": inbox["id"], "version": inbox["version"]}
    inbox = app.action(w, "approve_draft", selection)
    require(not current(app, w, "drafts", inbox["id"])["needsReapproval"], "Fresh approval shown as stale")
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
    require(current(app, w, "drafts", inbox["id"])["needsReapproval"], "Inbox must show stale sender approval")
    app.action(w, "queue_drafts", {"items": [selection]}, expected=409)
    renewed = app.action(w, "approve_draft", selection)
    require(renewed["approvedHash"] != inbox["approvedHash"] and
            not current(app, w, "drafts", inbox["id"])["needsReapproval"], "Reapprove unchanged inbox draft")

    released = current(app, w, "campaigns", campaign["id"])
    follow = {"campaignId": released["id"], "version": released["version"], "contactId": bob["id"],
              "subject": "A new topic", "body": "Separate conversation"}
    app.action(w, "start_campaign_conversation", follow, token=token, expected=403)
    app.action(w, "start_campaign_conversation", dict(follow, contactId=carol["id"]), expected=409)
    app.action(w, "start_campaign_conversation", dict(follow, version=0), expected=409)
    separate = app.action(w, "start_campaign_conversation", follow)
    require(separate["threadId"] != bob_draft["threadId"] and separate["state"] == "Draft" and
            separate["campaignId"] == released["id"] and
            current(app, w, "threads", separate["threadId"])["campaignId"] == released["id"] and
            current(app, w, "drafts", refreshed["id"])["approvedHash"] == refreshed["approvedHash"] and
            current(app, w, "campaigns", released["id"]) == released, "Conversation must preserve campaign and initial draft")
    print("PASS: explicit campaigns, evidence review, material approval changes, protected release, folders, composite filters and high-level MCP")



def main():
    for label, check in (("features", feature_checks),):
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
