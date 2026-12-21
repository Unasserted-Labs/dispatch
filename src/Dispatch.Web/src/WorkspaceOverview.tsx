import { useState } from "react";
import {
  ArrowUpRight,
  ArrowRight,
  Check,
  ChevronRight,
  CircleAlert,
  Inbox,
  Search,
  Plug,
  Users,
  Megaphone,
  Mail,
  MessageSquare,
  ScrollText,
  ListChecks,
  type LucideIcon,
} from "lucide-react";
import { useApp } from "./context";
import { formatDate, type Workspace, type OpenDialog } from "./types";
import type { Destination, Inspect } from "./QuickFind";

type ViewProps = { inspect: Inspect };
type Target = Destination & { name: string };
type EventRow = {
  at: string;
  actor: string;
  label: string;
  entity: string;
  target?: Target;
  detail: string;
  kind: string;
};

function readable(value: string) {
  const words = value
    .split(":")[0]
    .replace(/_/g, " ")
    .replace(/([a-z])([A-Z])/g, "$1 $2");
  return words.charAt(0).toUpperCase() + words.slice(1);
}
function activity(w: Workspace) {
  const targets = new Map<string, Target>();
  for (const c of w.contacts)
    targets.set(c.id, { page: "Contacts", id: c.id, name: c.name });
  for (const p of w.products)
    targets.set(p.id, { page: "Products", id: p.id, name: p.name });
  for (const c of w.campaigns)
    targets.set(c.id, { page: "Campaigns", id: c.id, name: c.name });
  for (const t of w.threads)
    targets.set(t.id, {
      page: "Inbox",
      id: t.id,
      name:
        [targets.get(t.contactId)?.name, t.subject]
          .filter(Boolean)
          .join(" · ") || "Conversation",
    });
  for (const d of [...w.messages, ...w.drafts]) {
    const thread = targets.get(d.threadId);
    if (thread) targets.set(d.id, thread);
  }
  const events: EventRow[] = w.audit.map((a) => ({
    kind: "Audit",
    at: a.at,
    actor: a.actor,
    label: readable(a.action),
    entity: a.entityId,
    target: targets.get(a.entityId),
    detail: a.action,
  }));
  for (const m of w.messages) {
    const sent = m.direction === "Outbound";
    events.push({
      kind: "Mail",
      at: m.at,
      actor: sent ? m.to : m.from,
      entity: m.id,
      target: targets.get(m.threadId),
      label: m.simulated
        ? sent
          ? "Local capture"
          : "Test message"
        : sent
          ? "Outgoing mail"
          : m.automatic
            ? "Automated reply"
            : "Incoming mail",
      detail: m.subject,
    });
  }
  for (const h of w.selectionHistory)
    events.push({
      kind: "Selection",
      at: h.at,
      actor: h.actor,
      entity: h.contactId,
      target: targets.get(h.contactId),
      label: readable(h.choice),
      detail: [targets.get(h.campaignId)?.name, h.reason]
        .filter(Boolean)
        .join(" · "),
    });
  return events.reverse().sort((a, b) => Date.parse(b.at) - Date.parse(a.at));
}

function History({
  inspect,
  compact = false,
}: ViewProps & { compact?: boolean }) {
  const { workspace: w } = useApp();
  const [kind, setKind] = useState("All");
  const [query, setQuery] = useState("");
  const [limit, setLimit] = useState(60);
  const search = query.trim().toLowerCase();
  const rows = activity(w).filter(
    (r) =>
      (kind === "All" || r.kind === kind) &&
      (!search ||
        [r.label, r.actor, r.detail, r.entity, r.target?.name]
          .join(" ")
          .toLowerCase()
          .includes(search)),
  );
  return (
    <>
      {!compact && (
        <div className="activity-tools">
          <label className="search-field">
            <Search size={15} />
            <input
              type="search"
              aria-label="Search activity"
              placeholder="Find an action, person or record"
              value={query}
              onChange={(e) => {
                setQuery(e.target.value);
                setLimit(60);
              }}
            />
          </label>
          <select
            aria-label="Activity type"
            value={kind}
            onChange={(e) => {
              setKind(e.target.value);
              setLimit(60);
            }}
          >
            {["All", "Audit", "Mail", "Selection"].map((x) => (
              <option key={x} value={x}>
                {x === "All" ? "All activity" : x}
              </option>
            ))}
          </select>
          <small>
            {rows.length.toLocaleString()}{" "}
            {rows.length === 1 ? "entry" : "entries"}
          </small>
        </div>
      )}
      <div className="event-list">
        {rows.slice(0, compact ? 5 : limit).map((r) => {
          const Icon =
            r.kind === "Audit"
              ? ScrollText
              : r.kind === "Mail"
                ? Mail
                : ListChecks;
          const line = (
            <>
              <Icon size={15} />
              <span>{r.label}</span>
              <span>{r.target?.name || r.actor}</span>
              <time dateTime={r.at}>{formatDate(r.at)}</time>
            </>
          );
          const key = [r.kind, r.at, r.entity, r.detail].join("/");
          return compact ? (
            <button
              type="button"
              className="event-line"
              key={key}
              onClick={() => inspect(r.target || { page: "Activity" })}
            >
              {line}
            </button>
          ) : (
            <details key={key}>
              <summary className="event-line">
                {line}
                <ChevronRight size={14} />
              </summary>
              <div className="event-details">
                <span>
                  {r.kind} · {r.actor} · {new Date(r.at).toLocaleString()}
                </span>
                <p>{r.detail}</p>
                <small>Record ID · {r.entity}</small>
                {r.target && (
                  <button
                    className="go-link"
                    onClick={() => inspect(r.target!)}
                  >
                    Open {r.target.name}
                    <ArrowUpRight size={14} />
                  </button>
                )}
              </div>
            </details>
          );
        })}
        {!rows.length && (
          <p className="zero-line">
            {query || kind !== "All"
              ? "No matching activity."
              : "Workspace actions will appear here."}
          </p>
        )}
      </div>
      {!compact && rows.length > limit && (
        <button className="go-link" onClick={() => setLimit(limit + 60)}>
          Show more
        </button>
      )}
    </>
  );
}
export function ActivityView({ inspect }: ViewProps) {
  return (
    <div className="workspace-report">
      <History inspect={inspect} />
    </div>
  );
}

