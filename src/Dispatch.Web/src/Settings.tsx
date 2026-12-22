import { api as sessionApi } from "./api";
import {
  AIConnection,
  useProviders,
  Gmail,
  type Catalog,
  type Adapter,
} from "./Providers";
import { Grants } from "./Grants";
import { useState } from "react";
import { Plus, RefreshCw, SlidersHorizontal } from "lucide-react";
import { Modal } from "./Modal";
import { date, useClient } from "./shared";

type DialogProps = { close: () => void };

function Accounts({
  adding,
  setAdding,
}: {
  adding: boolean;
  setAdding: (value: boolean) => void;
}) {
  const { status, run, busy } = useClient();

  const [target, setTarget] = useState(status.mailboxId);
  return (
    <section className="event stack">
      <h2>Mailbox</h2>
      <div className="line">
        <select
          aria-label="Active mailbox"
          value={target}
          onChange={(e) => setTarget(e.target.value)}
        >
          {status.mailboxes.map((m) => (
            <option key={m.mailboxId} value={m.mailboxId}>
              {m.email} · {m.mailboxId.slice(0, 6)}
            </option>
          ))}
        </select>
        {target !== status.mailboxId && (
          <button
            disabled={busy}
            onClick={() =>
              run("select_mailbox", { mailboxId: target }, "Mailbox changed")
            }
          >
            Switch mailbox
          </button>
        )}
        <button className="primary" onClick={() => setAdding(true)}>
          <Plus />
          Add mailbox
        </button>
      </div>
      <p>
        {target !== status.mailboxId
          ? "Switching restores that account’s saved delivery and automation settings."
          : "Only the active mailbox runs. Each account keeps separate mail, credentials and permissions."}
      </p>
      {adding && (
        <Modal title="Add mailbox" onClose={() => setAdding(false)}>
          <form
            className="stack"
            onSubmit={async (e) => {
              e.preventDefault();
              const email = new FormData(e.currentTarget).get("email");
              if (
                await run(
                  "create_mailbox",
                  { email },
                  "Mailbox created. Connect your provider in Settings.",
                )
              )
                setAdding(false);
            }}
          >
            <label>
              Mailbox address
              <input
                type="email"
                required
                maxLength={254}
                name="email"
                data-autofocus
              />
            </label>
            <p>
              Use the address you’ll connect. Dispatch opens a fresh inbox with
              local capture enabled.
            </p>
            <button disabled={busy} className="primary">
              Create mailbox
            </button>
          </form>
        </Modal>
      )}
    </section>
  );
}

function ServerFields({ adapter }: { adapter: Adapter }) {
  const { status } = useClient();
  const read = adapter.kind === "reader";
  const key = adapter.kind;
  return (
    <fieldset className="stack">
      <legend>{adapter.label} · TLS</legend>
      <div className="line">
        <label>
          Host
          <input name={key + "Host"} required maxLength={255} />
        </label>
        <label>
          Port
          <input
            name={key + "Port"}
            type="number"
            required
            min={1}
            max={65535}
            defaultValue={read ? 993 : 465}
          />
        </label>
      </div>
      <label>
        Username
        <input
          name={key + "User"}
          autoComplete="off"
          required
          maxLength={255}
          defaultValue={status.email}
        />
      </label>
      <label>
        Password or app password
        <input
          name={key + "Password"}
          type="password"
          required
          autoComplete="new-password"
          maxLength={4096}
        />
      </label>
      {read && (
        <label>
          Sent folder · clear for Inbox only
          <input name="sentFolder" maxLength={200} defaultValue="Sent" />
        </label>
      )}
    </fieldset>
  );
}

