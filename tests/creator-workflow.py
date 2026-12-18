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

if __name__ == "__main__":
    with TemporaryDirectory() as directory:
        app = App(directory)
        try:
            app.start()
            exercise(app)
            print("PASS: creator workflow")
        finally:
            app.stop()
