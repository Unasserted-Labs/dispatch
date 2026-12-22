"""Real process and isolated local capture. No provider credentials."""
from fixture import App
from mcp import Client
from agent import incoming, task_for
import tempfile
import time


def soon(seconds):
    return int((time.time()+seconds)*1000)


with tempfile.TemporaryDirectory() as root:
    with App(root) as app:
        first = app.box
        thread = incoming(app, "workspace")
        source = app.call("get_thread", thread=thread)[0]["id"]
        app.call("save_document", name="Company.md", content="Support team hours")
        app.call("save_document", name="Company.md", content="Support team weekdays")
        assert [d["content"] for d in app.call("list_documents")] == ["Support team weekdays"]
        app.call("create_todo", id=source, title="Check support hours")
        app.call("configure_ai", ai="scripted")
        settings = app.call("list_permissions")[0]
        app.call("set_permissions", version=settings["version"], **{**settings["policy"], "Todo":"Auto"})
        app.call("configure_agent", enabled=True, version=app.call("get_agent_config")["version"])
        app.call("assign_task",thread=thread,instruction="create a task")
        task_for(app,thread,"Completed")
        assert len(app.call("list_attention")) == 2
        app.call("pause_agent")
        app.call("set_pause", paused=True)
        app.call("create_grant",400,name="Invalid",scopes=["read","initiate"])
        grant = app.call("create_grant",name="Outbound",scopes=["read","draft","send","initiate"])
        with Client(app,grant["token"]) as client:
            draft=client.call("save_draft",to="new@example.org",subject="New",body="Hello")
            client.call("schedule_draft",id=draft["id"],due=soon(60),live=False)
            client.call("cancel_scheduled",id=draft["id"])
            client.call("schedule_draft",id=draft["id"],due=soon(60),live=False)
            client.call("reschedule_email",id=draft["id"],due=soon(1),live=False)
            assert len(client.call("list_scheduled"))==1
            app.call("save_draft",403,id=draft["id"],body="Changed")
    with App(root) as app:
        assert len(app.call("list_scheduled"))==1
        app.call("set_pause",paused=False)
        app.switch("second@example.org")
        assert not app.call("list_documents") and not app.call("list_attention") and not app.call("list_scheduled")
        time.sleep(3)
        app.call("select_mailbox",mailboxId=first)
        app.box=first
        assert not app.call("list_scheduled")
        assert app.call("get_thread",thread=draft["thread"])[0]["state"]=="Captured"
        for item in app.call("list_attention"):
            app.call("complete_todo",id=item["id"])
        assert not app.call("list_attention")
        app.call("remove_document",name="Company.md")
        assert not app.call("list_documents")
print("PASS knowledge, permissions, todos, scheduled MCP capture, restart and mailbox isolation")
