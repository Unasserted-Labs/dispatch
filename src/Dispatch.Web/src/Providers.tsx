import { useEffect, useState } from "react";
import { action } from "./api";
import { Modal } from "./Modal";
import { useClient } from "./shared";

export type Adapter = {
  id: string;
  label: string;
  kind: "reader" | "sender" | "ai";
  setup: "server" | "gmail" | "chatgpt" | "key" | "local";
  remote: boolean;
};
type Model = { id: string; name: string };
export type Catalog = {
  gmail: { connected: boolean; canSend: boolean };
  chatGpt: {
    connected: boolean;
    planEnabled: boolean;
    email?: string;
    expiresAt?: string;
    detail: string;
  };
  ai: string;
  model: string;
  providers: Adapter[];
};

export function useProviders() {
  const {
    status: { mailboxId },
    revision,
    report,
  } = useClient();
  const [catalog, setCatalog] = useState<Catalog>();
  useEffect(() => {
    let active = true;
    action<Catalog>(mailboxId, "get_providers")
      .then((value) => {
        if (active) setCatalog(value);
      })
      .catch((error) => {
        if (active) report(error);
      });
    return () => {
      active = false;
    };
  }, [mailboxId, revision, report]);
  return catalog;
}

const returnKey = "dispatch.mailbox.oauth";
// Only a navigation hint is stored. Tokens and the OAuth state stay with the local owner process.
export function returningPage() {
  try {
    const page = sessionStorage.getItem(returnKey);
    sessionStorage.removeItem(returnKey);
    if (page === "Settings" || page === "Agent") return page;
  } catch {
    /* Browser storage is optional. */
  }
  return "Inbox";
}

function BrowserSetup({ provider, close }: { provider: string; close: () => void }) {
  return (
    <Modal title={`Connect ${provider} in your browser`} onClose={close}>
      <div className="stack">
        <p>
          Keep Dispatch running. On this computer, open the private link in
          {" "}<code>DispatchMailboxV1/owner-launch.txt</code> in your browser.
          The file is in your Dispatch data folder. Never share this link.
        </p>
        <p>
          Already used the link? Visit <code>{location.origin}</code> in the
          paired browser. If you lost that session, quit Dispatch from the tray
          and restart it to create a new link.
        </p>
        <p>
          In the browser, open <strong>{provider === "Gmail" ? "Settings" : "Agent"}</strong>{" "}
          and start {provider} sign-in there. Finish in that same browser, then
          return here and refresh.
        </p>
        <button className="primary" data-autofocus onClick={close}>
          Got it
        </button>
      </div>
    </Modal>
  );
}

function useSignIn() {
  const { run, report, route } = useClient();
  const [provider, setProvider] = useState<string>();
  async function start(method: "chatgpt_start" | "gmail_start", input: object) {
    // The HTTP-only OAuth state cookie must be set in the browser handling the callback.
    if (window.frameDesktop) {
      setProvider(method === "gmail_start" ? "Gmail" : "ChatGPT");
      return;
    }
    const result = await run<{ url: string }>(method, input);
    if (!result) return;
    const issuer =
      method === "chatgpt_start"
        ? "https://auth.openai.com"
        : "https://accounts.google.com";
    const url = new URL(result.url);
    if (url.origin !== issuer) {
      report("Unexpected sign-in host.");
      return;
    }
    try {
      sessionStorage.setItem(returnKey, route.page);
    } catch {
      /* Return to Inbox instead. */
    }
    location.assign(url.href);
  }
  return {
    start,
    browserSetup: provider && (
      <BrowserSetup provider={provider} close={() => setProvider(undefined)} />
    ),
  };
}

