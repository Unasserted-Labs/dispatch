from smoke import App
from tempfile import TemporaryDirectory
def outreach(app):
    workspace=app.request("POST","/api/workspaces",{"name":"CRM"})[1]["id"]
    token=app.request("POST","/api/connections",{"workspaceId":workspace,"name":"Research","canWrite":True})[1]["token"]
    def op(name,data={},status=200,owner=False):
        return app.action(workspace,name,data,status,token=None if owner else token)
    product={"name":"Degenerate Wizard","facts":"Gameplay: roll", "storeUrl":"https://store.steampowered.com/app/5789950/", "languages":["ja"], "approved":True}
    op("save_product",product,403)
    game=op("save_product",product,owner=True)
    assert op("get_brief")["products"][0]["name"]==product["name"]
    ops=op("upsert_contacts",{"items":[{"name":f"Creator {i}","email":f"creator{i}@example.invalid","language":"ja"} for i in range(2)]})
    evidence={"contactId":ops[0]["id"],"platform":"Video","url":"https://example.invalid/channel","samples":[
        {"title":f"Slots & Daggers {i}","url":f"https://example.invalid/video/{i}","publishedAt":"2026-12-10","views":i}
        for i in [100,1000,1500,10000]]}
    assert op("upsert_creator_evidence",evidence)["observed"]==4
    assert op("upsert_creator_evidence",evidence)["observed"]==0
    assert len(op("get_creator_context",{"contactId":ops[0]["id"]})["samples"])==4
    campaign=op("create_campaign",{"name":"Press","contactIds":[c["id"] for c in ops]})
    where={"campaignId":campaign["id"]}
    assigned=op("assign_product",{**where,"version":campaign["version"],"productId":game["id"]})
    brief=op("get_product_context",where)
    assert game["storeUrl"] in brief["trackingUrl"]
    page=op("preview_audience",{**where,"comparables":["Daggers"],"minimumViews":50})
    assert page["items"][0]["medianViews"]==1250 and page["items"][1]["canPrepare"]==False
    wave={**where,"version":assigned["version"],"requestId":"test","items":[{"contactId":ops[0]["id"],"subject":"Test","body":"Preview","contentId":page["items"][0]["evidence"][0]["id"]}]}
    ran=op("prepare_wave",wave)
    assert ran["created"]==1 and ran==op("prepare_wave",wave)
    op("prepare_wave",{**wave,"budget":1},409)
    assert op("preparation_status",where)["prepared"]==1
    clip={**where,"contactId":ops[0]["id"],"url":"https://example.invalid/coverage","title":"DW","views":500}
    receipt=op("record_coverage",clip)
    assert not receipt["verified"] and op("get_performance",where)["views"]==0
    op("record_coverage",{**clip,"version":receipt["version"]},owner=True)
    daily={**where,"day":"2026-12-01","wishlists":52}
    op("import_attribution",daily,403)
    for _ in range(2):
        op("import_attribution",daily,owner=True)
    report=op("get_performance")
    assert report["views"]==500 and report["wishlists"]==52 and report["submitted"]==0
    op("save_product",{**game,"approved":False},owner=True)
    op("get_product_context",where,404)
    assert app.snapshot(workspace)["drafts"][0]["version"]==2
if __name__=="__main__":
    with TemporaryDirectory() as directory:
        app=App(directory)
        try:
            app.start()
            outreach(app)
            print("passed")
        finally: app.stop()
