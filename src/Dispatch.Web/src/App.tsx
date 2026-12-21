import { useCallback, useEffect, useRef, useState } from "react";
import type { CSSProperties } from "react";
import {
  ArrowUpRight,
  Activity,
  Search,
  PanelsTopLeft,
  Box,
  Plug,
  Check,
  ChevronDown,
  CircleAlert,
  Inbox,
  LoaderCircle,
  Mail,
  Megaphone,
  Menu,
  PanelLeftClose,
  PanelLeftOpen,
  Plus,
  RefreshCw,
  Settings2,
  Users,
  X,
} from "lucide-react";
import { Button } from "@unasserted/ui";
import { action, api, ApiError, pairBrowser } from "./api";
import { Overview, ActivityView } from "./WorkspaceOverview";
import { QuickFind, type Destination } from "./QuickFind";
import { AppContext } from "./context";
import { Dialogs } from "./Dialogs";
import { ProductsView, AnalyticsView } from "./Outreach";
import { ContactsView } from "./People";
import { CampaignsView } from "./Campaigns";
import { InboxView } from "./Inbox";
import { GlobalSettings } from "./GlobalSettings";
import { WorkspacesDialog } from "./Workspaces";
import { WorkspaceFolders } from "./WorkspaceFolders";
import { ResizeHandle, useWorkspaceLayout } from "./WorkspaceLayout";
import type {
  DialogState,
  Page,
  Settings,
  Workspace,
  WorkspaceHeader,
} from "./types";

const navigation = [
  { name: "Overview", icon: PanelsTopLeft },
  { name: "Campaigns", icon: Megaphone },
  { name: "Contacts", icon: Users },
  { name: "Inbox", icon: Inbox },
  { name: "Products", icon: Box },
  { name: "Activity", icon: Activity },
] as const;
function DispatchMark() {
  return (
    <span className="atlas-mark" aria-hidden="true">
      <Mail size={25} strokeWidth={1.6} />
    </span>
  );
}

