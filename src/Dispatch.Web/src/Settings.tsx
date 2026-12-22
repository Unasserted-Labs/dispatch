import { api as sessionApi } from "./api";
import {
  AIConnection,
  useProviders,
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
                  "Choose a provider to finish setup.",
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
              Continue to providers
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

const presets = {
  Gmail: {
    incoming: "imap.gmail.com", outgoing: "smtp.gmail.com",
    sent: "[Gmail]/Sent Mail", page: "https://myaccount.google.com/apppasswords",
    instructions: "Turn on 2-Step Verification in your Google account. Create an app password named Dispatch. If Google hides this option, your account may not support app passwords.",
  },
  Yahoo: {
    incoming: "imap.mail.yahoo.com", outgoing: "smtp.mail.yahoo.com",
    sent: "Sent", page: "https://login.yahoo.com/account/security",
    instructions: "Open Yahoo Account Security. Choose Generate app password and name it Dispatch.",
  },
};

type Choice = keyof typeof presets | "Custom" | "Outlook";

function Setup({ close, providers }: DialogProps & { providers: Adapter[] }) {
  const { status, busy, run } = useClient();
  const [choice, choose] = useState<Choice>();
  const [done, finish] = useState(false);
  const [failed, fail] = useState(false);
  const back = () => { choose(undefined); fail(false); };
  if (!choice)
    return (
      <Modal title="Choose your email provider" subtitle={status.email} onClose={close}>
        <div className="stack">
          {(["Gmail", "Yahoo", "Custom", "Outlook"] as const).map(name => (
            <button key={name} onClick={() => choose(name)}>
              {name === "Custom" ? "Custom IMAP / SMTP" : name === "Outlook" ? "Outlook.com · compatibility" : name}
            </button>
          ))}
          <p>Choose Custom for separate credentials, a single connection or your own server.</p>
        </div>
      </Modal>
    );
  if (choice === "Custom") return <Configure providers={providers} close={close} back={back} />;
  if (choice === "Outlook")
    return (
      <Modal title="Outlook.com" subtitle={status.email} onClose={close}>
        <div className="stack">
          <p>Outlook.com requires Microsoft sign-in, which Dispatch does not support yet. An Outlook.com password won’t work here.</p>
          <p>If you use Outlook to read a different provider’s mail, choose that provider instead.</p>
          <button onClick={back}>Back to providers</button>
        </div>
      </Modal>
    );
  const preset = presets[choice];
  return (
    <Modal title={done ? choice + " connected" : "Connect " + choice} subtitle={status.email} onClose={close}>
      {done ? (
        <div className="stack">
          <p>Incoming and outgoing logins passed. Local capture is on. Nothing was sent.</p>
          <button className="primary" disabled={busy} onClick={async () => {
            if (await run("sync_mail", {}, "Mailbox synced")) close();
          }}>Sync now</button>
          <button onClick={close}>Later</button>
        </div>
      ) : (
        <form className="stack" autoComplete="off" onSubmit={async e => {
          e.preventDefault();
          const form = e.currentTarget;
          const password = String(new FormData(form).get("appPassword") || "").replace(/\s/g, "");
          if (!password) return;
          fail(false);
          const auth = { username: status.email, password };
          const saved = await run("configure_mail", {
            reader: "imap", sender: "smtp", verify: true,
            imap: { ...auth, host: preset.incoming, port: 993, sentFolder: preset.sent },
            smtp: { ...auth, host: preset.outgoing, port: 465 },
          });
          form.reset();
          if (saved) finish(true);
          else fail(true);
        }}>
          <p>1. {preset.instructions}</p>
          <p>Open this address in your browser for {status.email}</p>
          {window.frameDesktop ? <input aria-label="App password address" readOnly value={preset.page} onFocus={e => e.currentTarget.select()} /> : <a href={preset.page} target="_blank" rel="noopener noreferrer">{preset.page}</a>}
          <label>2. Paste the app password, never your account password
            <input name="appPassword" type="password" required autoComplete="new-password" maxLength={256} />
          </label>
          <p>Tests {preset.incoming} and {preset.outgoing} over TLS without sending mail.</p>
          <p>Saving replaces both connections, resets sync, revokes MCP grants and disables automation and live delivery.</p>
          {failed && <p role="alert">Couldn’t connect. Check the address, network and app password before retrying.</p>}
          <div className="line">
            <button type="button" disabled={busy} onClick={back}>Back</button>
            <button className="primary" disabled={busy}>{busy ? "Testing…" : "Test and connect"}</button>
          </div>
        </form>
      )}
    </Modal>
  );
}

function Configure({
  back,
  close,
  providers,
}: DialogProps & { providers: Adapter[]; back: () => void }) {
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
        <button type="button" disabled={busy} onClick={back}>Back</button>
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
  const { status, run, busy, notify, route } = useClient();
  const [editing, setEditing] = useState(route.setupMailbox === status.mailboxId);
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
        {catalog && (
          <button onClick={() => (local ? addMailbox() : setEditing(true))}>
            <SlidersHorizontal />
            {connected ? "Edit connections" : "Connect mail"}
          </button>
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
        <Setup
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
