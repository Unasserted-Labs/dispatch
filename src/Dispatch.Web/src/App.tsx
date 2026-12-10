import { useCallback, useEffect, useRef, useState } from "react";
import {
  ArrowUpRight,
  Check,
  ChevronRight,
  CircleAlert,
  Inbox,
  Layers,
  Mail,
  Megaphone,
  Menu,
  Plus,
  RefreshCw,
  Send,
  Settings as SettingsIcon,
  ShieldCheck,
  Users,
  X,
} from "lucide-react";
import { Badge, Button } from "@unasserted/ui";
import { action, api, ApiError, pairBrowser } from "./api";
import { AppContext } from "./context";
import { Dialogs } from "./Dialogs";
import { ContactsView, GroupsView } from "./People";
import { ApprovalsView, CampaignsView, OutboxView } from "./Campaigns";
import { InboxView } from "./Inbox";
import { SettingsView } from "./Settings";
import type {
  DialogState,
  Page,
  Settings,
  Workspace,
  WorkspaceHeader,
} from "./types";

const navigation = [
  { name: "Inbox", icon: Inbox },
  { name: "Approvals", icon: ShieldCheck },
  { name: "Contacts", icon: Users },
  { name: "Groups", icon: Layers },
  { name: "Campaigns", icon: Megaphone },
  { name: "Outbox", icon: Send },
] as const;
const descriptions: Record<Page, string> = {
  Inbox: "Conversations, with the relationship in view.",
  Approvals: "Review the message. Keep the final say.",
  Contacts: "The people behind your correspondence.",
  Groups: "A reusable audience for your next campaign.",
  Campaigns: "Prepare together. Dispatch when you’re ready.",
  Outbox: "Approved messages, from release to delivery.",
  Settings: "Your workspace, accounts, and agent connections.",
};

