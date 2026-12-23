import { createContext, useContext, useEffect, useState } from "react";
import { ArrowLeft, ArrowRight, Search } from "lucide-react";
import { action } from "./api";

export type Page = "Overview" | "Scheduled" | "Folders" | "Tasks" | "Inbox" | "Contacts" | "Agent" | "Activity" | "Settings";
export type Route = {
  setupMailbox?: string;
  page: Page;
  compose?: boolean;
  thread?: string;
  query?: string;
  address?: string;
};
export type Account = { mailboxId: string; email: string };
export type Status = Account & {
  live: boolean;
  paused: boolean;
  enabled: boolean;
  autoSend: boolean;
  agentPaused: boolean;
  unread: number | null;
  sentToday: number;
  pending: number;
  reviewCount: number;
  ai: string;
  reader: string;
  sender: string;
  setupRequest: string;
  historyIncomplete: boolean;
  days: number;
  sync: string;
  lastSync: number;
  mailboxes: Account[];
};
export type Preview = {
  thread: string;
  sender: string;
  recipient: string;
  subject: string;
  preview: string;
  at: number;
  direction: string;
  state: string;
  pending: number;
};
export type Message = Omit<Preview, "preview" | "pending"> & {
  id: string;
  body: string;
  author: string;
};
export type Contact = {
  email: string;
  name: string;
  tags: string[];
  notes: string;
  blocked: boolean;
};
type Client = {
  status: Status;
  route: Route;
  go: (route: Route) => void;
  busy: boolean;
  revision: number;
  run: <T = unknown>(
    op: string,
    input?: object,
    notice?: string,
  ) => Promise<T | undefined>;
  report: (error: unknown) => void;
  notify: (text: string) => void;
};
export const Context = createContext<Client | null>(null);
export function useClient() {
  const value = useContext(Context);
  if (!value) throw new Error("Missing mailbox context");
  return value;
}

// Keep the previous page during background refreshes, but do not show stale
// results for a different search, thread or account.
export function useRows<T>(op: string, params: object, enabled = true) {
  const {
    status: { mailboxId },
    revision,
    report,
  } = useClient();
  const query = JSON.stringify(params);
  const [page, setPage] = useState<{ key: string; rows: T[] }>();
  const key = mailboxId + op + query;
  useEffect(() => {
    if (!enabled) return;
    let active = true;
    const timer = setTimeout(() => {
      action<T[]>(mailboxId, op, JSON.parse(query))
        .then((rows) => {
          if (active) setPage({ key, rows });
        })
        .catch((error) => {
          if (active) {
            report(error);
            setPage({ key, rows: [] });
          }
        });
    }, 120);
    return () => {
      active = false;
      clearTimeout(timer);
    };
  }, [key, op, query, mailboxId, revision, report, enabled]);
  return enabled && page?.key === key ? page.rows : undefined;
}
export function FieldSearch({
  label,
  value,
  change,
}: {
  label: string;
  value: string;
  change: (query: string) => void;
}) {
  return (
    <label className="search">
      <Search />
      <input
        aria-label={label}
        type="search"
        value={value}
        placeholder={label}
        maxLength={200}
        onChange={(e) => change(e.target.value)}
      />
    </label>
  );
}
export function Pager({
  offset,
  setOffset,
  count,
  size = 25,
}: {
  offset: number;
  setOffset: (n: number) => void;
  count?: number;
  size?: number;
}) {
  if (!offset && count !== size) return null;
  return (
    <div className="pager">
      <button disabled={!offset} onClick={() => setOffset(offset - size)}>
        <ArrowLeft /> Previous
      </button>
      <span>{count ? offset + 1 + " – " + (offset + count) : "End"}</span>
      <button
        disabled={count !== size}
        onClick={() => setOffset(offset + size)}
      >
        Next <ArrowRight />
      </button>
    </div>
  );
}
export const date = (at: number) =>
  new Date(at).toLocaleString(undefined, {
    dateStyle: "medium",
    timeStyle: "short",
  });
export function Empty({
  title,
  children,
}: {
  title: string;
  children?: React.ReactNode;
}) {
  return (
    <section className="empty">
      <h2>{title}</h2>
      {children}
    </section>
  );
}
