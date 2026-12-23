import { returningPage } from "./Providers";
import { useCallback, useEffect, useRef, useState } from "react";
import {
  Activity as ActivityIcon,
  AudioLines,
  Feather,
  PanelLeft,
  Inbox as InboxIcon,
  RefreshCw,
  Search,
  Settings2,
  Users,
  X,
  Pause,
  Play,
  ArrowUpRight,
  Mail,
  User,
} from "lucide-react";
import { api, ApiError, action, pairBrowser } from "./api";
import { desktopMounted } from "./desktop";
import {
  Context,
  useClient,
  useRows,
  date,
  Empty,
  Pager,
  FieldSearch,
  type Page,
  type Route,
  type Status,
  type Preview,
  type Contact,
} from "./shared";
import { Modal } from "./Modal";
import { Inbox, Focused } from "./Inbox";
import { Contacts } from "./Contacts";
import { Settings } from "./Settings";
import { Overview, Scheduled, Folders, Tasks } from "./Workspace";
import { LayoutDashboard, CalendarClock, Folder, ListChecks } from "lucide-react";
import { Agent } from "./Agent";
import { TaskLink } from "./Tasks";

const pages = {
  Overview: LayoutDashboard,
  Tasks: ListChecks,
  Scheduled: CalendarClock,
  Folders: Folder,
  Inbox: InboxIcon,
  Contacts: Users,
  Agent: AudioLines,
  Activity: ActivityIcon,
  Settings: Settings2,
};
const views = { Overview, Scheduled, Folders, Tasks, Inbox, Contacts, Agent, Activity, Settings };
const sections = Object.keys(pages) as Page[];

function QuickFind({ close }: { close: () => void }) {
  const { go } = useClient();
  const [query, setQuery] = useState("");
  const threads = useRows<Preview>("search_threads", { query }, !!query);
  const contacts = useRows<Contact>("search_contacts", { query }, !!query);
  function navigate(route: Route) {
    close();
    go(route);
  }
  return (
    <Modal title="Search Dispatch" onClose={close}>
      <div className="stack">
        <input
          type="search"
          aria-label="Search mail and contacts"
          data-autofocus
          maxLength={200}
          value={query}
          onChange={(e) => setQuery(e.target.value)}
          placeholder="Search mail and contacts"
        />
        <div className="results">
          {sections
            .filter((page) => page.toLowerCase().includes(query.toLowerCase()))
            .map((page) => {
              const Icon = pages[page];
              return (
                <button key={page} onClick={() => navigate({ page })}>
                  <Icon />
                  {page}
                </button>
              );
            })}
          {threads?.slice(0, 6).map((row) => (
            <button
              key={row.thread}
              onClick={() => navigate({ page: "Inbox", thread: row.thread })}
            >
              <Mail />
              <span>{row.subject}</span>
            </button>
          ))}
          {contacts?.slice(0, 6).map((c) => (
            <button
              key={c.email}
              onClick={() => navigate({ page: "Contacts", query: c.email })}
            >
              <User />
              <span>
                {c.name} {c.email}
              </span>
            </button>
          ))}
          {query && (
            <button onClick={() => navigate({ page: "Inbox", query })}>
              <Search />
              View all matching threads
            </button>
          )}
        </div>
      </div>
    </Modal>
  );
}

type Event = {
  actor: string;
  action: string;
  at: number;
  detail: string;
  thread?: string;
  task?: string;
};
function Activity() {
  const { go } = useClient();
  const [query, setQuery] = useState("");
  const [offset, setOffset] = useState(0);
  const rows = useRows<Event>("get_activity", { query, offset });
  return (
    <div className="scroll">
      <div className="content">
        <FieldSearch
          label="Filter activity"
          value={query}
          change={(q) => {
            setQuery(q);
            setOffset(0);
          }}
        />
        {!rows?.length && (
          <Empty
            title={
              !rows
                ? "Loading…"
                : query
                  ? "No matching events"
                  : "No activity yet"
            }
          >
            <p>Mailbox actions and delivery outcomes appear here.</p>
          </Empty>
        )}
        {rows?.map((row, i) => (
          <article key={i} className="event">
            <div className="line">
              <b>
                {row.action.charAt(0).toUpperCase() +
                  row.action.slice(1).replaceAll("_", " ")}
              </b>
              <small>{row.actor}</small>
              <time>{date(row.at)}</time>
            </div>
            <div className="line">
              <span>{row.detail}</span>
              {row.task && <TaskLink id={row.task} />}
              {row.thread && (
                <button
                  className="quiet"
                  onClick={() => go({ page: "Inbox", thread: row.thread })}
                >
                  Open thread <ArrowUpRight />
                </button>
              )}
            </div>
          </article>
        ))}
        <Pager offset={offset} count={rows?.length} setOffset={setOffset} />
      </div>
    </div>
  );
}

