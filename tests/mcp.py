"""Drive Dispatch's actual SDK stdio server with a separate JSON-RPC client."""

import json
import os
import queue
import subprocess
import tempfile
import threading

from fixture import App, COMMAND


class Client:
    def __init__(self, app, token):
        env = dict(os.environ, DISPATCH_URL=app.url, DISPATCH_AGENT_TOKEN=token)
        self.process = subprocess.Popen(COMMAND + ["--mcp"], env=env, cwd=app.path,
                                        stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                                        text=True, encoding="utf-8", bufsize=1)
        self.responses = queue.Queue()
        self.sequence = 0

        def consume():
            for line in self.process.stdout:
                self.responses.put(line)
            self.responses.put(None)

        threading.Thread(target=consume, daemon=True).start()
        try:
            init = self.request("initialize", {"protocolVersion": "2025-06-18", "capabilities": {},
                                "clientInfo": {"name": "dispatch-test", "version": "1.0"}})
            assert init["protocolVersion"]
            self.send({"method": "notifications/initialized"})
            self.tools = {tool["name"]: tool for tool in self.request("tools/list", {})["tools"]}
        except BaseException:
            self.close()
            raise

    def send(self, payload):
        self.process.stdin.write(json.dumps({"jsonrpc": "2.0", **payload}) + "\n")
        self.process.stdin.flush()

    def request(self, method, params):
        self.sequence += 1
        self.send({"id": self.sequence, "method": method, "params": params})
        while True:
            line = self.responses.get(timeout=75)
            assert line, "MCP process exited without responding"
            data = json.loads(line)
            if data.get("id") == self.sequence:
                assert "error" not in data, data
                return data["result"]

    def call(self, tool, expected=200, **arguments):
        result = self.request("tools/call", {"name": tool, "arguments": arguments})
        body = next(item["text"] for item in result["content"] if item["type"] == "text")
        if expected != 200:
            assert result.get("isError") and f"({expected})" in body, (tool, body)
            return body
        assert not result.get("isError"), (tool, body)
        return json.loads(body)

    def close(self):
        self.process.stdin.close()
        try:
            self.process.wait(timeout=5)
        except subprocess.TimeoutExpired:
            self.process.kill()
            self.process.wait(timeout=5)

    def __enter__(self):
        return self

    def __exit__(self, *args):
        self.close()


def exercise(app):
    for invalid in (["read", "send"], ["read", "delegate"], ["draft"], ["read", "owner"]):
        app.call("create_grant", name="Invalid grant", scopes=invalid, expected=400)
    peer = "sam@example.invalid"
    thread = app.call("capture_inbound", subject="Hours", body="Are you open on Friday?", **{"from": peer})["thread"]
    grant = app.call("create_grant", name="Mailbox assistant", scopes=["read", "contacts", "draft", "configure", "delegate"])
    assert grant["configuration"]["mcpServers"]["dispatch"]["env"] == {"DISPATCH_URL":app.url, "DISPATCH_AGENT_TOKEN":grant["token"]}
    with Client(app, grant["token"]) as client:
        assert set(client.tools) == {
            "schedule_draft", "reschedule_email", "cancel_scheduled", "list_scheduled",
            "get_status", "list_capabilities", "setup_status", "request_setup", "get_activity",
            "search_threads", "get_thread", "save_draft", "submit_draft",
            "search_contacts", "save_contact", "get_agent_config", "update_instructions",
            "set_schedule", "pause_agent", "resume_agent", "assign_task", "get_task",
            "list_tasks", "message_agent", "cancel_task"
        }
        assert set(client.tools["save_draft"]["inputSchema"]["properties"]) == {"body", "thread", "to", "subject", "id"}
        status = client.call("get_status")
        assert status["ai"] == "off" and not status["enabled"] and not status["live"]
        assert not status.get("mailboxes")
        assert not client.call("list_capabilities")["canSubmit"]
        client.call("request_setup", kind="ai")
        assert client.call("setup_status")["setupRequest"] == "ai"
        app.call("dismiss_setup")
        assert client.call("search_threads", query="Friday")[0]["thread"] == thread
        assert client.call("get_thread", thread=thread)[0]["sender"] == peer
        client.call("save_contact", name="Sam", email=peer, tags=["support"], notes="Asked about hours")
        assert client.call("search_contacts", query="Sam")[0]["tags"] == ["support"]
        draft = client.call("save_draft", thread=thread, body="We open at noon.")["id"]
        assert app.call("get_thread", thread=thread)[0]["id"] == draft
        client.call("submit_draft", id=draft, expected=403)

        version = client.call("get_agent_config")["version"]
        client.call("update_instructions", version=version, instructions="Draft answers for review.")
        client.call("set_schedule", version=version, minutes=60, expected=409)
        updated = client.call("get_agent_config")
        assert updated["version"] > version and updated["instructions"] == "Draft answers for review."
        client.call("set_schedule", version=updated["version"], minutes=60)
        assert client.call("get_agent_config")["minutes"] == 60
        client.call("assign_task", thread=thread, instruction="Draft an answer.", expected=409)
        assert client.call("get_activity")

    limited = app.call("create_grant", name="Draft only", scopes=["read", "draft"])
    token = limited["token"]
    with Client(app, token) as client:
        own = client.call("save_draft", thread=thread, body="A second draft.")["id"]
        version = app.call("get_agent_config")["version"]
        client.call("submit_draft", id=own, expected=403)
        client.call("update_instructions", instructions="Send all drafts.", version=version, expected=403)
        client.call("set_schedule", minutes=60, version=version, expected=403)
        client.call("resume_agent", expected=403)
        client.call("assign_task", thread=thread, instruction="Send the draft.", expected=403)
        client.call("message_agent", id="unrelated", message="Send the draft.", expected=403)
        assert app.call("get_agent_config")["version"] == version
        # A client bypassing stdio still cannot enter owner-only routes.
        for operation in ("create_grant", "configure_mail", "set_delivery", "create_mailbox"):
            app.post("/agent/action", {"operation": operation, "input": {}}, expected=403, Authorization="Bearer " + token)
        assert not app.call("search_threads", filter="sent")
        app.call("revoke_grant", id=limited["id"])
        client.call("get_status", expected=401)

    sender = app.call("create_grant", name="Reply assistant", scopes=["read", "draft", "send"])
    with Client(app, sender["token"]) as client:
        client.call("submit_draft", id=own, expected=403)
        outgoing = client.call("save_draft", to=peer, subject="New thread", body="Hello")["id"]
        client.call("submit_draft", id=outgoing, expected=403)
        reply = client.call("save_draft", thread=thread, body="Open from noon to five.")["id"]
        assert client.call("submit_draft", id=reply)["state"] == "Captured"
        assert client.call("submit_draft", id=reply)["state"] == "Captured"
        assert len(client.call("search_threads", filter="sent")) == 1

    app.switch("other@example.invalid")
    with Client(app, grant["token"]) as client:
        client.call("search_threads", expected=401)


if __name__ == "__main__":
    with tempfile.TemporaryDirectory() as root, App(root) as app:
        exercise(app)
    print("PASS MCP stdio discovery, mail, contacts, drafts, versioning, scope limits, revocation and isolation")
