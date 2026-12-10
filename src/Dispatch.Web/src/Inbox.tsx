import { useState } from "react";
import {
  FileText,
  GitBranch,
  Inbox,
  Mail,
  Plus,
  Search,
  Sparkles,
} from "lucide-react";
import { Badge, Button, EmptyState } from "@unasserted/ui";
import { useApp } from "./context";
import type { Conversation, OpenDialog, Page } from "./types";
import { formatDate } from "./types";

export function InboxView({
  open,
  navigate,
}: {
  open: OpenDialog;
  navigate: (page: Page) => void;
}) {
  const { workspace, settings, mutate, busy } = useApp();
  const [selected, setSelected] = useState("");
  const [search, setSearch] = useState("");
  const [tab, setTab] = useState("Conversations");
  const threads = workspace.threads
    .filter((t) => {
      const c = workspace.contacts.find((c) => c.id === t.contactId);
      return `${c?.name} ${c?.email} ${t.subject}`
        .toLowerCase()
        .includes(search.toLowerCase());
    })
    .slice()
    .sort((a, b) => b.updatedAt.localeCompare(a.updatedAt));
  const thread = threads.find((t) => t.id === selected) || threads[0];
  const contact = workspace.contacts.find((c) => c.id === thread?.contactId);
  const messages = workspace.messages
    .filter((m) => m.threadId === thread?.id)
    .slice()
    .sort((a, b) => a.at.localeCompare(b.at));
  const drafts = workspace.drafts.filter(
    (d) =>
      d.threadId === thread?.id &&
      ["Draft", "Approved", "Queued"].includes(d.state),
  );
  const job = workspace.replyJobs
    .filter((j) => j.threadId === thread?.id)
    .at(-1);
  const contacts = workspace.contacts.filter((c) =>
    threads.some((t) => t.contactId === c.id),
  );
  const depth = (t: Conversation) => {
    let n = 0;
    let parent = t.parentThreadId;
    while (parent && n < 5) {
      n++;
      parent =
        workspace.threads.find((p) => p.id === parent)?.parentThreadId || null;
    }
    return n;
  };
  return (
    <>
      <div className="list-toolbar">
        <div className="segmented" aria-label="Inbox category">
          {["Conversations", "Needs routing"].map((value) => (
            <button
              key={value}
              className={tab === value ? "active" : ""}
              aria-pressed={tab === value}
              onClick={() => setTab(value)}
            >
              {value}
              {value === "Needs routing" && workspace.quarantine.length > 0 && (
                <span className="tab-count">{workspace.quarantine.length}</span>
              )}
            </button>
          ))}
        </div>
        <span className="muted small-text">
          {settings.mail.receiveEnabled
            ? "Inbox monitoring is enabled"
            : "Connect a mailbox in Settings to receive email"}
        </span>
      </div>
      {tab === "Needs routing" ? (
        workspace.quarantine.length ? (
          <div className="draft-list">
            {workspace.quarantine.map((item) => (
              <article className="draft-card" key={item.id}>
                <header>
                  <div>
                    <strong>{item.from}</strong>
                    <small className="block">{formatDate(item.at)}</small>
                  </div>
                  <Badge tone="warning">Needs routing</Badge>
                </header>
                <div className="draft-content">
                  <h3>{item.subject}</h3>
                  <div className="message-body">{item.body}</div>
                  <div className="inline-note">
                    {item.reason ||
                      "No matching contact or reliable conversation match was found."}{" "}
                    Create or verify the sender’s contact, then retry routing.
                    The original message is preserved.
                  </div>
                </div>
                <footer>
                  <Button onClick={() => open({ kind: "contact" })}>
                    <Plus />
                    Add contact
                  </Button>
                  <Button
                    disabled={busy}
                    variant="primary"
                    onClick={() =>
                      void mutate(
                        "import_quarantined",
                        { id: item.id, version: item.version },
                        "Inbox routing retried.",
                      )
                    }
                  >
                    Retry routing
                  </Button>
                </footer>
              </article>
            ))}
          </div>
        ) : (
          <EmptyState icon={<Inbox />} title="Every message has a home">
            Messages with an unknown sender or an uncertain thread match are
            kept here for your review.
          </EmptyState>
        )
      ) : !workspace.threads.length ? (
        <EmptyState
          icon={<Inbox />}
          title="Good conversations start here"
          action={
            <Button
              variant="primary"
              onClick={() =>
                workspace.contacts.length
                  ? open({ kind: "draft" })
                  : navigate("Contacts")
              }
            >
              {workspace.contacts.length
                ? "Write a message"
                : "Add your first contact"}
            </Button>
          }
        >
          Each contact has a lasting relationship history. Campaign threads and
          direct conversations stay together, ready for you and your agents.
        </EmptyState>
      ) : (
        <div className="inbox-layout">
          <aside className="thread-list">
            <div className="search-field">
              <Search size={15} />
              <input
                aria-label="Search conversations"
                placeholder="Find a conversation…"
                value={search}
                onChange={(e) => setSearch(e.target.value)}
              />
            </div>
            {contacts.map((c) => (
              <section className="contact-threads" key={c.id}>
                <h3>
                  <span className="avatar tiny">
                    {c.name.slice(0, 2).toUpperCase()}
                  </span>
                  {c.name}
                </h3>
                {threads
                  .filter((t) => t.contactId === c.id)
                  .map((t) => {
                    const awaiting = workspace.drafts.filter(
                      (d) => d.threadId === t.id && d.state === "Draft",
                    ).length;
                    return (
                      <button
                        key={t.id}
                        className={`thread-item ${t.id === thread?.id ? "active" : ""}`}
                        style={{ paddingLeft: `${14 + depth(t) * 10}px` }}
                        onClick={() => setSelected(t.id)}
                      >
                        <span>
                          {t.parentThreadId ? (
                            <GitBranch size={13} />
                          ) : (
                            <Mail size={13} />
                          )}
                          <strong>{t.subject}</strong>
                        </span>
                        <small>
                          {formatDate(t.updatedAt)}
                          {awaiting ? ` · ${awaiting} for review` : ""}
                        </small>
                      </button>
                    );
                  })}
              </section>
            ))}
            {!threads.length && (
              <div className="inline-empty">
                No conversations match your search.
              </div>
            )}
          </aside>
          {thread && contact && (
            <section className="conversation-panel">
              <header>
                <div>
                  <div className="conversation-contact">
                    <strong>{contact.name}</strong>
                    <span>{contact.email}</span>
                  </div>
                  <h2>{thread.subject}</h2>
                  <div className="tag-list">
                    <Badge>{contact.language}</Badge>
                    {thread.campaignId && (
                      <Badge>
                        {workspace.campaigns.find(
                          (c) => c.id === thread.campaignId,
                        )?.name || "Campaign"}
                      </Badge>
                    )}
                    {thread.parentThreadId && (
                      <Badge>Conversation branch</Badge>
                    )}
                  </div>
                </div>
                <Button
                  variant="ghost"
                  className="icon-button"
                  aria-label="New conversation branch"
                  title="New conversation branch"
                  onClick={() => open({ kind: "draft", thread, branch: true })}
                >
                  <GitBranch size={18} />
                </Button>
              </header>
              {(contact.summary || contact.relationshipNotes) && (
                <details className="relationship-context">
                  <summary>Relationship context</summary>
                  {contact.summary && (
                    <p className="preserve-lines">{contact.summary}</p>
                  )}
                  {contact.relationshipNotes && (
                    <p className="preserve-lines">
                      {contact.relationshipNotes}
                    </p>
                  )}
                  <small>
                    AI drafts receive this contact’s context, the campaign
                    brief, and recent messages from this thread.
                  </small>
                </details>
              )}
              <div className="conversation-messages">
                {messages.length ? (
                  messages.map((m) => (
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
                      <div className="message-body">{m.body}</div>
                    </article>
                  ))
                ) : (
                  <div className="conversation-empty">
                    <Mail size={25} />
                    <p>
                      This conversation is ready.
                      <br />
                      Messages appear here after delivery or receipt.
                    </p>
                  </div>
                )}
              </div>
              {job && (
                <div
                  className={`job-status ${job.state === "Failed" ? "warning" : ""}`}
                >
                  <Sparkles size={15} />
                  <span>
                    {job.state === "Pending"
                      ? "Reply preparation is queued."
                      : job.state === "Running"
                        ? "Preparing a reply for your review…"
                        : job.detail || `Reply preparation: ${job.state}`}
                  </span>
                </div>
              )}
              {drafts.length > 0 && (
                <div className="conversation-drafts">
                  {drafts.map((d) => (
                    <button
                      key={d.id}
                      onClick={() => open({ kind: "draft", draft: d })}
                    >
                      <FileText size={17} />
                      <span>
                        <strong>{d.subject}</strong>
                        <small>
                          {d.origin} · {d.state}
                        </small>
                      </span>
                      <span>Open draft</span>
                    </button>
                  ))}
                </div>
              )}
              <footer className="conversation-actions">
                <Button
                  variant="primary"
                  onClick={() => open({ kind: "draft", thread })}
                >
                  <EditReplyIcon />
                  Write reply
                </Button>
                <Button
                  disabled={
                    busy ||
                    !messages.some((m) => m.direction === "Inbound") ||
                    job?.state === "Pending" ||
                    job?.state === "Running"
                  }
                  onClick={() =>
                    void mutate(
                      "retry_reply",
                      { threadId: thread.id },
                      "Reply preparation queued.",
                    )
                  }
                >
                  <Sparkles />
                  Prepare reply
                </Button>
                {drafts.some((d) => d.state === "Draft") && (
                  <Button onClick={() => navigate("Approvals")}>
                    Review approvals
                  </Button>
                )}
                {settings.mail.mode.startsWith("Capture") && (
                  <Button
                    variant="ghost"
                    onClick={() => open({ kind: "simulate", thread })}
                  >
                    Test reply
                  </Button>
                )}
              </footer>
            </section>
          )}
        </div>
      )}
    </>
  );
}
function EditReplyIcon() {
  return <Mail size={15} />;
}