export default function App() {
  const [workspaces, setWorkspaces] = useState<WorkspaceHeader[]>([]);
  const [workspace, setWorkspace] = useState<Workspace | null>(null);
  const [settings, setSettings] = useState<Settings | null>(null);
  const [workspaceId, setWorkspaceId] = useState("");
  const selected = useRef("");
  const [page, setPage] = useState<Page>("Inbox");
  const [dialog, setDialog] = useState<DialogState | null>(null);
  const [busy, setBusy] = useState(false);
  const [booting, setBooting] = useState(true);
  const [bootError, setBootError] = useState("");
  const [needsPairing, setNeedsPairing] = useState(false);
  const [mobileNav, setMobileNav] = useState(false);
  const [notice, setNotice] = useState<{ text: string; error: boolean } | null>(
    null,
  );
  const [campaignFilter, setCampaignFilter] = useState("");
  const refresh = useCallback(async () => {
    const id = selected.current;
    const [headers, config, state] = await Promise.all([
      api<WorkspaceHeader[]>("/api/workspaces"),
      api<Settings>("/api/settings"),
      id ? action<Workspace>(id, "snapshot") : Promise.resolve(null),
    ]);
    if (selected.current !== id) return;
    setWorkspaces(headers);
    setSettings(config);
    if (state)
      setWorkspace((previous) =>
        !previous ||
        previous.id !== state.id ||
        state.revision >= previous.revision
          ? state
          : previous,
      );
  }, []);
  const selectWorkspace = useCallback((id: string) => {
    selected.current = id;
    setWorkspaceId(id);
    setWorkspace(null);
    setDialog(null);
    setCampaignFilter("");
    setMobileNav(false);
    try {
      localStorage.setItem("dispatch.workspace", id);
    } catch {
      /* Use current session. */
    }
  }, []);
  async function initialize() {
    setBooting(true);
    setBootError("");
    try {
      await pairBrowser();
      const [headers, config] = await Promise.all([
        api<WorkspaceHeader[]>("/api/workspaces"),
        api<Settings>("/api/settings"),
      ]);
      let saved = "";
      try {
        saved = localStorage.getItem("dispatch.workspace") || "";
      } catch {
        /* Use first workspace. */
      }
      const id = headers.find((w) => w.id === saved)?.id || headers[0]?.id;
      if (!id)
        throw new Error(
          "No workspace is available. Restart DISPATCH to initialize one.",
        );
      setWorkspaces(headers);
      setSettings(config);
      selected.current = id;
      setWorkspaceId(id);
      setWorkspace(await action<Workspace>(id, "snapshot"));
      setNeedsPairing(false);
    } catch (error) {
      setBootError(
        error instanceof Error
          ? error.message
          : "Could not connect to DISPATCH.",
      );
      setNeedsPairing(error instanceof ApiError && error.status === 401);
    } finally {
      setBooting(false);
    }
  }
  useEffect(() => {
    void initialize();
  }, []);
  useEffect(() => {
    if (!workspaceId) return;
    void refresh().catch((error) =>
      setNotice({
        text:
          error instanceof Error
            ? error.message
            : "Could not refresh the workspace.",
        error: true,
      }),
    );
  }, [workspaceId, refresh]);
  useEffect(() => {
    if (!workspaceId) return;
    let inFlight = false;
    const timer = window.setInterval(() => {
      if (document.visibilityState !== "visible" || inFlight) return;
      inFlight = true;
      void refresh()
        .catch((error) =>
          setNotice({
            text:
              error instanceof Error
                ? error.message
                : "Connection interrupted. Check that DISPATCH is running.",
            error: true,
          }),
        )
        .finally(() => {
          inFlight = false;
        });
    }, 5000);
    return () => clearInterval(timer);
  }, [workspaceId, refresh]);
  useEffect(() => {
    if (!notice || notice.error) return;
    const timer = window.setTimeout(() => setNotice(null), 6500);
    return () => clearTimeout(timer);
  }, [notice]);
  async function run<T>(
    task: () => Promise<T>,
    success?: string,
  ): Promise<T | undefined> {
    setBusy(true);
    try {
      const result = await task();
      if (success) setNotice({ text: success, error: false });
      return result;
    } catch (error) {
      setNotice({
        text: error instanceof Error ? error.message : "The operation failed.",
        error: true,
      });
      return undefined;
    } finally {
      setBusy(false);
    }
  }
  const mutate = <T,>(
    operation: string,
    input: unknown = {},
    success?: string,
  ) =>
    run(async () => {
      const result = await action<T>(selected.current, operation, input);
      await refresh();
      return result;
    }, success);
  const go = (next: Page) => {
    setPage(next);
    setMobileNav(false);
  };
  const reviewCampaign = (id: string) => {
    setCampaignFilter(id);
    go("Approvals");
  };
  if (booting || (!bootError && (!workspace || !settings)))
    return (
      <div className="startup">
        <div className="app-mark">
          <Mail size={23} />
        </div>
        <h1>DISPATCH</h1>
        <p role="status">Opening your workspace…</p>
      </div>
    );
  if (bootError || !workspace || !settings)
    return (
      <div className="startup">
        <div className="app-mark">
          <Mail size={23} />
        </div>
        <h1>
          {needsPairing
            ? "Open your private launch link"
            : "Connect to DISPATCH"}
        </h1>
        <p>{bootError}</p>
        <div className="inline-note">
          Start the DISPATCH application and use the browser it opens. If it
          cannot open a browser, use the private link in{" "}
          <code>owner-launch.txt</code> in your DISPATCH data folder.
        </div>
        <Button onClick={() => void initialize()}>
          <RefreshCw />
          Try again
        </Button>
      </div>
    );
  const reviewCount = workspace.drafts.filter(
    (d) => d.state === "Draft",
  ).length;
  const heldCount = workspace.drafts.filter(
    (d) => d.state === "Approved",
  ).length;
  const queuedCount = workspace.deliveries.filter(
    (d) => d.state === "Queued" || d.state === "Sending",
  ).length;
  const capture = settings.mail.mode.startsWith("Capture");
  return (
    <AppContext.Provider
      value={{
        workspace,
        settings,
        workspaces,
        busy,
        run,
        mutate,
        refresh,
        selectWorkspace,
      }}
    >
      <div className="app-shell">
        {mobileNav && (
          <button
            className="sidebar-scrim"
            aria-label="Close navigation"
            onClick={() => setMobileNav(false)}
          />
        )}
        <aside className={`sidebar ${mobileNav ? "open" : ""}`}>
          <a
            className="brand"
            href="#"
            onClick={(e) => {
              e.preventDefault();
              go("Inbox");
            }}
          >
            <span className="brand-mark">
              <Mail size={21} strokeWidth={1.5} />
            </span>
            <span>
              DISPATCH<small>UNASSERTED LABS</small>
            </span>
          </a>
          <div className="workspace-picker">
            <label htmlFor="workspace-select">Workspace</label>
            <div>
              <select
                id="workspace-select"
                value={workspace.id}
                onChange={(e) => selectWorkspace(e.target.value)}
                disabled={busy}
              >
                {workspaces.map((w) => (
                  <option key={w.id} value={w.id}>
                    {w.name}
                  </option>
                ))}
              </select>
              <Button
                className="icon-button"
                variant="ghost"
                title="New workspace"
                aria-label="New workspace"
                onClick={() => setDialog({ kind: "workspace" })}
              >
                <Plus size={17} />
              </Button>
            </div>
          </div>
          <Button
            className="compose-button"
            onClick={() => setDialog({ kind: "draft" })}
            disabled={!workspace.contacts.length}
          >
            <Plus />
            New message
          </Button>
          <nav aria-label="Main navigation">
            {navigation.map((item) => {
              const count =
                item.name === "Approvals"
                  ? reviewCount
                  : item.name === "Outbox"
                    ? queuedCount
                    : item.name === "Inbox"
                      ? workspace.quarantine.length
                      : 0;
              return (
                <button
                  key={item.name}
                  className={`nav-item ${page === item.name ? "active" : ""}`}
                  aria-current={page === item.name ? "page" : undefined}
                  onClick={() => {
                    if (item.name === "Approvals") setCampaignFilter("");
                    go(item.name);
                  }}
                >
                  <item.icon size={18} strokeWidth={1.6} />
                  <span>{item.name}</span>
                  {count > 0 && <span className="nav-count">{count}</span>}
                </button>
              );
            })}
          </nav>
          <div className="sidebar-bottom">
            <div className="sidebar-summary">
              <span>{reviewCount} awaiting review</span>
              <span>{heldCount} approved & held</span>
            </div>
            <button
              className={`nav-item ${page === "Settings" ? "active" : ""}`}
              aria-current={page === "Settings" ? "page" : undefined}
              onClick={() => go("Settings")}
            >
              <SettingsIcon size={18} strokeWidth={1.6} />
              <span>Settings</span>
            </button>
            <a
              className="project-link"
              href="https://github.com/Unasserted-Labs/dispatch"
              target="_blank"
              rel="noreferrer"
            >
              DISPATCH v0.1.0
              <ArrowUpRight size={13} />
            </a>
          </div>
        </aside>
        <main className="main-panel">
          <div className="topbar">
            <div className="breadcrumb">
              <Button
                className="icon-button mobile-menu"
                variant="ghost"
                aria-label="Open navigation"
                onClick={() => setMobileNav(true)}
              >
                <Menu size={19} />
              </Button>
              <span>{workspace.name}</span>
              <ChevronRight size={13} />
              <strong>{page}</strong>
            </div>
            <div className="topbar-actions">
              <Badge tone={capture ? "neutral" : "warning"}>
                {capture ? "Local capture" : "Live email"}
              </Badge>
              <Button
                className="icon-button"
                variant="ghost"
                disabled={busy}
                aria-label="Refresh workspace"
                title="Refresh workspace"
                onClick={() => void run(refresh)}
              >
                <RefreshCw size={15} className={busy ? "rotating" : ""} />
              </Button>
            </div>
          </div>
          {notice && (
            <div
              className={`notice ${notice.error ? "error" : ""}`}
              role={notice.error ? "alert" : "status"}
            >
              {notice.error ? <CircleAlert size={17} /> : <Check size={17} />}
              <span>{notice.text}</span>
              <Button
                variant="ghost"
                className="icon-button"
                aria-label="Dismiss notification"
                onClick={() => setNotice(null)}
              >
                <X size={16} />
              </Button>
            </div>
          )}
          <header className="page-header">
            <div>
              <p className="eyebrow">YOUR COMMUNICATIONS WORKSPACE</p>
              <h1>{page}</h1>
              <p>{descriptions[page]}</p>
            </div>
            <div className="page-actions">
              {page === "Contacts" && (
                <Button
                  variant="primary"
                  onClick={() => setDialog({ kind: "contact" })}
                >
                  <Plus />
                  Add contact
                </Button>
              )}
              {page === "Groups" && (
                <Button
                  variant="primary"
                  onClick={() => setDialog({ kind: "group" })}
                >
                  <Plus />
                  New group
                </Button>
              )}
              {page === "Campaigns" && (
                <Button
                  variant="primary"
                  disabled={!workspace.groups.length}
                  onClick={() => setDialog({ kind: "campaign" })}
                >
                  <Plus />
                  New campaign
                </Button>
              )}
              {page === "Inbox" && capture && (
                <Button onClick={() => setDialog({ kind: "simulate" })}>
                  Test incoming
                </Button>
              )}
            </div>
          </header>
          <div className={`page-body page-${page.toLowerCase()}`}>
            {page === "Inbox" && <InboxView open={setDialog} navigate={go} />}
            {page === "Approvals" && (
              <ApprovalsView
                open={setDialog}
                campaignFilter={campaignFilter}
                setCampaignFilter={setCampaignFilter}
              />
            )}
            {page === "Contacts" && <ContactsView open={setDialog} />}
            {page === "Groups" && <GroupsView open={setDialog} />}
            {page === "Campaigns" && (
              <CampaignsView
                open={setDialog}
                review={reviewCampaign}
                navigate={go}
              />
            )}
            {page === "Outbox" && <OutboxView open={setDialog} />}
            {page === "Settings" && <SettingsView open={setDialog} />}
          </div>
          <footer className="statusbar">
            <span className="status-indicator" />
            <span>
              {capture
                ? "Messages stay on this computer"
                : `Sending from ${settings.mail.from}`}
            </span>
            <span className="status-spacer" />
            <span>
              {settings.mail.receiveEnabled
                ? "Inbox monitoring enabled"
                : "Inbox monitoring off"}
            </span>
          </footer>
        </main>
        {dialog && (
          <Dialogs
            key={`${workspace.id}:${dialog.kind}:${"draft" in dialog ? dialog.draft?.id || "new" : "contact" in dialog ? dialog.contact?.id || "new" : "group" in dialog ? dialog.group?.id || "new" : "new"}`}
            dialog={dialog}
            onClose={() => setDialog(null)}
          />
        )}
      </div>
    </AppContext.Provider>
  );
}
