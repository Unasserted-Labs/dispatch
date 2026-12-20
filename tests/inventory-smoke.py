#!/usr/bin/env python3
"""Synthetic key assignment, restore and capture. No live SMTP, provider secrets or real keys."""
from concurrent.futures import ThreadPoolExecutor
from email import policy
from email.parser import BytesParser
import json
import shutil
import datetime as dt
import sqlite3
import tempfile

from smoke import App, eventually, require


def exercise(app):
    app.start()
    w = app.request("POST", "/api/workspaces", {"name": "Inventory"})[1]["id"]
    token = app.request("POST", "/api/connections", {"workspaceId": w, "name": "Inventory observer", "canWrite": True})[1]["token"]
    product = app.action(w, "save_product", {"name": "Paper Harbor", "storeUrl": "https://example.invalid/game", "facts": "Route boats.", "approved": True})
    product_id = product["id"]
    batch = dict(productId=product_id, label="Test key", package="Preview", synthetic=True, count=1)
    app.action(w, "import_inventory", batch, expected=403, token=token)
    app.action(w, "import_inventory", dict(batch, synthetic=False), expected=400)
    imported = app.action(w, "import_inventory", batch)
    contacts = []
    for name in ["alice", "bob"]:
        c = app.action(w, "upsert_contact", {"name": name, "email": name+"@example.invalid"})
        contacts.append(c["id"])
        app.action(w, "review_contact", {
            "id": c["id"], "version": c["version"], "addressStatus": "Verified",
            "submissionPreference": "OpenToPitches", "outreachAuthorization": "Approved",
            "reviewNote": "Test only", "reviewEvidence": [{"url": "https://example.invalid/submit", "note": "Game submissions"}]
        })
    campaign = app.action(w, "create_campaign", {"name": "Preview", "contactIds": contacts, "subjectTemplate": "Test", "bodyTemplate": "Testing keys."})
    campaign = app.action(w, "assign_product", {"campaignId": campaign["id"], "version": campaign["version"], "productId": product_id})
    app.action(w, "prepare_campaign", {"campaignId": campaign["id"], "version": campaign["version"]})
    drafts = app.snapshot(w)["drafts"]
    require(len(drafts) == 2, "Expected two preview drafts")

    other = app.action(w, "save_product", {"name": "Unrelated", "storeUrl": "https://example.invalid/other"})
    unrelated = app.action(w, "import_inventory", dict(batch, productId=other["id"]))
    app.action(w, "reserve_inventory", {"draftId": drafts[0]["id"], "version": drafts[0]["version"],
                                        "batchId": unrelated["id"]}, expected=409)
    require(app.action(w, "inventory_summary", {"productId": other["id"]})[0]["available"] == 1,
            "A failed reservation cannot take a key from another product")

    def reserve(draft):
        args = dict(draftId=draft["id"], version=draft["version"], batchId=imported["id"])
        return app.request("POST", "/api/action", {"workspaceId": w, "operation": "reserve_inventory", "input": args}, expected=Either())

    # The smoke client normally asserts a single expected status. Only permit 200 or 409 for this race.
    class Either:
        def __eq__(self, actual):
            return actual in (200, 409)

    with ThreadPoolExecutor(max_workers=2) as pool:
        outcomes = list(pool.map(reserve, drafts))
    require(sorted(status for status, _ in outcomes) == [200, 409], "Last key must have exactly one winner")
    held = next(value for status, value in outcomes if status == 200)
    require(held["reservationId"] and "[reserved Steam key]" in held["body"], "Absent key marker")
    approval = app.action(w, "approve_draft", {"id": held["id"], "version": held["version"]})
    released = app.action(w, "release_inventory", {"draftId": approval["id"], "version": approval["version"]})
    require(released["state"] == "Draft" and not released["approvedHash"], "Release must invalidate prior approval")
    held = reserve(released)[1]
    snapshot = json.dumps(app.snapshot(w))
    require(all(word not in snapshot for word in ("SIMULATED-", "ciphertext", "fingerprint", "inventorySalt")),
            "No secret material belongs in snapshots")
    # Seed the durable worker outcomes without submitting a key to a live mailbox.
    due = (dt.datetime.now(dt.timezone.utc) + dt.timedelta(hours=2)).isoformat()
    held = app.action(w, "save_draft", {"id": held["id"], "version": held["version"], "notBefore": due})
    selection = {"id": held["id"], "version": held["version"]}
    app.action(w, "approve_draft", selection)
    attempt = app.action(w, "queue_drafts", {"items": [selection]})[0]
    for outcome in ("Unknown", "Rejected"):
        app.stop()
        db = sqlite3.connect(app.data / "dispatch-v2.db")
        try:
            with db:
                db.execute("UPDATE Deliveries SET State=? WHERE Id=?", (outcome, attempt["id"]))
                db.execute("UPDATE Drafts SET State='Draft', ApprovedHash=NULL, Version=Version+1 WHERE Id=?", (held["id"],))
        finally:
            db.close()
        app.start()
        latest = next(d for d in app.snapshot(w)["drafts"] if d["id"] == held["id"])
        args = {"draftId": latest["id"], "version": latest["version"]}
        if outcome == "Unknown":
            app.action(w, "release_inventory", args, expected=409)
        else:
            released = app.action(w, "release_inventory", args)
            require(not released["reservationId"], "Definitive refusal must permit release")
    cleared = app.action(w, "save_draft", {"id": released["id"], "version": released["version"], "notBefore": None})
    held = reserve(cleared)[1]
    app.stop()
    backup = app.directory / "inventory-backup"
    shutil.copytree(app.data, backup)
    shutil.move(app.data, app.directory / "inventory-original")
    shutil.copytree(backup, app.data)
    app.start()
    approval = app.action(w, "approve_draft", {"id": held["id"], "version": held["version"]})
    delivery = app.action(w, "queue_drafts", {"items": [{"id": held["id"], "version": approval["version"]}]})[0]
    eventually(lambda: any(d["id"] == delivery["id"] and d["state"] == "Captured" for d in app.snapshot(w)["deliveries"]), "Restored test key must reach Capture")
    eml = app.data / "captured-mail" / (delivery["id"] + ".eml")
    text = BytesParser(policy=policy.default).parsebytes(eml.read_bytes()).get_content()
    require("SIMULATED-" in text and "[reserved Steam key]" not in text, "Synthetic key substitution failed")
    require("SIMULATED-" not in json.dumps(app.snapshot(w)), "The message ledger must retain the marker")
    summary = app.action(w, "inventory_summary", {"productId": product_id}, token=token)
    require(summary[0]["available"] == 0 and summary[0]["distributed"] == 1, "Captured assignment lost")
    app.action(w, "release_inventory", {"draftId": approval["id"], "version": approval["version"]}, expected=409)


if __name__ == "__main__":
    with tempfile.TemporaryDirectory(prefix="dispatch-inventory-") as root:
        server = App(root)
        try:
            exercise(server)
            print("Inventory smoke passed")
        finally:
            server.stop()