function Configure({
  close,
  providers,
}: DialogProps & { providers: Adapter[] }) {
  const { status, run, busy } = useClient();
  const [reader, setReader] = useState(status.reader);
  const [sender, setSender] = useState(status.sender);
  const options = providers.filter(
    (p) => p.setup === "server" || p.setup === "local",
  );
  const selected = options.filter(
    (p) =>
      p.setup === "server" &&
      ((p.kind === "reader" && p.id === reader) ||
        (p.kind === "sender" && p.id === sender)),
  );
  const duplicate = selected.length === 2 && reader === sender;
  return (
    <Modal title="Mail connections" subtitle={status.email} onClose={close}>
      <form
        className="stack"
        autoComplete="off"
        onSubmit={async (e) => {
          e.preventDefault();
          const data = new FormData(e.currentTarget);
          const server = (key: string) => ({
            host: data.get(key + "Host"),
            port: Number(data.get(key + "Port")),
            username: data.get(key + "User"),
            password: data.get(key + "Password"),
            sentFolder: key === "reader" ? data.get("sentFolder") : undefined,
          });
          const credentials = Object.fromEntries(
            selected.map((p) => [p.id, server(duplicate ? "reader" : p.kind)]),
          );
          if (
            await run(
              "configure_mail",
              { reader, sender, ...credentials },
              "Connections saved. Local capture enabled.",
            )
          )
            close();
        }}
      >
        <p>
          Saving replaces both connections, revokes MCP grants, resets sync and
          disables automation and live delivery. Use the credentials for this
          mailbox only.
        </p>
        <div className="line">
          <label>
            Read mail
            <select
              data-autofocus
              value={reader}
              onChange={(e) => setReader(e.target.value)}
            >
              <option value="none">Off</option>
              {options
                .filter((p) => p.kind === "reader")
                .map((p) => (
                  <option key={p.id} value={p.id}>
                    {p.label}
                  </option>
                ))}
            </select>
          </label>
          <label>
            Send mail
            <select value={sender} onChange={(e) => setSender(e.target.value)}>
              <option value="none">Off</option>
              {options
                .filter((p) => p.kind === "sender")
                .map((p) => (
                  <option key={p.id} value={p.id}>
                    {p.label}
                  </option>
                ))}
            </select>
          </label>
        </div>
        {selected
          .filter((p) => !duplicate || p.kind === "reader")
          .map((p) => (
            <ServerFields key={p.kind + p.id} adapter={p} />
          ))}
        <button className="primary" disabled={busy}>
          Save connections
        </button>
      </form>
    </Modal>
  );
}

function Connections({
  addMailbox,
  catalog,
}: {
  addMailbox: () => void;
  catalog?: Catalog;
}) {
  const { status, run, busy, notify } = useClient();
  const [editing, setEditing] = useState(false);
  const local = status.email === "local@example.invalid";
  const read = status.reader !== "none";
  const connected = read || status.sender !== "none";
  async function sync() {
    const page = await run<{ added: number }>("sync_mail");
    if (page) notify("Imported " + page.added + " messages");
  }
  return (
    <section className="event stack">
      <h2>Mail connections</h2>
      <p>
        {read
          ? status.reader.toUpperCase() +
            " · " +
            status.sync +
            (status.lastSync ? " · " + date(status.lastSync) : "")
          : "Reading off"}{" "}
        · {status.sender === "none" ? "No sender" : status.sender.toUpperCase()}
      </p>
      {local && (
        <p>
          This inbox is for local testing. Add your email address before
          connecting a mail provider.
        </p>
      )}
      {read && status.historyIncomplete && (
        <p>
          Search covers recent imported messages. Older mail may be missing.
        </p>
      )}
      <div className="line">
        {catalog && !catalog.gmail.connected && (
          <button onClick={() => (local ? addMailbox() : setEditing(true))}>
            <SlidersHorizontal />
            {connected ? "Edit connections" : "Connect mail"}
          </button>
        )}
        {!local &&
          catalog &&
          catalog.providers.some((p) => p.setup === "gmail") && (
            <Gmail gmail={catalog.gmail} />
          )}
        {connected && (
          <button
            disabled={busy}
            onClick={() =>
              run("test_mail", {}, "Connection test passed. No mail sent.")
            }
          >
            Test connection
          </button>
        )}
        {read && (
          <button disabled={busy} onClick={sync}>
            <RefreshCw />
            Sync now
          </button>
        )}
      </div>
      {editing && catalog && (
        <Configure
          providers={catalog.providers}
          close={() => setEditing(false)}
        />
      )}
    </section>
  );
}