export function Gmail({ gmail }: { gmail: Catalog["gmail"] }) {
  const { status, busy, run } = useClient();
  const [show, setShow] = useState(false);
  const { start, browserSetup } = useSignIn();
  const send = gmail.connected && !gmail.canSend;
  const title = send
    ? "Add Gmail sending"
    : gmail.connected
      ? "Reconnect Gmail"
      : "Connect Gmail";
  return (
    <>
      <button
        disabled={busy}
        onClick={() => {
          if (window.frameDesktop) void start("gmail_start", {});
          else setShow(true);
        }}
      >
        {title}
      </button>
      {browserSetup}
      {gmail.connected && (
        <button
          disabled={busy}
          onClick={() => {
            if (
              confirm(
                "Disconnect Gmail for " +
                  status.email +
                  " and remove its local authorization?",
              )
            )
              run("gmail_disconnect", {}, "Gmail disconnected");
          }}
        >
          Disconnect Gmail
        </button>
      )}
      {show && (
        <Modal
          title={title}
          subtitle={status.email}
          onClose={() => setShow(false)}
        >
          <form
            className="stack"
            autoComplete="off"
            onSubmit={(e) => {
              e.preventDefault();
              const data = new FormData(e.currentTarget);
              void start("gmail_start", {
                clientId: data.get("clientId") || "",
                clientSecret: data.get("clientSecret") || "",
                send: gmail.connected,
                consent: true,
              });
            }}
          >
            {!gmail.connected && (
              <>
                <p>
                  Enable the Gmail API in Google Cloud and create a Desktop app
                  OAuth client. Use your own test account during development.
                </p>
                <label>
                  Google client ID
                  <input
                    required
                    name="clientId"
                    data-autofocus
                    spellCheck={false}
                  />
                </label>
                <label>
                  Google client secret
                  <input
                    required
                    type="password"
                    name="clientSecret"
                    autoComplete="new-password"
                  />
                </label>
              </>
            )}
            <p>
              {gmail.connected
                ? "Google will request read and send access. Live delivery stays off until you enable it separately."
                : "Dispatch will request read access to cache recent Inbox and Sent conversations locally. You can add sending later."}
            </p>
            <p>
              Use the matching Google account. Connecting replaces mail
              settings, resets automation and revokes existing MCP grants.
              Review AI and client permissions before sharing mail.
            </p>
            <label>
              <input type="checkbox" required />
              {gmail.connected
                ? "Allow Gmail reading and sending"
                : "Allow Gmail reading and local storage"}
            </label>
            <button disabled={busy} className="primary">
              Continue to Google
            </button>
          </form>
        </Modal>
      )}
    </>
  );
}

function Usage() {
  return (
    <a
      href="https://chatgpt.com/settings/usage"
      target="_blank"
      rel="noreferrer"
    >
      Manage usage
    </a>
  );
}

function FirstPlanUse({ enabled }: { enabled: boolean }) {
  const { status } = useClient();
  const key = "dispatch.mailbox.plan-seen." + status.mailboxId;
  const [show, setShow] = useState(false);
  useEffect(() => {
    if (!enabled) return;
    try {
      if (localStorage.getItem(key)) return;
    } catch {
      /* Show the notice when preferences are unavailable. */
    }
    setShow(true);
  }, [enabled, key]);
  function dismiss() {
    setShow(false);
    try {
      localStorage.setItem(key, "1");
    } catch {
      /* Browser storage is optional. */
    }
  }
  return (
    show && (
      <Modal title="ChatGPT plan connected" onClose={dismiss}>
        <div className="stack">
          <p>
            When you choose ChatGPT, eligible AI requests use your plan or
            credits. Review limits in ChatGPT settings.
          </p>
          <Usage />
          <button className="primary" data-autofocus onClick={dismiss}>
            Got it
          </button>
        </div>
      </Modal>
    )
  );
}

function AiSetup({
  adapter,
  catalog,
  close,
}: {
  adapter: Adapter;
  catalog: Catalog;
  close: () => void;
}) {
  const { run, busy, status } = useClient();
  const plan = adapter.setup === "chatgpt";
  const models = usePlanModels(plan && catalog.chatGpt.planEnabled);
  const initial = adapter.id === catalog.ai ? catalog.model : "";
  return (
    <Modal
      title={"Connect " + adapter.label}
      subtitle={status.email}
      onClose={close}
    >
      <form
        className="stack"
        autoComplete="off"
        onSubmit={async (e) => {
          e.preventDefault();
          const data = new FormData(e.currentTarget);
          const saved = await run(
            "configure_ai",
            {
              ai: adapter.id,
              model: data.get("model"),
              apiKey: data.get("key") || undefined,
              consent: true,
            },
            "AI connected. Automation is off.",
          );
          if (saved) close();
        }}
      >
        {plan ? (
          <>
            <p>
              Using ChatGPT plan · <Usage />
            </p>
            <label>
              Model
              <select
                name="model"
                key={models?.length}
                required
                defaultValue={initial}
                data-autofocus
              >
                <option value="">
                  {models === undefined
                    ? "Loading models…"
                    : models.length
                      ? "Choose a model"
                      : "No eligible models"}
                </option>
                {models?.map((model) => (
                  <option key={model.id} value={model.id}>
                    {model.name}
                  </option>
                ))}
              </select>
            </label>
          </>
        ) : (
          <>
            <label>
              API key
              <input
                name="key"
                type="password"
                autoComplete="new-password"
                required
                data-autofocus
              />
            </label>
            <label>
              Model ID
              <input
                name="model"
                required
                defaultValue={initial}
                spellCheck={false}
              />
            </label>
            <p>Requests use this provider’s API billing.</p>
          </>
        )}
        <p>
          Previews and automated tasks may send the latest message, its subject,
          your task and saved instructions to {adapter.label}. MCP access is
          separate. Dispatch never switches billing methods automatically.
        </p>
        <p>
          Connecting replaces the current model and turns automation off. Save
          the automation settings again to resume.
        </p>
        <label>
          <input required type="checkbox" />
          {plan
            ? "Allow content sharing and ChatGPT plan usage"
            : "Allow content sharing and API billing"}
        </label>
        <button
          disabled={busy || (plan && !models?.length)}
          className="primary"
        >
          Save AI connection
        </button>
      </form>
    </Modal>
  );
}