export default function App() {
  const [workspaces, setWorkspaces] = useState<WorkspaceHeader[]>([]);
  const [workspace, setWorkspace] = useState<Workspace | null>(null);
  const [settings, setSettings] = useState<Settings | null>(null);
  const [workspaceId, setWorkspaceId] = useState("");
  const selected = useRef("");
  const [page, setPage] = useState<Page>("Overview");
  const [jump, setJump] = useState<Destination>();
  const [searching, setSearching] = useState(false);
  const [visit, setVisit] = useState(0);
  useEffect(() => {
    function shortcut(e: KeyboardEvent) {
      if (e.key === "Escape" && !document.querySelector("[role=dialog]"))
        setMobileNav(false);
      if (
        e.key.toLowerCase() !== "k" ||
        !(e.ctrlKey || e.metaKey) ||
        e.altKey ||
        document.querySelector("[role=dialog]")
      )
        return;
      e.preventDefault();
      setSearching(true);
    }
    window.addEventListener("keydown", shortcut);
    return () => window.removeEventListener("keydown", shortcut);
  }, []);
  const [dialog, setDialog] = useState<DialogState | null>(null);
  const [busy, setBusy] = useState(false);
  const activeOperations = useRef(0);
  const [booting, setBooting] = useState(true);
  const [bootError, setBootError] = useState("");
  const [needsPairing, setNeedsPairing] = useState(false);
  const [mobileNav, setMobileNav] = useState(false);
  const [manageWorkspaces, setManageWorkspaces] = useState(false);
  const [settingsOpen, setSettingsOpen] = useState(false);
  const [selectedFolderId, setSelectedFolderId] = useState<string | null>(null);
  const layout = useWorkspaceLayout();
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
    setSearching(false);
    setJump(undefined);
    setPage("Overview");
    setDialog(null);
    setCampaignFilter("");
    setSelectedFolderId(null);
    setSettingsOpen(false);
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
    activeOperations.current++;
    setBusy(true);
    const activeWorkspace = selected.current;
    try {
      const result = await task();
      if (success && selected.current === activeWorkspace)
        setNotice({ text: success, error: false });
      return result;
    } catch (error) {
      if (selected.current === activeWorkspace)
        setNotice({
          text:
            error instanceof Error ? error.message : "The operation failed.",
          error: true,
        });
      return undefined;
    } finally {
      activeOperations.current--;
      setBusy(activeOperations.current > 0);
    }
  }
  const mutate = <T,>(
    operation: string,
    input: unknown = {},
    success?: string,
  ) =>
    run(async () => {
      const activeWorkspace = selected.current;
      const result = await action<T>(activeWorkspace, operation, input);
      await refresh();
      return activeWorkspace === selected.current ? result : undefined;
    }, success);
  const go = (next: Page) => {
    if (next === "Settings") {
      setSettingsOpen(true);
      setMobileNav(false);
      return;
    }
    setSettingsOpen(false);
    if (page !== next) setJump(undefined);
    setPage(next === "Approvals" || next === "Outbox" ? "Campaigns" : next);
    setMobileNav(false);
  };
  const reviewCampaign = (id: string) => {
    setCampaignFilter(id);
    setSelectedFolderId(null);
    go("Campaigns");
  };
  const selectFolder = (id: string | null) => {
    setCampaignFilter("");
    setSelectedFolderId(id);
    go("Campaigns");
  };
  const inspect = (target: Destination) => {
    setSearching(false);
    if (target.page === "Campaigns" && target.id) {
      reviewCampaign(target.id);
      return;
    }
    go(target.page);
    if (target.page !== "Settings" && (target.id || target.category)) {
      setJump(target);
      setVisit((v) => v + 1);
    }
  };
  if (booting || (!bootError && (!workspace || !settings)))
    return (
      <div className="boot-screen">
        <DispatchMark />
        <h1>Dispatch</h1>
        <LoaderCircle size={22} className="spin" />
        <p>Opening your workspace…</p>
      </div>
    );
  if (bootError || !workspace || !settings)
    return (
      <div className="boot-screen">
        <DispatchMark />
        <h1>
          {needsPairing
            ? "Open your private launch link"
            : "Connect to DISPATCH"}
        </h1>
        <p>{bootError}</p>
        <div className="inline-note">
          Start DISPATCH and use the browser it opens. If a browser does not
          open, use the private link in <code>owner-launch.txt</code> in your
          DISPATCH data folder.
        </div>
        <Button onClick={() => void initialize()}>
          <RefreshCw />
          Try again
        </Button>
      </div>
    );
  const decisions = workspace.messages.filter((m) => m.needsDecision).length;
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
        selectedCampaignId: campaignFilter,
        selectCampaign: reviewCampaign,
        selectedFolderId,
        selectFolder,
        navigate: go,
      }}
    >
      <div
        className={`app-shell flexible-layout chat-first-layout simplified-experience dispatch-shell ${layout.sidebarCollapsed ? "sidebar-collapsed" : ""} ${layout.resizing ? "resizing-chat" : ""}`}
        style={
          { "--sidebar-width": `${layout.sidebarWidth}px` } as CSSProperties
        }
      >
        {mobileNav && (
          <button
            className="sidebar-scrim"
            aria-label="Close navigation"
            onClick={() => setMobileNav(false)}
          />
        )}
        <aside
          id="workspace-navigation"
          className={`sidebar ${mobileNav ? "mobile-open" : ""}`}
          aria-label="Workspace navigation"
        >
          <a
            aria-label="Dispatch overview"
            className="brand"
            href="#"
            onClick={(event) => {
              event.preventDefault();
              go("Overview");
            }}
          >
            <DispatchMark />
            <span>Dispatch</span>
          </a>
          <button
            title={workspace.name}
            className="workspace-switch"
            aria-label="Switch workspace"
            onClick={() => setManageWorkspaces(true)}
          >
            <div className="workspace-initial">
              {workspace.name.slice(0, 1).toUpperCase()}
            </div>
            <div>
              <strong>{workspace.name}</strong>
            </div>
            <ChevronDown size={15} />
          </button>
          <button
            className="quick-access"
            aria-label="Search workspace"
            onClick={() => setSearching(true)}
          >
            <Search size={15} />
            <span>Search</span>
            <kbd>{/Mac/.test(navigator.platform) ? "⌘ K" : "Ctrl K"}</kbd>
          </button>
          <nav className="workspace-nav" aria-label="Workspace view">
            {navigation.map(({ name, icon: Icon }) => (
              <button
                key={name}
                aria-label={name}
                title={name}
                aria-current={
                  page === name || (name === "Overview" && page === "Analytics")
                    ? "page"
                    : undefined
                }
                onClick={() => go(name)}
              >
                <Icon size={16} />
                <span>{name}</span>
                {name === "Inbox" && decisions > 0 && (
                  <small title="Messages awaiting decisions">{decisions}</small>
                )}
              </button>
            ))}
          </nav>
          {page === "Campaigns" && (
            <WorkspaceFolders
              key={workspace.id}
              newCampaign={() => setDialog({ kind: "campaign" })}
            />
          )}
          <div className="sidebar-bottom">
            {!settings.grants.some(
              (g) => g.workspaceId === workspace.id && !g.revoked,
            ) && (
              <button
                className="sidebar-utility"
                aria-label="Connect an agent"
                title="Connect an agent"
                onClick={() => {
                  setMobileNav(false);
                  setDialog({ kind: "grant" });
                }}
              >
                <Plug size={17} />
                <span>Connect an agent</span>
              </button>
            )}
            <button
              aria-label="Settings"
              title="Settings"
              className={`sidebar-utility ${settingsOpen ? "active" : ""}`}
              onClick={() => go("Settings")}
            >
              <Settings2 size={17} />
              <span>Settings</span>
            </button>
            <div className="sidebar-footer">
              <span>
                <span
                  className={`provider-dot ${settings.app.aiProvider === "Demo" ? "demo" : ""}`}
                />
                {settings.app.aiProvider === "Demo"
                  ? "Demo mode"
                  : settings.app.aiProvider}
              </span>
              <a
                href="https://github.com/Unasserted-Labs/dispatch"
                target="_blank"
                rel="noreferrer"
                aria-label="DISPATCH on GitHub"
              >
                <ArrowUpRight size={15} />
              </a>
            </div>
          </div>
        </aside>
        {!layout.sidebarCollapsed && (
          <ResizeHandle
            className="sidebar-resize"
            label="Resize navigation"
            controls="workspace-navigation"
            side="left"
            width={layout.sidebarWidth}
            minWidth={220}
            maxWidth={layout.maxSidebarWidth}
            onResize={layout.resizeSidebar}
            onReset={layout.resetSidebar}
            onDragging={layout.setResizing}
          />
        )}
        <div className="workspace-shell">
          <header className="topbar workspace-chrome">
            <button
              className="icon-button desktop-sidebar-toggle"
              aria-label={
                layout.sidebarCollapsed
                  ? "Expand navigation"
                  : "Collapse navigation"
              }
              title={
                layout.sidebarCollapsed ? "Show navigation" : "Hide navigation"
              }
              aria-expanded={!layout.sidebarCollapsed}
              aria-controls="workspace-navigation"
              onClick={layout.toggleSidebar}
            >
              {layout.sidebarCollapsed ? (
                <PanelLeftOpen size={19} />
              ) : (
                <PanelLeftClose size={19} />
              )}
            </button>
            <button
              className="icon-button mobile-menu"
              aria-label="Open navigation"
              onClick={() => setMobileNav(true)}
            >
              <Menu size={19} />
            </button>
            <h1>{page}</h1>
            <div className="topbar-actions">
              <button
                className="icon-button small-search"
                aria-label="Find in workspace"
                onClick={() => setSearching(true)}
              >
                <Search size={16} />
              </button>
              <button
                className="transport-label"
                title={capture ? "Email stays local" : settings.mail.from}
                onClick={() => go("Settings")}
              >
                <span className={capture ? "" : "live"} />
                {capture ? "Local capture" : "Live email"}
              </button>
              <button
                className="icon-button"
                disabled={busy}
                aria-label="Refresh workspace"
                title="Refresh workspace"
                onClick={() => void run(refresh)}
              >
                <RefreshCw size={17} className={busy ? "spin" : ""} />
              </button>
              {page === "Overview" && (
                <Button onClick={() => go("Analytics")}>Analytics</Button>
              )}
              {page === "Analytics" && (
                <Button onClick={() => go("Overview")}>Overview</Button>
              )}
              {page === "Contacts" && (
                <Button
                  variant="primary"
                  onClick={() => setDialog({ kind: "contact" })}
                >
                  <Plus />
                  Add contact
                </Button>
              )}
              {page === "Campaigns" && (
                <Button
                  variant="primary"
                  onClick={() => setDialog({ kind: "campaign" })}
                >
                  <Plus />
                  New campaign
                </Button>
              )}
              {page === "Inbox" && (
                <>
                  {capture && (
                    <Button
                      className="simulate-inbox"
                      onClick={() => setDialog({ kind: "simulate" })}
                    >
                      Test incoming
                    </Button>
                  )}
                  <Button
                    variant="primary"
                    disabled={!workspace.contacts.length}
                    onClick={() => setDialog({ kind: "draft" })}
                  >
                    <Plus />
                    New message
                  </Button>
                </>
              )}
            </div>
          </header>
          <div className="workspace-body">
            <main className="main-panel">
              <div
                className={`page-body page-${page.toLowerCase()}`}
                key={workspace.id + page + visit}
              >
                {page === "Overview" && (
                  <Overview inspect={inspect} open={setDialog} />
                )}
                {page === "Activity" && <ActivityView inspect={inspect} />}
                {page === "Inbox" && (
                  <InboxView
                    open={setDialog}
                    navigate={go}
                    initialThreadId={jump?.id}
                    initialCategory={jump?.category}
                  />
                )}
                {page === "Products" && (
                  <ProductsView initialProductId={jump?.id} />
                )}
                {page === "Analytics" && (
                  <AnalyticsView initialCampaignId={jump?.id} />
                )}
                {page === "Contacts" && (
                  <ContactsView initialContactId={jump?.id} open={setDialog} />
                )}
                {page === "Campaigns" && (
                  <CampaignsView
                    open={setDialog}
                    onAnalytics={(id) => inspect({ page: "Analytics", id })}
                  />
                )}
              </div>
              <footer className="main-statusbar">
                <span>
                  {capture
                    ? "Local capture · email is not sent"
                    : `Sending from ${settings.mail.from}`}
                </span>
                <span>
                  {settings.mail.receiveEnabled &&
                  settings.app.mailboxWorkspace === workspace.id
                    ? "Inbox monitoring enabled"
                    : "Inbox monitoring off"}
                </span>
              </footer>
            </main>
          </div>
        </div>
        {searching && (
          <QuickFind inspect={inspect} close={() => setSearching(false)} />
        )}
        {settingsOpen && (
          <GlobalSettings
            key={workspace.id}
            open={setDialog}
            onClose={() => setSettingsOpen(false)}
          />
        )}
        {manageWorkspaces && (
          <WorkspacesDialog onClose={() => setManageWorkspaces(false)} />
        )}
        {notice && (
          <div
            className={`toast ${notice.error ? "error" : ""}`}
            role={notice.error ? "alert" : "status"}
          >
            {notice.error ? <CircleAlert size={17} /> : <Check size={17} />}
            <span>{notice.text}</span>
            <button
              className="icon-button"
              aria-label="Dismiss notification"
              onClick={() => setNotice(null)}
            >
              <X size={16} />
            </button>
          </div>
        )}
        {dialog && (
          <Dialogs
            key={`${workspace.id}:${dialog.kind}:${"draft" in dialog ? dialog.draft?.id || "new" : "contact" in dialog ? dialog.contact?.id || "new" : "new"}`}
            dialog={dialog}
            onClose={() => setDialog(null)}
          />
        )}
      </div>
    </AppContext.Provider>
  );
}
