import { useState } from "react";
import {
  FileText,
  GitBranch,
  Inbox,
  Mail,
  Plus,
  Search,
  ShieldCheck,
  Sparkles,
} from "lucide-react";
import { Badge, Button, EmptyState } from "@unasserted/ui";
import { useApp } from "./context";
import { ResizablePanels } from "./WorkspaceLayout";
import { ContactEvidence, latestProposal } from "./ContactReview";
import { DraftReviewEditor } from "./DraftReview";
import type { Conversation, OpenDialog, Page } from "./types";
import { eligible, formatDate } from "./types";
import "./workflow.css";
import "./inspect-minimal.css";

const categories = [
  "Correspondence",
  "Needs decision",
  "Needs routing",
] as const;
type InboxCategory = (typeof categories)[number];

export function InboxView({
  open,
  navigate,
  campaignId,
  initialThreadId,
  initialCategory = "Correspondence",
}: {
  open: OpenDialog;
  navigate: (page: Page) => void;
  campaignId?: string;
  initialThreadId?: string;
  initialCategory?: InboxCategory;
}) {
  const { workspace, settings, mutate, busy } = useApp();
  const allowedThreads = workspace.threads.filter(
    (t) => !campaignId || t.campaignId === campaignId,
  );
  const byThread = new Map(allowedThreads.map((t) => [t.id, t]));
  const byContact = new Map<string, Conversation[]>();
  for (const thread of allowedThreads.sort((a, b) =>
    b.updatedAt.localeCompare(a.updatedAt),
  )) {
    const list = byContact.get(thread.contactId) ?? [];
    list.push(thread);
    byContact.set(thread.contactId, list);
  }
  // Pin the current reader while background sync reorders the conversation list.
  const [selectedContact, setSelectedContact] = useState(
    () =>
      byThread.get(initialThreadId ?? "")?.contactId ??
      allowedThreads[0]?.contactId ??
      "",
  );
  const [threadId, setThreadId] = useState(initialThreadId ?? "");
  const [query, setQuery] = useState("");
  const [category, setCategory] = useState<InboxCategory>(initialCategory);
  const search = query.trim().toLowerCase();
  const decisions = new Map<string, number>();
  const matches = new Set<string>();
  let decisionCount = 0;
  for (const m of workspace.messages) {
    const thread = byThread.get(m.threadId);
    if (!thread) continue;
    if (m.needsDecision) {
      decisionCount++;
      decisions.set(
        thread.contactId,
        (decisions.get(thread.contactId) ?? 0) + 1,
      );
    }
    if (search && m.body.toLowerCase().includes(search))
      matches.add(thread.contactId);
  }
  const draftCounts = new Map<string, number>();
  for (const d of workspace.drafts) {
    if (d.state === "Draft" && (!campaignId || d.campaignId === campaignId))
      draftCounts.set(d.contactId, (draftCounts.get(d.contactId) ?? 0) + 1);
  }
  const contacts = workspace.contacts
    .filter((c) => {
      if (category === "Needs decision" && !decisions.has(c.id)) return false;
      const own = byContact.get(c.id);
      if (campaignId && !own) return false;
      return (
        !search ||
        matches.has(c.id) ||
        own?.some((t) => t.subject.toLowerCase().includes(search)) ||
        `${c.name} ${c.email} ${c.tags.join(" ")}`
          .toLowerCase()
          .includes(search)
      );
    })
    .sort((a, b) =>
      (byContact.get(b.id)?.[0].updatedAt ?? "").localeCompare(
        byContact.get(a.id)?.[0].updatedAt ?? "",
      ),
    );
  const contact = contacts.find((c) => c.id === selectedContact) || contacts[0];
  const threads = byContact.get(contact?.id) ?? [];
  const selectedThread = threads.find((t) => t.id === threadId);
  const visible = new Set(
    (selectedThread ? [selectedThread] : threads).map((t) => t.id),
  );
  const messages = workspace.messages
    .filter((m) => visible.has(m.threadId))
    .sort((a, b) => a.at.localeCompare(b.at));
  const drafts = workspace.drafts.filter(
    (d) =>
      d.contactId === contact?.id &&
      (!campaignId || d.campaignId === campaignId) &&
      (!selectedThread || d.threadId === selectedThread.id) &&
      ["Draft", "Approved", "Queued"].includes(d.state),
  );
  const jobs = workspace.replyJobs.filter((j) => visible.has(j.threadId));
  function selectContact(id: string) {
    setSelectedContact(id);
    setThreadId("");
  }
  const depth = (thread: Conversation) => {
    let n = 0;
    let p = thread.parentThreadId;
    while (p && n < 5) {
      n++;
      p = workspace.threads.find((t) => t.id === p)?.parentThreadId || null;
    }
    return n;
  };
  const left = (
    <aside className="relationship-list">
      <div className="search-field">
        <Search size={15} />
        <input
          aria-label="Search correspondence"
          placeholder="Search people or messages"
          value={query}
          onChange={(e) => setQuery(e.target.value)}
        />
      </div>
      {contacts.map((c) => {
        const ownThreads = byContact.get(c.id) ?? [];
        const count = draftCounts.get(c.id) ?? 0;
        const pending = decisions.get(c.id) ?? 0;
        return (
          <section className="relationship-tree" key={c.id}>
            <button
              className={`relationship-root ${contact?.id === c.id && !selectedThread ? "active" : ""}`}
              aria-pressed={contact?.id === c.id && !selectedThread}
              onClick={() => selectContact(c.id)}
            >
              <span className="reader-person">
                <strong>{c.name}</strong>
                <small>
                  {ownThreads[0]?.subject || c.email || "No conversations"}
                </small>
              </span>
              {pending > 0 ? (
                <span className="reader-status">
                  {pending} {pending === 1 ? "decision" : "decisions"}
                </span>
              ) : count > 0 ? (
                <span className="reader-status">
                  {count} {count === 1 ? "draft" : "drafts"}
                </span>
              ) : null}
            </button>
            {contact?.id === c.id && (
              <div className="relationship-threads">
                {ownThreads.map((t) => (
                  <button
                    key={t.id}
                    className={selectedThread?.id === t.id ? "active" : ""}
                    aria-pressed={selectedThread?.id === t.id}
                    style={{ paddingLeft: `${16 + depth(t) * 12}px` }}
                    onClick={() => {
                      setSelectedContact(c.id);
                      setThreadId(t.id);
                    }}
                  >
                    {t.parentThreadId ? (
                      <GitBranch size={13} />
                    ) : (
                      <Mail size={13} />
                    )}
                    <span>
                      <strong>{t.subject}</strong>
                      <small>
                        {workspace.campaigns.find(
                          (campaign) => campaign.id === t.campaignId,
                        )?.name || "Direct correspondence"}
                      </small>
                    </span>
                  </button>
                ))}
                {!ownThreads.length && (
                  <p className="field-hint">No conversations yet.</p>
                )}
              </div>
            )}
          </section>
        );
      })}
      {!contacts.length && (
        <p className="inline-empty">No matching contacts.</p>
      )}
    </aside>
  );
  const right = contact ? (
    <section className="relationship-thread-panel">
      <header>
        <div>
          <h2>{selectedThread?.subject || contact.name}</h2>
          <p>
            {[
              selectedThread && contact.name,
              contact.email || "Manual contact",
              contact.language,
              selectedThread?.campaignId &&
                workspace.campaigns.find(
                  (c) => c.id === selectedThread.campaignId,
                )?.name,
            ]
              .filter(Boolean)
              .join(" · ")}
          </p>
        </div>
        <div className="row-actions">
          {selectedThread && (
            <Button className="small" onClick={() => setThreadId("")}>
              All correspondence
            </Button>
          )}
          <Button
            className="small"
            onClick={() =>
              open({ kind: "reviewContacts", contactIds: [contact.id] })
            }
          >
            <ShieldCheck size={14} />
            Review contact
          </Button>
        </div>
      </header>
      <details className="relationship-context">
        <summary>Contact details and evidence</summary>
        <ContactEvidence
          contact={contact}
          proposal={latestProposal(
            contact,
            workspace.contactReviewProposals || [],
          )}
        />
      </details>
      {selectedThread?.campaignId &&
        workspace.campaigns.find((c) => c.id === selectedThread.campaignId)
          ?.instructions && (
          <details className="relationship-context">
            <summary>Campaign brief</summary>
            <p className="preserve-lines">
              {
                workspace.campaigns.find(
                  (c) => c.id === selectedThread.campaignId,
                )?.instructions
              }
            </p>
          </details>
        )}
      <div
        className="contact-correspondence-timeline"
        aria-label="Correspondence history"
      >
        {messages.map((m) => {
          const t = byThread.get(m.threadId)!;
          return (
            <article
              className={`message ${m.direction.toLowerCase()}`}
              key={m.id}
            >
              <header>
                <strong>
                  {m.direction === "Inbound" ? contact.name : "You"}
                </strong>
                <time>{formatDate(m.at)}</time>
                {m.simulated && <Badge>Simulation / capture</Badge>}
                {m.automatic && <Badge>Automatic</Badge>}
              </header>
              {!selectedThread && (
                <button
                  className="text-button message-thread-link"
                  onClick={() => {
                    setSelectedContact(contact.id);
                    setThreadId(t.id);
                  }}
                >
                  {t.subject}
                  <span>
                    {workspace.campaigns.find((c) => c.id === t.campaignId)
                      ?.name || "Direct correspondence"}
                  </span>
                </button>
              )}
              {m.intent && <Badge>{m.intent}</Badge>}
              <div className="message-body">{m.body}</div>
              {m.needsDecision && (
                <Button
                  className="small reader-reviewed"
                  disabled={busy}
                  onClick={() =>
                    void mutate(
                      "resolve_decision",
                      { id: m.id, version: m.version },
                      "Marked reviewed.",
                    )
                  }
                >
                  Mark reviewed
                </Button>
              )}
            </article>
          );
        })}
        {!messages.length && (
          <div className="conversation-empty">
            <Inbox size={25} />
            <p>
              {selectedThread
                ? "No messages in this conversation yet."
                : "No messages sent or received yet."}
            </p>
          </div>
        )}
      </div>
      {jobs
        .filter((j) =>
          ["Pending", "Running", "Failed", "Paused"].includes(j.state),
        )
        .map((job) => (
          <div className="job-status" key={job.id}>
            <Sparkles size={15} />
            <span>
              {job.state === "Pending"
                ? "Reply preparation queued"
                : job.state === "Running"
                  ? "Preparing a reply for review"
                  : job.detail || job.state}{" "}
              · {threads.find((t) => t.id === job.threadId)?.subject}
            </span>
          </div>
        ))}
      {drafts.length > 0 && (
        <section className="inline-reply-queue">
          <div className="section-title">
            <h3>Drafts for this contact</h3>
            <span className="count-pill">{drafts.length}</span>
          </div>
          {!eligible(contact) && (
            <div className="inline-note">
              You can edit these drafts now.{" "}
              <button
                className="text-button"
                onClick={() =>
                  open({ kind: "reviewContacts", contactIds: [contact.id] })
                }
              >
                Review contact
              </button>{" "}
              before approving a message.
            </div>
          )}
          {drafts.map((d) => (
            <DraftReviewEditor compact key={d.id} draft={d} open={open} />
          ))}
        </section>
      )}
      {contact.email && (
        <footer className="conversation-actions">
          <Button
            variant="primary"
            onClick={() =>
              open(
                selectedThread
                  ? { kind: "draft", thread: selectedThread }
                  : {
                      kind: "draft",
                      contactId: contact.id,
                      campaignId,
                      newConversation: true,
                    },
              )
            }
          >
            <Mail size={15} />
            {selectedThread ? "Write reply" : "New conversation"}
          </Button>
          {selectedThread && (
            <>
              <Button
                onClick={() =>
                  open({ kind: "draft", thread: selectedThread, branch: true })
                }
              >
                <GitBranch size={15} />
                New conversation branch
              </Button>
              <Button
                disabled={
                  busy ||
                  !messages.some((m) => m.direction === "Inbound") ||
                  jobs.some((j) => ["Pending", "Running"].includes(j.state))
                }
                onClick={() =>
                  void mutate(
                    "retry_reply",
                    { threadId: selectedThread.id },
                    "Reply preparation queued.",
                  )
                }
              >
                <Sparkles size={15} />
                Prepare reply
              </Button>
              {settings.mail.mode.startsWith("Capture") && (
                <Button
                  variant="ghost"
                  onClick={() =>
                    open({ kind: "simulate", thread: selectedThread })
                  }
                >
                  Test reply
                </Button>
              )}
            </>
          )}
        </footer>
      )}
    </section>
  ) : category === "Needs decision" && decisionCount === 0 ? (
    <EmptyState icon={<ShieldCheck />} title="No decisions pending">
      {campaignId
        ? "You're caught up on campaign replies."
        : "You're caught up on replies."}
    </EmptyState>
  ) : (
    <EmptyState
      icon={<Mail />}
      title="Choose a contact"
      action={
        <Button onClick={() => navigate("Contacts")}>Open contacts</Button>
      }
    >
      Select a contact to inspect conversations and drafts.
    </EmptyState>
  );
  return (
    <div className="correspondence-workspace reader-view">
      <div className="list-toolbar">
        <div className="queue-tabs" role="tablist" aria-label="Inbox category">
          {categories.map((value) => (
            <button
              key={value}
              role="tab"
              aria-selected={category === value}
              className={category === value ? "active" : ""}
              onClick={() => setCategory(value)}
            >
              {value}
              {value === "Needs decision" && <span>{decisionCount}</span>}
              {value === "Needs routing" && (
                <span>{workspace.quarantine.length}</span>
              )}
            </button>
          ))}
        </div>
        <span className="field-hint">
          {settings.mail.receiveEnabled &&
          settings.app.mailboxWorkspace === workspace.id
            ? "Mailbox sync enabled"
            : settings.mail.receiveEnabled && settings.app.mailboxWorkspace
              ? "Mailbox routes to another workspace"
              : "Mailbox sync off"}
        </span>
      </div>
      {category === "Needs routing" ? (
        <div className="draft-list">
          {workspace.quarantine.length ? (
            workspace.quarantine.map((item) => (
              <article className="draft-card" key={item.id}>
                <header>
                  <div>
                    <strong>
                      {item.direction === "Outbound"
                        ? "To " + item.to
                        : item.from}
                    </strong>
                    <small className="block">{formatDate(item.at)}</small>
                  </div>
                  <Badge tone="warning">Needs routing</Badge>
                </header>
                <div className="draft-content">
                  <h3>{item.subject}</h3>
                  <div className="message-body">{item.body}</div>
                  <p className="inline-note">
                    {item.reason ||
                      "The sender or thread could not be matched reliably."}{" "}
                    Verify the contact and retry routing. The original message
                    is preserved.
                  </p>
                </div>
                <footer>
                  <Button onClick={() => open({ kind: "contact" })}>
                    <Plus size={14} />
                    Add contact
                  </Button>
                  <Button
                    variant="primary"
                    disabled={busy}
                    onClick={() =>
                      void mutate(
                        "import_quarantined",
                        { id: item.id, version: item.version },
                        "Routing retried.",
                      )
                    }
                  >
                    Retry routing
                  </Button>
                </footer>
              </article>
            ))
          ) : (
            <EmptyState
              icon={<CheckInboxIcon />}
              title="No messages need routing"
            >
              Incoming messages with uncertain senders or thread matches are
              held here.
            </EmptyState>
          )}
        </div>
      ) : !workspace.contacts.length ? (
        <EmptyState
          icon={<Inbox />}
          title="No correspondence yet"
          action={
            <Button variant="primary" onClick={() => navigate("Contacts")}>
              <Plus />
              Add contact
            </Button>
          }
        >
          Conversations and prepared replies will appear here.
        </EmptyState>
      ) : (
        <ResizablePanels
          id={
            campaignId
              ? `dispatch.campaign.${campaignId}.replies`
              : "dispatch.inbox"
          }
          left={left}
          right={right}
          defaultWidth={284}
          minWidth={260}
        />
      )}
    </div>
  );
}
function CheckInboxIcon() {
  return <FileText size={24} />;
}
