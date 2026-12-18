"""Isolated campaign decision tests. Never uses a real mailbox."""
from tempfile import TemporaryDirectory
from smoke import App, require


def ref(item):
    return {"id": item["id"], "version": item["version"]}


def exercise(app):
    w = app.request("POST", "/api/workspaces", {"name": "Studio"})[1]["id"]
    grant = app.request("POST", "/api/connections", {"workspaceId": w, "name": "Scout", "canWrite": True})[1]
    token = grant["token"]

    def op(name, data=None, status=200, owner=False):
        return app.action(w, name, data, status, None if owner else token)

    def state():
        return app.snapshot(w)

    c = op("upsert_contact", {"name": "Example", "email": "test@example.invalid"})
    proposal = {"contactId": c["id"], "version": c["version"], "summary": "Invites previews"}
    original = op("propose_contact_review", proposal)
    c = op("upsert_contact", {**ref(c), "tags": ["tag"]})
    require(op("propose_contact_review", {**proposal, "version": c["version"]}) == original, "Tag lost evidence")
    c = op("review_contact", {**ref(c), "proposalId": original["id"], "addressStatus": "Verified",
             "submissionPreference": "OpenToPitches", "outreachAuthorization": "Approved",
             "reviewEvidence": [{"url": "https://example.invalid/contact"}]}, owner=True)
    op("propose_contact_review", proposal, 409)
    camp = op("create_campaign", {"name": "Test", "contactIds": [c["id"]],
                                  "subjectTemplate": "Invite", "bodyTemplate": "Test"})
    scope = {"campaignId": camp["id"]}
    op("prepare_campaign", {**scope, "version": camp["version"]})
    op("save_mail_policy", {"version": 0, "paused": True}, owner=True)
    preview = op("preview_release", scope, owner=True)
    require(not preview["rows"][0]["reason"], "Expected ready")
    op("propose_contact_review", {**proposal, "version": c["version"], "submissionPreference": "NoPitches"})
    op("approve_and_queue", {**scope, **preview, "items": [ref(preview["rows"][0])]}, 409, owner=True)
    op("review_contacts", {"items": [{**ref(c), "outreachAuthorization": "Approved"}]}, 409, owner=True)
    require(not state()["deliveries"], "Conflicting evidence allowed a release")

    manual = op("upsert_contacts", {"items": [
        {"name": "Video", "platform": "Bilibili", "channelUrl": "https://example.invalid/channel"},
        {"name": "Agency", "platform": "YouTube", "channelUrl": "https://example.invalid/video"}]})
    method = {"contactId": manual[0]["id"], "kind": "WeChat", "destination": "example",
              "source": "https://example.invalid/source"}
    route = op("save_contact_route", method)
    require(op("save_contact_route", method) == route, "Duplicate route")
    require(op("get_creator_context", {"contactId": manual[0]["id"]})["routes"] == [route], "Route missing")
    op("save_draft", {"contactId": manual[0]["id"], "subject": "test", "body": "test"}, 400)
    audience = op("create_campaign", {"name": "Audience"})
    target = {"campaignId": audience["id"]}
    picks = [{"contactId": item["id"], "choice": "Selected", "reason": "Covers games",
              "evidence": ["https://example.invalid/sample"]} for item in manual]
    op("select_creators", {**target, "version": 1, "items": picks}, 403)
    delegation = {**target, "version": 1, "grantId": grant["id"]}
    op("delegate_selection", delegation, 403)
    enabled = op("delegate_selection", delegation, owner=True)
    selected = op("select_creators", {**target, "version": enabled["version"], "items": picks})
    op("select_creators", {**scope, "version": 1, "items": picks}, 403)
    changed = op("select_creators", {**target, "version": selected["version"],
                  "items": [{**picks[1], "choice": "Reserve"}]})
    require(changed["members"] == 1 and len(state()["selectionHistory"]) == 3, "Reserve history")
    require(state()["contacts"][1]["outreachAuthorization"] == "Unreviewed", "Selection authorized contact")
    op("add_campaign_contacts", {**target, "version": changed["version"], "contactIds": [manual[1]["id"]]}, 409)
    source = op("create_campaign", {"name": "Research", "instructions": "Keep notes"})
    op("save_campaign", {**ref(source), "contactIds": []}, 400)
    source = op("replace_campaign_contacts", {"campaignId": source["id"], "version": 1, "contactIds": [c["id"]]})
    merge = {"sourceId": source["id"], "targetId": audience["id"]}
    old = op("preview_merge", merge)
    op("save_campaign", {**ref(source), "name": "Findings"})
    op("apply_merge", {**merge, "digest": old["digest"]}, 409, owner=True)
    plan = op("preview_merge", merge)
    apply = {**merge, "digest": plan["digest"]}
    op("apply_merge", apply, 403)
    result = op("apply_merge", apply, owner=True)
    require(result == op("apply_merge", apply, owner=True) and result["members"] == 2, "Merge replay")
    require(result["instructions"] == "Keep notes" and result["contactIds"] == plan["contactIds"], "Merge mismatch")
    require(len(op("list_campaigns")) == 2 and len(op("list_campaigns", {"includeArchived": True})) == 3, "Archive")
    summary = op("campaign_decisions", {**target, "includeRows": True})
    require(summary["selected"] == summary["reserves"] == summary["holds"] == 1, "Wrong decisions")
    require(summary["rows"][0]["changes"]["submissionPreference"]["proposed"] == "NoPitches", "Missing diff")
    require(summary["permitted"]["select"] and not summary["evidence"], "Wrong capability")
    setup = {"revision": op("get_brief")["revision"], "name": "Proposed", "instructions": "Review manually"}
    op("propose_workspace", setup)
    op("propose_workspace", setup, 409)
    require(state()["name"] == "Studio" and state()["suggestedName"] == "Proposed", "Workspace applied silently")
    game = {"name": "Degenerate Wizard", "storeUrl": "https://example.invalid/game", "facts": "Test"}
    op("create_product_draft", {**game, "approved": True}, 403)
    require(not op("create_product_draft", game)["approved"], "Agent published product")
    require(not op("get_brief")["products"], "Draft exposed as approved")

if __name__ == "__main__":
    with TemporaryDirectory() as directory:
        app = App(directory)
        try:
            app.start()
            exercise(app)
            print("PASS: creator workflow")
        finally:
            app.stop()
