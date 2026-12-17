"""Degenerate Wizard rehearsal. Isolated V2 store, synthetic contacts, capture transport."""
from collections import Counter
from email import policy
from email.parser import BytesParser
from tempfile import TemporaryDirectory
import time

from smoke import App, eventually, require


def ref(row):
    return {key: row[key] for key in ("id", "version")}


def rehearse(app):
    def workspace(name):
        return app.request("POST", "/api/workspaces", {"name": name})[1]["id"]

    w = workspace("HotBoxed Studios")
    other = workspace("Unrelated studio")
    token = app.request("POST", "/api/connections", {
        "workspaceId": w, "name": "Research", "canWrite": True
    })[1]["token"]

    def op(name, data, status=200, agent=False):
        return app.action(w, name, data, status, token=token if agent else None)

    app.action(other, "get_brief", expected=403, token=token)
    languages = ["en", "zh-CN", "ja", "ko", "pt-BR", "es"]
    contacts = op("upsert_contacts", {"items": [
        {"name": f"Creator {i}", "email": f"test{i}@example.invalid", "language": languages[i % 6]}
        for i in range(35)
    ]}, agent=True)
    op("review_contacts", {"items": [
        {**ref(c), "addressStatus": "Verified", "submissionPreference": "OpenToPitches",
         "outreachAuthorization": "Approved", "suppressed": 10 <= i < 15,
         "submissionRestrictions": "Form only" if 25 <= i < 30 else "",
         "reviewEvidence": [{"url": f"https://example.invalid/{i}", "note": "Synthetic invitation"}]}
        for i, c in enumerate(contacts) if not 20 <= i < 25
    ]})
    for contact in contacts[15:20]:
        draft = op("save_draft", {"contactId": contact["id"], "subject": "Pending", "body": "Earlier pitch"})
        op("approve_draft", ref(draft))
    for contact in contacts[30:]:
        op("simulate_inbound", {"from": contact["email"], "subject": "Earlier thread",
                                "body": "Previously contacted", "automatic": True})

    game = op("save_product", {"name": "Degenerate Wizard", "approved": True, "languages": languages,
              "storeUrl": "https://store.steampowered.com/app/5789950/",
              "facts": "Synthetic rehearsal. Release, pricing, demo and keys are unconfirmed."})
    wave = op("create_campaign", {"name": "Creator preview", "contactIds": [c["id"] for c in contacts],
              "subjectTemplate": "Degenerate Wizard", "bodyTemplate": "Hi {{name}} • テスト"}, agent=True)
    scope = {"campaignId": wave["id"]}
    wave = op("assign_product", {**scope, "version": wave["version"], "productId": game["id"]})
    wave = op("prepare_campaign", {**scope, "version": wave["version"]}, agent=True)
    require(wave == op("prepare_campaign", {**scope, "version": wave["version"]}, agent=True),
            "Preparation must be repeatable")
    footer = "HotBoxed Studios · Reply STOP to opt out."
    op("save_mail_policy", {"version": 0, "footer": "AAA11-BBB22-CCC33"}, 400)
    rule = op("save_mail_policy", {"version": 0, "paused": True, "dailyLimit": 25, "footer": footer})

    def preview():
        review = op("preview_release", scope)
        rows = review["rows"]
        ready = [r for r in rows if not r["reason"]]
        require(len(rows) == 35 and {r["to"] for r in ready} == {c["email"] for c in contacts[:10]},
                f"Unexpected hold counts {Counter(r['reason'] for r in rows)}")
        require(all(r["body"].endswith(footer) and r["evidence"] for r in ready), "Incomplete review")
        return {**scope, **{k: review[k] for k in ("digest", "expires", "requestId")},
                "items": [ref(r) for r in ready]}, next(ref(r) for r in rows if r["reason"])

    release, held = preview()
    op("approve_and_queue", release, 403, agent=True)
    op("save_draft", {**release["items"][0], "body": "Revised pitch • テスト"}, agent=True)
    op("approve_and_queue", release, 409)
    release, held = preview()
    op("approve_and_queue", {**release, "items": [*release["items"], held]}, 409)
    require(not app.snapshot(w)["deliveries"], "Partial commit after stale/held selection")
    receipt = op("approve_and_queue", release)
    require(len(set(receipt["deliveryIds"])) == 10 and op("approve_and_queue", release) == receipt,
            "Receipt was not idempotent")
    op("approve_and_queue", {**release, "items": release["items"][:1]}, 409)
    captured = app.data / "captured-mail"
    time.sleep(2.2)
    require(not list(captured.glob("*.eml")), "Pause ignored")
    rule = op("save_mail_policy", {"version": rule["version"], "paused": False})

    def sent():
        return [m for m in app.snapshot(w)["messages"] if m["direction"] == "Outbound"]

    eventually(lambda: len(sent()) == 10, "Expected ten captures", timeout=55)
    require(len(list(captured.glob("*.eml"))) == 10, "Unexpected capture count")
    for path in captured.glob("*.eml"):
        message = BytesParser(policy=policy.default).parsebytes(path.read_bytes())
        body = message.get_body(preferencelist=("plain",)).get_content()
        require(footer in body and "テスト" in body and message["Message-ID"], "MIME mismatch")
    question = "Where can I wishlist it?"
    op("save_mail_policy", {**scope, "version": rule["version"], "replyMode": "Exact",
                            "exactQuestion": question, "exactAnswer": game["storeUrl"]})
    outbound = {m["to"]: m for m in sent()}
    cases = [(question, "Question"), ("I'm interested", "Interest"), ("Steam key please", "KeyRequest"),
             ("What is your sponsorship budget?", "Sponsorship"), ("配信停止", "OptOut"),
             ("No thanks", "Declined"), ("Away", "Automatic"), ("youtube.com/watch?v=test", "Coverage")]
    for i, (body, intent) in enumerate(cases):
        address = contacts[i]["email"]
        event = {"from": address, "body": body, "subject": "Re: Degenerate Wizard",
                 "messageId": f"reply{i}@example.invalid", "externalId": f"reply{i}",
                 "inReplyTo": outbound[address]["messageId"], "automatic": intent == "Automatic"}
        result = op("simulate_inbound", event)
        require(result["intent"] == intent and result["threadId"] == outbound[address]["threadId"], intent)
        require(op("simulate_inbound", event).get("duplicate"), "Inbound replay was processed twice")
    spoof = op("simulate_inbound", {"from": contacts[9]["email"], "subject": "Key", "body": "Steam key",
                "inReplyTo": outbound[contacts[8]["email"]]["messageId"]})
    require(spoof["quarantined"], "Cross-contact reference should be quarantined")
    eventually(lambda: len(sent()) == 11, "Expected a single exact FAQ answer")
    require(len([m for m in sent() if m["body"] == game["storeUrl"]]) == 1, "Unexpected auto-reply")
    state = app.snapshot(w)
    require(next(c for c in state["contacts"] if c["id"] == contacts[4]["id"])["suppressed"], "Lost opt-out")
    require(len(state["replyJobs"]) == 1 and not state["inventoryAssets"], "Unexpected automation")
    inbox = op("review_inbox", {"decisionsOnly": True}, agent=True)
    require(len(inbox["items"]) == 4 and inbox["quarantined"] == 1, "Missing owner decisions")
    item = next(m for m in state["messages"] if m["intent"] == "KeyRequest")
    op("resolve_decision", ref(item), 403, agent=True)
    op("resolve_decision", ref(item))
    require(len(op("review_inbox", {"decisionsOnly": True}, agent=True)["items"]) == 3, "Resolution failed")
    # An unsubscribed identity stays suppressed even if it was unknown when mail arrived.
    unknown = "unlisted@example.invalid"
    op("simulate_inbound", {"from": unknown, "subject": "Stop", "body": "수신 거부"})
    imported = op("upsert_contact", {"email": unknown, "name": "Late import"}, agent=True)
    require(imported["suppressed"], "Late contact import lost a pending opt-out")
    op("upsert_contact", {**ref(imported), "email": "move@example.invalid"}, 409)
    require(not app.snapshot(other)["messages"], "Workspace contamination")
    app.stop()
    app.start()
    require(op("approve_and_queue", release) == receipt and len(sent()) == 11, "Lost receipt on restart")


if __name__ == "__main__":
    with TemporaryDirectory() as directory:
        app = App(directory)
        try:
            app.start()
            rehearse(app)
            print("PASS: 35 synthetic contacts, 10 captures, one FAQ, owner decisions and restart replay")
        finally:
            app.stop()