export default function App() {
  const [focus, setFocus] = useState(["/focus/review","/overview"].includes(location.pathname));
  const [status, setStatus] = useState<Status>();
  const [route, setRoute] = useState<Route>({ page: "Inbox" });
  const [revision, setRevision] = useState(0);
  const [busy, setBusy] = useState(false);
  const [collapsed, setCollapsed] = useState(
    localStorage.getItem("rail") === "compact",
  );
  const [find, setFind] = useState(false);
  const [notice, setNotice] = useState<{ text: string; error?: boolean }>();
  const inflight = useRef(false);
  const serial = useRef(0);
  const report = useCallback((error: unknown) => {
    if (
      location.protocol === "https:" &&
      error instanceof ApiError &&
      error.status === 401
    )
      setStatus(undefined);
    setNotice({
      text: error instanceof Error ? error.message : String(error),
      error: true,
    });
  }, []);
  const notify = (text: string) => setNotice({ text });
  function go(next: Route) {
    setNotice(undefined);
    if (focus) {
      setFocus(false);
      history.replaceState(null, "", "/");
    }
    setRoute(next);
  }
  const refresh = useCallback(async () => {
    const current = ++serial.current;
    const next = await action<Status>(undefined, "get_status");
    if (current === serial.current) {
      setStatus(next);
      setRevision((v) => v + 1);
    }
  }, []);
  useEffect(() => {
    pairBrowser().then(refresh).catch(report);
    const timer = setInterval(() => {
      if (!document.hidden && !inflight.current) refresh().catch(report);
    }, 20000);
    function keys(e: KeyboardEvent) {
      if (
        (e.ctrlKey || e.metaKey) &&
        e.key.toLowerCase() === "k" &&
        !document.querySelector("[role=dialog]")
      ) {
        e.preventDefault();
        setFind(true);
      }
    }
    window.addEventListener("keydown", keys);
    return () => {
      clearInterval(timer);
      window.removeEventListener("keydown", keys);
    };
  }, [refresh, report]);
  useEffect(() => {
    if (!notice || notice.error) return;
    const timer = setTimeout(() => setNotice(undefined), 4500);
    return () => clearTimeout(timer);
  }, [notice]);
  const id = status?.mailboxId;
  const created = useRef<string | undefined>(undefined);
  useEffect(() => {
    if (id) void desktopMounted()?.catch(report);
  }, [id, report]);
  useEffect(() => {
    if (!id) return;
    setRoute(created.current === id ? { page: "Settings", setupMailbox: id } : { page: returningPage() });
    created.current = undefined;
    setFind(false);
  }, [id]);
  async function run<T>(
    op: string,
    input: object = {},
    message?: string,
  ): Promise<T | undefined> {
    if (!id || inflight.current) return;
    inflight.current = true;
    setBusy(true);
    setNotice(undefined);
    try {
      const result = await action<T>(id, op, input);
      if (op === "create_mailbox") created.current = (result as { mailboxId: string }).mailboxId;
      if (message) notify(message);
      await refresh().catch(report);
      return result;
    } catch (error) {
      report(error);
      return;
    } finally {
      inflight.current = false;
      setBusy(false);
    }
  }
  if (!status)
    return (
      <div className="start">
        <img src="/favicon.svg" alt="Dispatch" />
        <h1>{notice?.text || "Opening Dispatch…"}</h1>
        {notice && location.protocol === "https:" ? (
          <form
            className="stack"
            onSubmit={async (e) => {
              e.preventDefault();
              const token = new FormData(e.currentTarget).get("key");
              e.currentTarget.reset();
              try {
                await api("/session", "POST", { token });
                await refresh();
              } catch (error) {
                report(error);
              }
            }}
          >
            <label>
              Owner key
              <input
                type="password"
                name="key"
                autoComplete="current-password"
                required
              />
            </label>
            <button className="primary">Sign in</button>
          </form>
        ) : (
          notice && (
            <p>
              Open the private launch link shown by Dispatch to pair this
              browser.
            </p>
          )
        )}
      </div>
    );
  const View = views[route.page];
  return (
    <Context.Provider
      value={{
        status,
        route,
        go,
        revision,
        run,
        busy,
        report,
        notify,
      }}
      key={id}
    >
      {focus && location.pathname === "/overview" ? <Overview compact key={id}/> : focus ? (
        <Focused expand={(thread) => go({ page: "Inbox", thread })} />
      ) : (
        <div className={"shell " + (collapsed ? "compact-rail" : "")}>
          <aside>
            <button
              className="primary compose"
              title="Compose"
              aria-label="Compose"
              onClick={() => go({ page: "Inbox", compose: true })}
            >
              <Feather />
              <span>Compose</span>
            </button>
            <nav aria-label="Mailbox">
              {sections.map((page) => {
                const Icon = pages[page];
                return (
                  <button
                    key={page}
                    aria-label={page}
                    title={page}
                    aria-current={route.page === page ? "page" : undefined}
                    onClick={() => go({ page })}
                  >
                    <Icon />
                    <span>
                      {page}
                      {page === "Settings" && status.setupRequest ? " •" : ""}
                    </span>
                  </button>
                );
              })}
            </nav>
            <button
              className="account"
              onClick={() => go({ page: "Settings" })}
            >
              <span className="avatar">{status.email[0]}</span>
              <span title={status.email}>{status.email}</span>
            </button>
          </aside>
          <main>
            <header className="bar">
              <div className="brand">
                <img src="/favicon.svg" alt="" />
                Dispatch
              </div>
              <button
                className="icon-button rail-toggle"
                title="Toggle sidebar"
                aria-label="Toggle sidebar"
                aria-expanded={!collapsed}
                onClick={() => {
                  setCollapsed(!collapsed);
                  localStorage.setItem("rail", collapsed ? "full" : "compact");
                }}
              >
                <PanelLeft />
              </button>
              {route.page !== "Inbox" && <h1>{route.page}</h1>}
              <button
                className="finder"
                aria-label="Search Dispatch"
                onClick={() => setFind(true)}
              >
                <Search />
                <span>Search</span>
                <kbd>
                  {navigator.platform.includes("Mac") ? "⌘ K" : "Ctrl K"}
                </kbd>
              </button>
              <button
                className="agent-state quiet"
                onClick={() => go({ page: "Agent" })}
              >
                {status.paused || status.agentPaused
                  ? "Agent paused"
                  : status.enabled
                    ? "Agent running"
                    : "Agent off"}
                {status.enabled && (
                  <span className="text-graphite">
                    {status.autoSend ? "Automatic replies" : "Draft only"}
                  </span>
                )}
              </button>
              <span className="mobile-account">{status.email}</span>
              <span className={"indicator " + (status.live ? "warning" : "")}>
                {status.live ? "Live delivery" : "Local capture"}
              </span>
              <button
                disabled={busy}
                className="quiet"
                onClick={() => run("set_pause", { paused: !status.paused })}
                title={
                  status.paused ? "Resume submissions" : "Pause submissions"
                }
              >
                {status.paused ? (
                  <>
                    <Play />
                    Paused
                  </>
                ) : (
                  <>
                    <Pause />
                    Pause
                  </>
                )}
              </button>
              <button
                disabled={busy}
                className="icon-button"
                aria-label="Refresh mailbox"
                title="Refresh mailbox"
                onClick={() => {
                  setNotice(undefined);
                  refresh().catch(report);
                }}
              >
                <RefreshCw className={busy ? "spin" : ""} />
              </button>
            </header>
            <View key={JSON.stringify(route)} />
          </main>
        </div>
      )}
      {find && <QuickFind close={() => setFind(false)} />}
      {notice && (
        <div
          className={"notice " + (notice.error ? "warn" : "")}
          role={notice.error ? "alert" : "status"}
        >
          {notice.text}
          <button
            aria-label="Dismiss"
            className="icon-button"
            onClick={() => setNotice(undefined)}
          >
            <X />
          </button>
        </div>
      )}
    </Context.Provider>
  );
}