function Delivery() {
  const { status, run, busy } = useClient();
  const [confirming, setConfirming] = useState(false);
  return (
    <section className="event stack">
      <h2>Delivery</h2>
      <p>
        {status.live
          ? "Live delivery uses the connected sender."
          : "Local capture keeps submitted messages on this device. No outgoing mail reaches a recipient."}
      </p>
      <div className="line">
        <button
          disabled={busy}
          onClick={() => run("set_pause", { paused: !status.paused })}
        >
          {status.paused ? "Resume submissions" : "Pause submissions"}
        </button>
        {status.live ? (
          <button
            disabled={busy}
            onClick={() =>
              run("set_delivery", { live: false }, "Local capture enabled")
            }
          >
            Use local capture
          </button>
        ) : (
          <button
            disabled={busy || status.sender === "none"}
            onClick={() => setConfirming(true)}
          >
            Enable live delivery
          </button>
        )}
      </div>
      {confirming && (
        <Modal
          title="Enable live delivery"
          onClose={() => setConfirming(false)}
        >
          <form
            className="stack"
            onSubmit={async (e) => {
              e.preventDefault();
              const confirm = new FormData(e.currentTarget).get("confirm");
              if (
                await run(
                  "set_delivery",
                  { live: true, confirm },
                  "Live delivery enabled",
                )
              )
                setConfirming(false);
            }}
          >
            <p>
              Submitting mail will send it to real recipients. Check the
              permissions of each connected client and agent.
            </p>
            <label>
              Type {status.email} to confirm
              <input
                required
                name="confirm"
                type="email"
                autoComplete="off"
                data-autofocus
              />
            </label>
            <button className="primary" disabled={busy}>
              Turn on live delivery
            </button>
          </form>
        </Modal>
      )}
    </section>
  );
}

function Retention() {
  const { status, run, busy } = useClient();
  return (
    <section className="event stack">
      <h2>Local history</h2>
      <p>
        Dispatch removes older messages and activity after the retention period.
        Drafts stay on this device. Mail on the server is unchanged.
      </p>
      <form
        className="line"
        onSubmit={(e) => {
          e.preventDefault();
          const days = Number(new FormData(e.currentTarget).get("days"));
          if (
            days >= status.days ||
            confirm(
              "Remove cached messages and activity older than " +
                days +
                " days now?",
            )
          )
            run("set_retention", { days }, "Retention updated");
        }}
      >
        <label>
          Days to keep
          <input
            key={status.days}
            type="number"
            name="days"
            min={1}
            max={365}
            defaultValue={status.days}
            required
          />
        </label>
        <button disabled={busy}>Save retention</button>
        <button
          type="button"
          disabled={busy}
          onClick={() => {
            if (
              confirm(
                "Clear cached mail for " +
                  status.email +
                  " and pause delivery? Drafts, credentials and contacts will remain.",
              )
            )
              run("purge_cache", {}, "Cached mail removed. Delivery paused.");
          }}
        >
          Clear cached mail
        </button>
      </form>
    </section>
  );
}

export function Settings() {
  const { status, run, report } = useClient();
  const catalog = useProviders();
  const [adding, setAdding] = useState(false);
  return (
    <div className="scroll">
      <div className="content">
        {status.setupRequest && (
          <section className="event stack">
            <h2>Connection requested</h2>
            <p>
              An MCP client requested{" "}
              {status.setupRequest === "ai" ? "an AI" : "a mail"} connection.
              Review the request in Activity before connecting a provider.
            </p>
            <button onClick={() => run("dismiss_setup")}>
              Dismiss request
            </button>
          </section>
        )}
        {location.protocol === "https:" && (
          <button
            className="logout"
            onClick={async () => {
              try {
                await sessionApi("/session/logout", "POST", {});
                location.replace("/");
              } catch (error) {
                report(error);
              }
            }}
          >
            Sign out
          </button>
        )}
        <Accounts adding={adding} setAdding={setAdding} />
        <Connections catalog={catalog} addMailbox={() => setAdding(true)} />
        <AIConnection catalog={catalog} />
        <Delivery />
        <Grants />
        <Retention />
      </div>
    </div>
  );
}
