from fixture import App
import tempfile

with tempfile.TemporaryDirectory() as root:
    with App(root) as a:
        original = a.box
        sender = "sam@example.org"
        thread = a.call("capture_inbound", subject="Help",body="Can you help?", **{"from":sender})["thread"]
        a.call("save_contact",email=sender,name="Sam",tags=["Support"],notes="A note")
        assert a.call("search_contacts",query="support")[0]["notes"] == "A note"
        assert a.call("search_threads",query=sender)[0]["thread"] == thread
        a.call("save_draft",403,thread=thread,to="invalid@example.org",body="Redirect")
        first = a.call("save_draft",thread=thread,body="Draft text")
        assert a.call("search_threads",filter="drafts")[0]["pending"] == 1
        current = a.call("save_draft",id=first["id"],body="Updated")
        a.call("submit_draft",404,id=first["id"])
        a.call("set_pause",paused=True)
        a.call("submit_draft",403,id=current["id"])
        a.call("set_pause",paused=False)
        a.call("set_blocked",email=sender,blocked=True)
        a.call("submit_draft",403,id=current["id"])
        a.call("set_blocked",email=sender,blocked=False)
        assert a.call("submit_draft",id=current["id"])["state"] == "Captured"
        a.switch("other@example.org")
        assert not a.call("search_contacts")
        a.box = a.call("select_mailbox",mailboxId=original)["mailboxId"]
        assert a.call("search_threads",filter="sent")[0]["state"] == "Captured"
        a.call("set_delivery",403,live=True,confirm="other@example.org")
        a.call("test_mail",409)
    with App(root) as a:
        assert a.call("submit_draft",id=current["id"])["state"] == "Captured"
        assert len(a.call("get_activity",query="Captured")) == 1
        assert len(a.call("get_thread",thread=thread)) == 2
        for i in range(30):
            a.call("save_draft",to=sender,subject=f"Test {i}",body="local")
        assert len(a.call("search_threads")) == 25
        assert len(a.call("search_threads",offset=25)) == 6
        a.call("purge_cache")
        assert not a.call("get_thread",thread=thread)
print("PASS contacts, thread paging, capture, draft replacement, duplicate submit, block, pause, purge")
