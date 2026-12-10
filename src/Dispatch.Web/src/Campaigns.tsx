import { useState } from "react";
import {
  Check,
  Edit3,
  FileText,
  Megaphone,
  Send,
  ShieldCheck,
} from "lucide-react";
import { Badge, Button, EmptyState } from "@unasserted/ui";
import { useApp } from "./context";
import type { Draft, OpenDialog, Page } from "./types";
import { eligible, formatDate, labelState, matches, terminal } from "./types";

export function CampaignsView({
  open,
  review,
  navigate,
}: {
  open: OpenDialog;
  review: (id: string) => void;
  navigate: (page: Page) => void;
}) {
  const { workspace, mutate, busy } = useApp();
  const [selected, setSelected] = useState("");
  const campaign =
    workspace.campaigns.find((c) => c.id === selected) ||
    workspace.campaigns[0];
  if (!campaign)
    return (
      <EmptyState
        icon={<Megaphone />}
        title="A campaign, ready on your terms"
        action={
          <Button
            variant="primary"
            onClick={() =>
              workspace.groups.length
                ? open({ kind: "campaign" })
                : navigate("Groups")
            }
          >
            {workspace.groups.length
              ? "Create your first campaign"
              : "Create an audience group"}
          </Button>
        }
      >
        Prepare messages for an audience, review them together, and release the
        approved queue when the time is right.
      </EmptyState>
    );
  const group = workspace.groups.find((g) => g.id === campaign.groupId);
  const audience =
    campaign.state === "Planning" && group
      ? workspace.contacts.filter((c) => matches(c, group))
      : workspace.contacts.filter((c) => campaign.audience.includes(c.id));
  const drafts = workspace.drafts.filter((d) => d.campaignId === campaign.id);
  const approved = drafts.filter((d) => d.state === "Approved");
  const delivered = drafts.filter((d) =>
    ["Sent", "Captured"].includes(d.state),
  );
  const responses = workspace.messages.filter(
    (m) =>
      m.direction === "Inbound" &&
      workspace.threads.some(
        (t) => t.id === m.threadId && t.campaignId === campaign.id,
      ),
  );
  return (
    <div className="campaign-layout">
      <div className="campaign-list" aria-label="Campaigns">
        {workspace.campaigns.map((c) => (
          <button
            key={c.id}
            className={c.id === campaign.id ? "active" : ""}
            onClick={() => setSelected(c.id)}
          >
            <span className="campaign-list-icon">
              <Megaphone size={17} />
            </span>
            <span>
              <strong>{c.name}</strong>
              <small>
                {c.state} ·{" "}
                {c.audience.length
                  ? `${c.audience.length} recipients`
                  : "Audience to review"}
              </small>
            </span>
          </button>
        ))}
      </div>
      <section className="campaign-detail">
        <header>
          <div>
            <Badge>{campaign.state}</Badge>
            <h2>{campaign.name}</h2>
            <p className="muted">{group?.name || "Group unavailable"}</p>
          </div>
          <div className="row-actions">
            {campaign.state === "Planning" ? (
              <Button
                variant="primary"
                disabled={busy || !audience.some(eligible)}
                onClick={() =>
                  void mutate(
                    "prepare_campaign",
                    { campaignId: campaign.id, version: campaign.version },
                    "Audience saved and drafts prepared for review.",
                  )
                }
              >
                <FileText />
                Prepare drafts
              </Button>
            ) : (
              <>
                <Button onClick={() => review(campaign.id)}>
                  Review drafts
                </Button>
                <Button
                  variant="primary"
                  disabled={!approved.length}
                  onClick={() =>
                    open({ kind: "release", drafts: approved, campaign })
                  }
                >
                  <Send />
                  Fire campaign
                </Button>
              </>
            )}
          </div>
        </header>
        <div className="stats-grid">
          <div>
            <strong>
              {campaign.state === "Planning"
                ? audience.filter(eligible).length
                : campaign.audience.length}
            </strong>
            <span>Recipients</span>
          </div>
          <div>
            <strong>{drafts.filter((d) => d.state === "Draft").length}</strong>
            <span>Awaiting review</span>
          </div>
          <div>
            <strong>{approved.length}</strong>
            <span>Approved & held</span>
          </div>
          <div>
            <strong>{delivered.length}</strong>
            <span>Submitted / captured</span>
          </div>
          <div>
            <strong>{responses.length}</strong>
            <span>Incoming replies</span>
          </div>
        </div>
        {campaign.instructions && (
          <section className="campaign-instructions">
            <h3>Campaign brief</h3>
            <p className="preserve-lines">{campaign.instructions}</p>
          </section>
        )}
        {campaign.state !== "Planning" && (
          <div className="inline-note">
            This audience was saved when the campaign was prepared.{" "}
            <strong>Fire campaign</strong> releases only the {approved.length}{" "}
            approved messages currently held. Other drafts stay in review.
          </div>
        )}
        <section className="section-block">
          <div className="section-title">
            <h3>
              {campaign.state === "Planning"
                ? "Audience preview"
                : "Campaign audience"}
            </h3>
            <span className="muted small-text">{audience.length} contacts</span>
          </div>
          <div className="table-scroll">
            <table>
              <thead>
                <tr>
                  <th>Recipient</th>
                  <th>Language</th>
                  <th>
                    {campaign.state === "Planning" ? "Eligibility" : "Progress"}
                  </th>
                </tr>
              </thead>
              <tbody>
                {audience.map((c) => {
                  const personal = drafts.filter((d) => d.contactId === c.id);
                  return (
                    <tr key={c.id}>
                      <td>
                        <strong>{c.name}</strong>
                        <small className="block">{c.email}</small>
                      </td>
                      <td>{c.language}</td>
                      <td>
                        {campaign.state === "Planning" ? (
                          <Badge tone={eligible(c) ? "good" : "warning"}>
                            {c.suppressed
                              ? "Suppressed"
                              : eligible(c)
                                ? "Eligible"
                                : "Review contact basis"}
                          </Badge>
                        ) : (
                          <div className="tag-list">
                            {[...new Set(personal.map((d) => d.state))].map(
                              (s) => (
                                <Badge
                                  key={s}
                                  tone={
                                    s === "Approved" ||
                                    s === "Sent" ||
                                    s === "Captured"
                                      ? "good"
                                      : "neutral"
                                  }
                                >
                                  {labelState(s)}
                                </Badge>
                              ),
                            )}
                          </div>
                        )}
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
            {!audience.length && (
              <div className="inline-empty">
                This group has no matching contacts. Adjust its filters or add
                contacts first.
              </div>
            )}
          </div>
        </section>
        <details className="template-preview">
          <summary>Message template</summary>
          <div>
            <h3>{campaign.subjectTemplate}</h3>
            <p className="preserve-lines">{campaign.bodyTemplate}</p>
          </div>
        </details>
      </section>
    </div>
  );
}

export function ApprovalsView({
  open,
  campaignFilter,
  setCampaignFilter,
}: {
  open: OpenDialog;
  campaignFilter: string;
  setCampaignFilter: (id: string) => void;
}) {
  const { workspace, mutate, busy } = useApp();
  const [filter, setFilter] = useState("Draft");
  const [selected, setSelected] = useState<string[]>([]);
  const drafts = workspace.drafts
    .filter(
      (d) =>
        (!campaignFilter || d.campaignId === campaignFilter) &&
        (filter === "All" || d.state === filter),
    )
    .slice()
    .reverse();
  const selectedDrafts = drafts.filter(
    (d) => selected.includes(d.id) && d.state === "Draft",
  );
  async function approveSelected() {
    if (
      await mutate(
        "approve_drafts",
        {
          items: selectedDrafts.map((d) => ({ id: d.id, version: d.version })),
        },
        "Selected drafts approved and held for release.",
      )
    )
      setSelected([]);
  }
  return (
    <>
      <div className="list-toolbar">
        <div className="segmented" aria-label="Draft status">
          {[
            { id: "Draft", label: "Needs review" },
            { id: "Approved", label: "Approved & held" },
            { id: "All", label: "All drafts" },
          ].map((f) => (
            <button
              key={f.id}
              className={filter === f.id ? "active" : ""}
              aria-pressed={filter === f.id}
              onClick={() => {
                setFilter(f.id);
                setSelected([]);
              }}
            >
              {f.label}
            </button>
          ))}
        </div>
        <select
          className="compact-select"
          aria-label="Filter by campaign"
          value={campaignFilter}
          onChange={(e) => {
            setCampaignFilter(e.target.value);
            setSelected([]);
          }}
        >
          <option value="">All campaigns</option>
          {workspace.campaigns.map((c) => (
            <option key={c.id} value={c.id}>
              {c.name}
            </option>
          ))}
        </select>
      </div>
      {selectedDrafts.length > 0 && (
        <div className="selection-bar">
          <span>{selectedDrafts.length} reviewed messages selected</span>
          <Button
            variant="primary"
            disabled={busy}
            onClick={() => void approveSelected()}
          >
            <Check />
            Approve selected
          </Button>
          <Button variant="ghost" onClick={() => setSelected([])}>
            Clear
          </Button>
        </div>
      )}
      {!drafts.length ? (
        <EmptyState
          icon={<ShieldCheck />}
          title={
            filter === "Approved"
              ? "No messages held for release"
              : "Nothing waiting here"
          }
        >
          {filter === "Approved"
            ? "Approved messages appear here until you release them to the outbox."
            : "Prepare a campaign, write a message, or let an incoming reply create a draft. It will be ready for your review here."}
        </EmptyState>
      ) : (
        <div className="draft-list">
          {drafts.map((d) => (
            <DraftCard
              key={d.id}
              draft={d}
              open={open}
              selected={selected.includes(d.id)}
              onSelect={(checked) =>
                setSelected(
                  checked
                    ? [...selected, d.id]
                    : selected.filter((id) => id !== d.id),
                )
              }
            />
          ))}
        </div>
      )}
    </>
  );
}

function DraftCard({
  draft: d,
  open,
  selected,
  onSelect,
}: {
  draft: Draft;
  open: OpenDialog;
  selected: boolean;
  onSelect: (checked: boolean) => void;
}) {
  const { workspace, mutate, busy } = useApp();
  const contact = workspace.contacts.find((c) => c.id === d.contactId);
  const campaign = workspace.campaigns.find((c) => c.id === d.campaignId);
  const thread = workspace.threads.find((t) => t.id === d.threadId);
  const stale = contact?.email !== d.to || thread?.version !== d.contextVersion;
  return (
    <article className="draft-card">
      <header>
        <div className="draft-recipient">
          {d.state === "Draft" && (
            <input
              type="checkbox"
              checked={selected}
              aria-label={`Select draft to ${contact?.name || d.to}`}
              onChange={(e) => onSelect(e.target.checked)}
            />
          )}
          <span className="avatar">
            {(contact?.name || d.to).slice(0, 2).toUpperCase()}
          </span>
          <div>
            <strong>{contact?.name || d.to}</strong>
            <small>{d.to}</small>
          </div>
        </div>
        <Badge
          tone={d.state === "Approved" ? "good" : stale ? "warning" : "neutral"}
        >
          {labelState(d.state)}
        </Badge>
      </header>
      <div className="draft-content">
        <div className="draft-meta">
          <span>{campaign?.name || "Direct correspondence"}</span>
          <span>{d.origin}</span>
        </div>
        <h3>{d.subject}</h3>
        <div className="message-body">{d.body}</div>
        {d.notBefore && (
          <p className="schedule-note">
            Earliest delivery: {formatDate(d.notBefore)}
          </p>
        )}
        {stale && !terminal(d.state) && (
          <div className="inline-note">
            The recipient or conversation changed. Open and save this draft to
            review it against the latest context.
          </div>
        )}
        {contact && !eligible(contact) && !terminal(d.state) && (
          <div className="inline-note">
            This contact needs a reviewed basis or is suppressed. Update their
            contact profile before approval.
          </div>
        )}
      </div>
      <footer>
        <div className="draft-approval-detail">
          {d.approvedAt
            ? `Approved ${formatDate(d.approvedAt)}`
            : "Your approval is required before release."}
        </div>
        <div className="row-actions">
          <Button
            className="small"
            disabled={busy}
            onClick={() => open({ kind: "draft", draft: d })}
          >
            <Edit3 />
            {terminal(d.state) ? "View message" : "Edit draft"}
          </Button>
          {d.state === "Draft" && (
            <Button
              className="small"
              variant="primary"
              disabled={busy || stale || !contact || !eligible(contact)}
              onClick={() =>
                void mutate(
                  "approve_draft",
                  { id: d.id, version: d.version },
                  "Draft approved and held. Release it when you are ready.",
                )
              }
            >
              <Check />
              Approve draft
            </Button>
          )}
          {d.state === "Approved" && (
            <Button
              className="small"
              variant="primary"
              disabled={busy}
              onClick={() => open({ kind: "release", drafts: [d] })}
            >
              <Send />
              Release message
            </Button>
          )}
          {!terminal(d.state) && d.state !== "Cancelled" && (
            <Button
              className="small"
              variant="ghost"
              disabled={busy}
              onClick={() =>
                void mutate(
                  "cancel_draft",
                  { id: d.id, version: d.version },
                  "Draft cancelled.",
                )
              }
            >
              Cancel draft
            </Button>
          )}
        </div>
      </footer>
    </article>
  );
}

export function OutboxView({ open }: { open: OpenDialog }) {
  const { workspace, settings, mutate, busy } = useApp();
  const [filter, setFilter] = useState("All");
  const approved = workspace.drafts.filter((d) => d.state === "Approved");
  const deliveries = workspace.deliveries
    .filter((d) => filter === "All" || d.state === filter)
    .slice()
    .reverse();
  return (
    <>
      {approved.length > 0 && (
        <div className="held-banner">
          <div>
            <strong>{approved.length} approved messages are held</strong>
            <p>They are ready for your release.</p>
          </div>
          <Button
            variant="primary"
            onClick={() => open({ kind: "release", drafts: approved })}
          >
            <Send />
            Review release
          </Button>
        </div>
      )}
      <div className="list-toolbar">
        <span className="muted small-text">
          {settings.mail.mode} · {settings.mail.from}
        </span>
        <select
          className="compact-select"
          aria-label="Filter delivery status"
          value={filter}
          onChange={(e) => setFilter(e.target.value)}
        >
          <option value="All">All deliveries</option>
          {[
            "Queued",
            "Sending",
            "Captured",
            "Submitted",
            "Unknown",
            "Cancelled",
          ].map((s) => (
            <option key={s} value={s}>
              {s}
            </option>
          ))}
        </select>
      </div>
      {!deliveries.length ? (
        <EmptyState icon={<Send />} title="The outbox is clear">
          Released messages appear here with their schedule and delivery result.
          A captured message is saved locally; SMTP submission confirms server
          acceptance.
        </EmptyState>
      ) : (
        <div className="table-scroll">
          <table className="outbox-table">
            <thead>
              <tr>
                <th>Message</th>
                <th>Status</th>
                <th>Scheduled</th>
                <th>Result</th>
                <th>
                  <span className="sr-only">Actions</span>
                </th>
              </tr>
            </thead>
            <tbody>
              {deliveries.map((item) => {
                const d = workspace.drafts.find(
                  (draft) => draft.id === item.draftId,
                );
                return (
                  <tr key={item.id}>
                    <td>
                      <strong>{d?.subject || "Message unavailable"}</strong>
                      <small className="block">{d?.to}</small>
                    </td>
                    <td>
                      <Badge
                        tone={
                          item.state === "Unknown"
                            ? "warning"
                            : ["Captured", "Submitted"].includes(item.state)
                              ? "good"
                              : "neutral"
                        }
                      >
                        {labelState(item.state)}
                      </Badge>
                    </td>
                    <td className="nowrap">{formatDate(item.dueAt)}</td>
                    <td className="delivery-detail">
                      {item.detail || "Waiting for the delivery worker."}
                      {item.completedAt && (
                        <small className="block">
                          {formatDate(item.completedAt)}
                        </small>
                      )}
                    </td>
                    <td>
                      {d && item.state === "Queued" && (
                        <Button
                          className="small"
                          disabled={busy}
                          onClick={() =>
                            void mutate(
                              "cancel_draft",
                              { id: d.id, version: d.version },
                              "Queued message cancelled.",
                            )
                          }
                        >
                          Cancel
                        </Button>
                      )}
                      {d && (
                        <Button
                          className="small"
                          variant="ghost"
                          onClick={() => open({ kind: "draft", draft: d })}
                        >
                          View
                        </Button>
                      )}
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      )}
      {workspace.deliveries.some((d) => d.state === "Unknown") && (
        <div className="inline-note section-block">
          <strong>A delivery needs checking.</strong> The app could not confirm
          whether the provider accepted it. Check your mailbox or provider
          before creating another message; it will not be retried automatically.
        </div>
      )}
    </>
  );
}
