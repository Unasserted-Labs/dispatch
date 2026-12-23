import { useState } from "react";
import { Copy, Plug } from "lucide-react";
import { Modal } from "./Modal";
import { useClient, useRows, Pager } from "./shared";

const options = {
  read: "Read history",
  draft: "Prepare drafts",
  contacts: "Manage contacts",
  configure: "Configure agent",
  delegate: "Delegate tasks",
  send: "Send replies",
  initiate: "Start new conversations",
};
type Scope = keyof typeof options;
type Grant = {
  id: string;
  name: string;
  scopes: Scope[];
  live: boolean;
  revoked: boolean;
};
type Server = { command: string; args: string[]; env: Record<string, string> };
type Issued = {
  token: string;
  configuration: { mcpServers: { dispatch: Server } };
};

// Use per-server settings so the token is only forwarded to the local
// Dispatch bridge. JSON string quoting also escapes Windows paths in TOML.
function codex(server: Server) {
  return [
    "[mcp_servers.dispatch]",
    "command = " + JSON.stringify(server.command),
    "args = " + JSON.stringify(server.args),
    "",
    "[mcp_servers.dispatch.env]",
    ...Object.entries(server.env).map(
      ([key, value]) => key + " = " + JSON.stringify(value),
    ),
  ].join("\n");
}

function Setup({ issued, close }: { issued: Issued; close: () => void }) {
  const { notify } = useClient();
  const [format, setFormat] = useState("codex");
  const [show, setShow] = useState(false);
  const content =
    format === "codex"
      ? codex(issued.configuration.mcpServers.dispatch)
      : format === "json"
        ? JSON.stringify(issued.configuration, null, 2)
        : issued.token;
  async function copy() {
    try {
      await navigator.clipboard.writeText(content);
      notify("Copied private setup");
    } catch {
      setShow(true);
      notify("Clipboard unavailable. Copy the selected format manually.");
    }
  }
  return (
    <Modal title="Private MCP setup" onClose={close}>
      <div className="stack">
        <p className="warning">
          This is the only time you can copy this token. Keep it out of chats,
          shared files and source control.
        </p>
        <label>
          Client format
          <select
            value={format}
            onChange={(e) => {
              setShow(false);
              setFormat(e.target.value);
            }}
          >
            <option value="codex">Codex · TOML</option>
            <option value="json">Other clients · JSON</option>
            <option value="token">Token only</option>
          </select>
        </label>
        {format === "codex" ? (
          <p>
            Paste this section into your private{" "}
            <code>~/.codex/config.toml</code>. Replace any existing Dispatch
            section first.
          </p>
        ) : format === "json" ? (
          <p>
            Merge the Dispatch entry into your client’s private MCP servers
            configuration.
          </p>
        ) : (
          <p>
            Set <code>DISPATCH_AGENT_TOKEN</code> in the private environment of
            your configured Dispatch bridge.
          </p>
        )}
        <div className="line">
          <button className="primary" onClick={copy}>
            <Copy />
            Copy {format === "token" ? "token" : "configuration"}
          </button>
          <button onClick={() => setShow(!show)}>
            {show ? "Hide" : "Reveal"}
          </button>
        </div>
        {show && (
          <textarea
            aria-label="Private configuration"
            readOnly
            rows={6}
            spellCheck={false}
            value={content}
            onFocus={(e) => e.target.select()}
          />
        )}
        <p>
          Keep Dispatch running and restart the client. Ask it to check Dispatch
          status using MCP.
        </p>
        <button onClick={close} data-autofocus>
          Done
        </button>
      </div>
    </Modal>
  );
}

function Create({ close }: { close: () => void }) {
  const { status, busy, run } = useClient();
  const [issued, setIssued] = useState<Issued>();
  const [scopes, setScopes] = useState<string[]>([]);
  const send = scopes.includes("send");
  const needsDraft = send || scopes.includes("delegate");
  if (issued) return <Setup issued={issued} close={close} />;
  return (
    <Modal
      title="Connect MCP client"
      subtitle={status.email}
      onClose={() => {
        if (!busy) close();
      }}
    >
      <form
        className="stack"
        onSubmit={async (e) => {
          e.preventDefault();
          const form = new FormData(e.currentTarget);
          const result = await run<Issued>("create_grant", {
            name: form.get("name"),
            scopes: ["read", ...scopes],
            live: status.live,
          });
          if (result) setIssued(result);
        }}
      >
        <label>
          Client name
          <input
            name="name"
            required
            maxLength={80}
            placeholder="Codex"
            data-autofocus
            autoComplete="off"
          />
        </label>
        <fieldset className="stack">
          <legend>Optional permissions</legend>
          {Object.entries(options)
            .filter(([key]) => key !== "read")
            .map(([key, label]) => (
              <label key={key}>
                <input
                  type="checkbox"
                  checked={scopes.includes(key)}
                  disabled={(needsDraft && key === "draft") || (scopes.includes("initiate") && key==="send")}
                  onChange={(e) => {
                    const next = new Set(scopes);
                    if (e.target.checked) {
                      next.add(key);
                      if (key === "initiate") next.add("send");
                      if (key === "initiate" || key === "send" || key === "delegate")
                        next.add("draft");
                    } else next.delete(key);
                    setScopes([...next]);
                  }}
                />
                {label}
              </label>
            ))}
          {needsDraft && (
            <small>
              Sending replies and delegating tasks require permission to prepare
              drafts.
            </small>
          )}
          {send && (
            <p className="warning">
              {scopes.includes("initiate") ? (status.live ? "Allows live email to new recipients, including scheduled messages." : "Allows new conversations in local capture only.") : status.live
                ? "This client can send replies to real recipients on the original thread."
                : "This grant only allows local capture of same-thread replies. Live delivery requires a new grant."}
            </p>
          )}
        </fieldset>
        <p>
          The client can read this mailbox’s messages, contacts and activity. It
          may share this content with its model provider. Connect only clients
          you trust.
        </p>
        <label>
          <input type="checkbox" required />
          Allow mailbox access
        </label>
        <button className="primary" disabled={busy}>
          Create grant
        </button>
      </form>
    </Modal>
  );
}

export function Grants() {
  const { busy, run } = useClient();
  const [creating, setCreating] = useState(false);
  const [offset, setOffset] = useState(0);
  const rows = useRows<Grant>("list_grants", { offset });
  return (
    <section className="event stack">
      <h2>MCP clients</h2>
      <p>
        Connect Codex or another local MCP client over stdio. Each client gets
        its own permissions and does not need a built-in AI connection.
      </p>
      <div className="line">
        <button onClick={() => setCreating(true)}>
          <Plug />
          Connect MCP client
        </button>
      </div>
      {rows?.map((grant) => (
        <div className="grant" key={grant.id}>
          <div>
            <b>{grant.name}</b>
            <p>
              {grant.scopes
                .map((scope) =>
                  scope === "send"
                    ? grant.live
                      ? "Live replies"
                      : "Captured replies"
                    : options[scope],
                )
                .join(" · ")}
            </p>
          </div>
          {grant.revoked ? (
            <small>Revoked</small>
          ) : (
            <button
              disabled={busy}
              onClick={() => {
                if (confirm("Revoke access for " + grant.name + "?"))
                  run("revoke_grant", { id: grant.id }, "Access revoked");
              }}
            >
              Revoke
            </button>
          )}
        </div>
      ))}
      <Pager offset={offset} count={rows?.length} setOffset={setOffset} />
      {creating && (
        <Create
          close={() => {
            setCreating(false);
            setOffset(0);
          }}
        />
      )}
    </section>
  );
}