// Fetch an account-specific model list only while the user is selecting a model.
function usePlanModels(enabled: boolean) {
  const { status, report } = useClient();
  const [models, setModels] = useState<Model[]>();
  useEffect(() => {
    if (!enabled) return;
    let active = true;
    action<Model[]>(status.mailboxId, "chatgpt_models")
      .then((options) => {
        if (active) setModels(options);
      })
      .catch((error) => {
        if (active) {
          report(error);
          setModels([]);
        }
      });
    return () => {
      active = false;
    };
  }, [enabled, status.mailboxId, report]);
  return models;
}

export function AIConnection({ catalog }: { catalog?: Catalog }) {
  const { run, busy } = useClient();
  const [setup, setSetup] = useState<Adapter>();
  const { start, browserSetup } = useSignIn();
  if (!catalog)
    return (
      <section className="event stack">
        <h2>AI connection</h2>
        <p>Loading providers…</p>
      </section>
    );
  const providers = catalog.providers.filter((p) => p.kind === "ai");
  const active = providers.find((p) => p.id === catalog.ai);
  const account = catalog.chatGpt;
  const plan = providers.find((p) => p.setup === "chatgpt");
  return (
    <section className="event stack">
      <div className="line">
        <h2>AI connection</h2>
        <span className="pill">
          {active
            ? active.label + (catalog.model ? " · " + catalog.model : "")
            : "Disconnected"}
        </span>
      </div>
      {active?.remote && (
        <p>
          Testing uses a sample prompt and may consume plan credits or API
          funds.
        </p>
      )}
      {active && (
        <div className="line">
          <button
            disabled={busy}
            onClick={() => run("test_ai", {}, "AI connection test passed")}
          >
            Test AI connection
          </button>
          <button
            disabled={busy}
            onClick={() =>
              run("configure_ai", { ai: "off" }, "Agent disconnected")
            }
          >
            Disconnect AI
          </button>
        </div>
      )}
      <p>
        Scripted AI uses local preset replies. API keys and ChatGPT plans are
        separate billing choices.
      </p>
      <div className="line">
        {providers
          .filter((p) => p.setup === "local" && p.id !== catalog.ai)
          .map((p) => (
            <button
              key={p.id}
              disabled={busy}
              onClick={() =>
                run("configure_ai", { ai: p.id }, p.label + " connected")
              }
            >
              {p.id === "scripted"
                ? "Connect scripted AI"
                : "Connect " + p.label}
            </button>
          ))}
        {providers
          .filter((p) => p.setup === "key")
          .map((p) => (
            <button key={p.id} onClick={() => setSetup(p)}>
              {p.id === catalog.ai ? "Change " : "Connect "}
              {p.label}
            </button>
          ))}
        {plan && (!account.connected || !account.planEnabled) && (
          <button
            className="chatgpt"
            disabled={busy}
            onClick={() => start("chatgpt_start", { switchAccount: false })}
          >
            Continue with ChatGPT
          </button>
        )}
      </div>
      {plan && account.connected && (
        <>
          <div className="line">
            <b>{account.email || "ChatGPT account"}</b>
            {active?.setup === "chatgpt" && <span>Using ChatGPT plan</span>}
            <Usage />
          </div>
          <p>{account.detail}</p>
          {account.expiresAt && (
            <small>
              Access token expiry ·{" "}
              {new Date(account.expiresAt).toLocaleString()}
            </small>
          )}
          <div className="line">
            {account.planEnabled ? (
              <button onClick={() => setSetup(plan)}>
                Choose ChatGPT model
              </button>
            ) : (
              <span className="warning">Plan access unavailable</span>
            )}
            <button
              disabled={busy}
              onClick={() => start("chatgpt_start", { switchAccount: true })}
            >
              Switch account
            </button>
            <button
              disabled={busy}
              onClick={() =>
                run("chatgpt_disconnect", {}, "Signed out of ChatGPT")
              }
            >
              Sign out of ChatGPT
            </button>
          </div>
        </>
      )}
      {browserSetup}
      <FirstPlanUse enabled={account.planEnabled} />
      {setup && (
        <AiSetup
          adapter={setup}
          close={() => setSetup(undefined)}
          catalog={catalog}
        />
      )}
    </section>
  );
}
