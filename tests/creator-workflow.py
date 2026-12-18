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


def international(app):
    w = app.request("POST", "/api/workspaces", {"name": "Degenerate Wizard"})[1]["id"]
    grant = app.request("POST", "/api/connections", {"workspaceId": w, "name": "Scout", "canWrite": True})[1]

    def agent(operation, payload, status=200):
        return app.action(w, operation, payload, status, grant["token"])

    creators = agent("upsert_contacts", {"items": [
        {"name": f"Creator {i}", "email": f"creator{i}@example.invalid", "language": "en"}
        for i in range(100)]})
    proposals = [{"contactId": c["id"], "version": c["version"], "summary": "Research"} for c in creators]
    agent("propose_contact_reviews", {"items": proposals})
    updated = {"items": [{**p, "summary": "Refreshed"} for p in proposals[:65]]}
    first = agent("propose_contact_reviews", updated)
    require(first == agent("propose_contact_reviews", updated), "Retry produced additional work")
    require(agent("get_brief", {})["pendingEvidence"] == 100, "Actionable reviews grew")
    require(len(app.snapshot(w)["contactReviewProposals"]) == 165, "History overwritten")
    app.action(w, "review_contact", {**ref(creators[0]), "proposalId": first[0]["id"],
                                    "outreachAuthorization": "Declined", "reviewNote": "Owner override"})
    agent("propose_contact_reviews", updated, 409)
    require(agent("get_brief", {})["pendingEvidence"] == 99, "Concurrent owner decision lost")

    manual = agent("upsert_contacts", {"items": [
        {"name": f"Manual {i}", "channelUrl": f"https://example.invalid/channel/{i}",
         "platform": "Bilibili" if i < 22 else "YouTube", "language": "zh" if i < 22 else "ja"}
        for i in range(23)]})
    agent("save_contact_routes", {"items": [
        {"contactId": c["id"], "kind": ["WeChat", "QQ", "PlatformMessage"][i % 3] if i < 22 else "Form",
         "destination": f"https://example.invalid/contact/{i}", "source": "https://example.invalid/about"}
        for i, c in enumerate(manual)]})
    campaign = agent("create_campaign", {"name": "International"})
    scope = {"campaignId": campaign["id"]}
    enabled = app.action(w, "delegate_selection", {**scope, "version": 1, "grantId": grant["id"]})
    items = [{"contactId": c["id"], "choice": "Selected" if i < 100 else "Reserve",
              "reason": "Roguelike coverage", "evidence": [f"https://example.invalid/sample/{i}"]}
             for i, c in enumerate(creators[23:] + manual + creators[:23])]
    payload = {**scope, "version": enabled["version"], "items": items}
    before = app.snapshot(w)
    picked = agent("select_creators", payload)
    summary = agent("campaign_decisions", {**scope, "route": "Email"})
    require([summary[k] for k in ("members", "selected", "filteredSelected", "manualSelected", "reserves")] ==
            [100, 100, 77, 23, 23], "Wrong international mix")
    require({x["language"]: x["count"] for x in summary["byLanguage"]} == {"en": 77, "zh": 22, "ja": 1}, "Substitution")
    rows = [row["id"] for offset in range(0, 123, 25) for row in
            agent("campaign_decisions", {**scope, "includeRows": True, "offset": offset})["rows"]]
    require(len(set(rows)) == len(rows) == 123, "Unstable paging")
    state = app.snapshot(w)
    require(state["campaigns"][0]["contactIds"] == [x["contactId"] for x in items[:100]], "Reserve substituted")
    require(all(state[k] == before[k] for k in ("contacts", "drafts", "deliveries", "inventoryAssets", "contactReviewHistory")),
            "Selection changed protected data")
    require(all(not c["email"] for c in state["contacts"][-23:]), "Placeholder email")
    undo = agent("select_creators", {**scope, "version": picked["version"], "items": [{**items[0], "choice": "Candidate"}]})
    require(agent("campaign_decisions", scope)["selected"] == 99, "Selection not reversed")
    app.action(w, "delegate_selection", {**scope, "version": undo["version"], "grantId": None})
    agent("select_creators", payload, 403)
    require(not agent("campaign_decisions", scope)["permitted"]["select"], "Revocation ignored")

    # A missing page pauses just the current route, without declaring an invalid address.
    person = creators[25]
    route = {"contactId": person["id"], "kind": "Email", "destination": person["email"],
             "source": "https://example.invalid/gone", "status": "Uncertain"}
    held = agent("save_contact_route", route)
    require(agent("campaign_decisions", scope)["uncertain"] == 1, "Unreachable source not surfaced")
    current = app.snapshot(w)["contacts"][25]
    require(current["routeHold"] and current["addressStatus"] != "Invalid", "Unreachable became invalid")
    clear = {**route, "version": held["version"], "status": "Observed"}
    agent("save_contact_route", clear, 403)
    app.action(w, "save_contact_route", clear)
    agent("upsert_contact", {**ref(person), "email": "updated@example.invalid"})
    changes = agent("campaign_decisions", {**scope, "includeRows": True})["rows"]
    require(any(r["changes"].get("email", {}).get("current") == person["email"] for r in changes), "Missing email diff")
    restricted = app.action(w, "review_contact", {**ref(creators[26]), "submissionPreference": "NoPitches",
                            "reviewNote": "Published prohibition"})
    app.action(w, "review_contacts", {"items": [{**ref(restricted), "submissionPreference": "OpenToPitches",
               "outreachAuthorization": "Approved"}]}, 409)

if __name__ == "__main__":
    with TemporaryDirectory() as directory:
        app = App(directory)
        try:
            app.start()
            exercise(app)
            international(app)
            print("PASS: creator workflow")
        finally:
            app.stop()