export function Overview({ inspect, open }: ViewProps & { open: OpenDialog }) {
  const { workspace: w, settings } = useApp();
  const active = w.campaigns.filter((c) => c.state !== "Archived");
  const contacts = new Map(w.contacts.map((c) => [c.id, c]));
  const threads = new Map(w.threads.map((t) => [t.id, t]));
  const drafts = new Map(w.drafts.map((d) => [d.id, d]));
  const submitted = w.deliveries.filter((d) => d.state === "Sent");
  const queued = w.deliveries.filter((d) => d.state === "Queued");
  const captured = w.deliveries.filter((d) => d.state === "Captured");
  const replies = w.messages.filter(
    (m) => m.direction === "Inbound" && !m.automatic && !m.simulated,
  );
  const decisions = w.messages
    .filter((m) => m.needsDecision)
    .slice()
    .reverse();
  const attention: {
    label: string;
    description: string;
    target: Destination;
    icon: LucideIcon;
  }[] = [];
  if (w.mailPolicies.some((p) => p.paused))
    attention.push({
      label: "Delivery paused",
      description: "Review mail policy",
      target: { page: "Settings" },
      icon: CircleAlert,
    });
  if (settings.aiPaused)
    attention.push({
      label: "Reply preparation paused",
      description: settings.aiPaused,
      target: { page: "Settings" },
      icon: CircleAlert,
    });
  for (const d of w.deliveries.filter(
    (d) => d.state === "Unknown" || d.state === "Failed",
  )) {
    const draft = drafts.get(d.draftId);
    attention.push({
      label:
        d.state === "Unknown"
          ? "Check submission before retrying"
          : "Delivery failed",
      description: draft?.subject || d.detail,
      target: { page: "Inbox", id: draft?.threadId },
      icon: CircleAlert,
    });
  }
  if (w.quarantine.length)
    attention.push({
      label: "Needs routing",
      description:
        w.quarantine.length +
        " unmatched " +
        (w.quarantine.length === 1 ? "message" : "messages"),
      target: { page: "Inbox", category: "Needs routing" },
      icon: Inbox,
    });
  for (const m of decisions) {
    const t = threads.get(m.threadId);
    attention.push({
      label:
        (m.simulated ? "Test · " : "") +
        (readable(m.intent) || "Decision needed"),
      description: [t && contacts.get(t.contactId)?.name, m.subject]
        .filter(Boolean)
        .join(" · "),
      target: { page: "Inbox", id: m.threadId },
      icon: MessageSquare,
    });
  }
  const [expanded, setExpanded] = useState(false);
  const first =
    !active.length &&
    !w.contacts.length &&
    !w.threads.length &&
    !w.campaigns.length;
  const connected = settings.grants.some(
    (g) => g.workspaceId === w.id && !g.revoked,
  );
  const metrics: [string, number, Destination][] = [
    ["Contacts", w.contacts.length, { page: "Contacts" }],
    ["Queued", queued.length, { page: "Campaigns" }],
    ["Submitted", submitted.length, { page: "Activity" }],
    ["Replies", replies.length, { page: "Inbox" }],
    [
      "Verified coverage",
      w.coverage.filter((c) => c.verified).length,
      { page: "Analytics" },
    ],
  ];
  const progress = new Map(
    active.map((c) => [
      c.id,
      { drafts: 0, queued: 0, submitted: 0, captured: 0 },
    ]),
  );
  for (const d of w.drafts) {
    const p = d.campaignId && progress.get(d.campaignId);
    if (p && d.state === "Draft") p.drafts++;
  }
  for (const d of [...queued, ...submitted, ...captured]) {
    const id = drafts.get(d.draftId)?.campaignId,
      p = id && progress.get(id);
    if (p)
      p[
        d.state === "Sent"
          ? "submitted"
          : d.state === "Captured"
            ? "captured"
            : "queued"
      ]++;
  }
  return (
    <div className="workspace-report">
      {first && (
        <section className="first-run">
          <h2>{connected ? "Ready for research" : "Connect your AI"}</h2>
          <p>
            {connected
              ? "Use your connected agent to research contacts and prepare your first campaign."
              : "Create a workspace connection for Codex or another MCP client. You can also start with your own contacts."}
          </p>
          <div className="row-actions">
            {!connected && (
              <button
                className="button primary"
                onClick={() => open({ kind: "grant" })}
              >
                <Plug size={15} />
                New connection
              </button>
            )}
            <button
              className="button secondary"
              onClick={() => open({ kind: "contact" })}
            >
              <Users size={15} />
              Add contact
            </button>
            <button
              className="button secondary"
              onClick={() => open({ kind: "campaign" })}
            >
              <Megaphone size={15} />
              New campaign
            </button>
          </div>
        </section>
      )}
      {!first && (
        <>
          <section className="metric-strip" aria-label="Workspace totals">
            {metrics.map(([label, value, target]) => (
              <button key={label} onClick={() => inspect(target)}>
                <span>{label}</span>
                <strong>{value.toLocaleString()}</strong>
              </button>
            ))}
          </section>
          {captured.length > 0 && (
            <small className="local-note">
              {captured.length} local{" "}
              {captured.length === 1 ? "capture" : "captures"} excluded from
              submissions.
            </small>
          )}
        </>
      )}
      {attention.length > 0 ? (
        <section className="report-section">
          <div className="report-heading">
            <h2>
              Needs attention <small>{attention.length}</small>
            </h2>
            {attention.length > 4 && (
              <button
                className="go-link"
                onClick={() => setExpanded(!expanded)}
              >
                {expanded ? "Show fewer" : "Show all"}
              </button>
            )}
          </div>
          {attention
            .slice(0, expanded ? undefined : 4)
            .map(({ label, description, target, icon: Icon }, i) => (
              <button
                className="attention-line"
                key={i}
                onClick={() => inspect(target)}
              >
                <Icon size={15} />
                <strong>{label}</strong>
                <span>{description}</span>
                <ChevronRight size={14} />
              </button>
            ))}
        </section>
      ) : (
        !first && (
          <div className="no-decision">
            <Check size={15} />
            No pending inbox decisions
          </div>
        )
      )}
      {!first && (
        <section className="report-section">
          <div className="report-heading">
            <h2>
              Campaigns <small>{active.length}</small>
            </h2>
            <button
              className="go-link"
              onClick={() => inspect({ page: "Campaigns" })}
            >
              Browse <ArrowRight size={14} />
            </button>
          </div>
          {active.length ? (
            <div className="report-scroll">
              <table aria-label="Campaign progress">
                <thead>
                  <tr>
                    {[
                      "Campaign",
                      "Status",
                      "Members",
                      "Drafts",
                      "Queued",
                      "Submitted",
                      "Captured",
                    ].map((x) => (
                      <th key={x}>{x}</th>
                    ))}
                  </tr>
                </thead>
                <tbody>
                  {active
                    .slice(-6)
                    .reverse()
                    .map((c) => {
                      const totals = progress.get(c.id)!;
                      return (
                        <tr
                          key={c.id}
                          onClick={() =>
                            inspect({ page: "Campaigns", id: c.id })
                          }
                        >
                          <td>
                            <button title={c.name}>{c.name}</button>
                          </td>
                          <td>{c.state}</td>
                          <td>{c.contactIds.length}</td>
                          <td>{totals.drafts}</td>
                          <td>{totals.queued}</td>
                          <td>{totals.submitted}</td>
                          <td>{totals.captured}</td>
                        </tr>
                      );
                    })}
                </tbody>
              </table>
            </div>
          ) : (
            <button
              className="go-link"
              onClick={() => open({ kind: "campaign" })}
            >
              Create a campaign <ArrowRight size={14} />
            </button>
          )}
        </section>
      )}
      <section className="report-section">
        <div className="report-heading">
          <h2>Recent activity</h2>
          <button
            className="go-link"
            onClick={() => inspect({ page: "Activity" })}
          >
            All activity <ArrowRight size={14} />
          </button>
        </div>
        <History compact inspect={inspect} />
      </section>
    </div>
  );
}
