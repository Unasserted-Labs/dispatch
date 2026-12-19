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

export function InboxView({
  open,
  navigate,
  campaignId,
}: {
  open: OpenDialog;
  navigate: (page: Page) => void;
  campaignId?: string;
}) {
  const { workspace, settings, mutate, busy } = useApp();
  const [selectedContact, setSelectedContact] = useState("");
  const [threadId, setThreadId] = useState("");
  const [query, setQuery] = useState("");
  const [category, setCategory] = useState("Correspondence");
  const allowedThreads = workspace.threads.filter(
    (t) => !campaignId || t.campaignId === campaignId,
  );
  const contacts = workspace.contacts.filter(
    (c) =>
      (category !== "Needs decision" || allowedThreads.some((t) => t.contactId === c.id && workspace.messages.some((m) => m.threadId === t.id && m.needsDecision))) &&
      (!campaignId || allowedThreads.some((t) => t.contactId === c.id)) &&
      `${c.name} ${c.email} ${c.tags.join(" ")}`
        .toLowerCase()
        .includes(query.toLowerCase()),
  );
  const contact = contacts.find((c) => c.id === selectedContact) || contacts[0];
  const threads = allowedThreads
    .filter((t) => t.contactId === contact?.id)
    .slice()
    .sort((a, b) => b.updatedAt.localeCompare(a.updatedAt));
  const selectedThread = threads.find((t) => t.id === threadId);
  const messages = workspace.messages
    .filter(
      (m) =>
        threads.some((t) => t.id === m.threadId) &&
        (!selectedThread || m.threadId === selectedThread.id),
    )
    .slice()
    .sort((a, b) => a.at.localeCompare(b.at));
  const drafts = workspace.drafts.filter(
    (d) =>
      d.contactId === contact?.id &&
      (!campaignId || d.campaignId === campaignId) &&
      (!selectedThread || d.threadId === selectedThread.id) &&
      ["Draft", "Approved", "Queued"].includes(d.state),
  );
  const jobs = workspace.replyJobs.filter(
    (j) =>
      threads.some((t) => t.id === j.threadId) &&
      (!selectedThread || j.threadId === selectedThread.id),
  );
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
          placeholder="Find a contact…"
          value={query}
          onChange={(e) => setQuery(e.target.value)}
        />
      </div>
      {contacts.map((c) => {
        const ownThreads = allowedThreads
          .filter((t) => t.contactId === c.id)
          .slice()
          .sort((a, b) => b.updatedAt.localeCompare(a.updatedAt));
        const count = workspace.drafts.filter(
          (d) =>
            d.contactId === c.id &&
            (!campaignId || d.campaignId === campaignId) &&
            d.state === "Draft",
        ).length;
        return (
          <section className="relationship-tree" key={c.id}>
            <button
              className={`relationship-root ${contact?.id === c.id && !selectedThread ? "active" : ""}`}
              onClick={() => selectContact(c.id)}
            >
              <span className="avatar tiny">
                {c.name.slice(0, 2).toUpperCase()}
              </span>
              <span>
                <strong>{c.name}</strong>
                <small>
                  {ownThreads.length} conversations
                  {count ? ` · ${count} drafts for review` : ""}
                </small>
              </span>
            </button>
            {contact?.id === c.id && (
              <div className="relationship-threads">
                {ownThreads.map((t) => (
                  <button
                    key={t.id}
                    className={selectedThread?.id === t.id ? "active" : ""}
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
          <span className="eyebrow">
            {selectedThread ? "CONVERSATION" : "CONTACT ROOT"}
          </span>
          <h2>{selectedThread?.subject || contact.name}</h2>
          <p>
            {contact.name} · {contact.email}
          </p>
          <div className="tag-list">
            <Badge>{contact.language}</Badge>
            {selectedThread?.campaignId && (
              <Badge>
                {workspace.campaigns.find(
                  (c) => c.id === selectedThread.campaignId,
                )?.name || "Campaign"}
              </Badge>
            )}
          </div>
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
        <summary>Contact evidence & relationship context</summary>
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
          const t = threads.find((t) => t.id === m.threadId)!;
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
                  onClick={() => setThreadId(t.id)}
                >
                  {t.subject}
                  <span>
                    {workspace.campaigns.find((c) => c.id === t.campaignId)
                      ?.name || "Direct correspondence"}
                  </span>
                </button>
              )}
              {m.intent && <Badge>{m.intent}</Badge>}
              {m.needsDecision && <Button disabled={busy} onClick={() => void mutate("resolve_decision", {id:m.id,version:m.version}, "Marked reviewed.")}>Mark reviewed</Button>}
              <div className="message-body">{m.body}</div>
            </article>
          );
        })}
        {!messages.length && (
          <div className="conversation-empty">
            <Inbox size={25} />
            <p>
              {selectedThread
                ? "This conversation is prepared. Messages appear after receipt or delivery."
                : "No messages sent or received yet. Drafts and separate conversations remain attached to this contact."}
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
      <footer className="conversation-actions">
        <Button
          variant="primary"
          onClick={() =>
            open(
              selectedThread
                ? { kind: "draft", thread: selectedThread }
                : { kind: "draft", contactId: contact.id, campaignId, newConversation: true },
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
    </section>
  ) : (
    <EmptyState
      icon={<Mail />}
      title="Choose a contact"
      action={
        <Button onClick={() => navigate("Contacts")}>Open contacts</Button>
      }
    >
      Your contact’s chronological history and individual conversation branches
      appear here.
    </EmptyState>
  );
  return (
    <div className="correspondence-workspace">
      <div className="list-toolbar">
        <div className="queue-tabs" role="tablist" aria-label="Inbox category">
          {["Correspondence", "Needs decision", "Needs routing"].map((value) => (
            <button
              key={value}
              role="tab"
              aria-selected={category === value}
              className={category === value ? "active" : ""}
              onClick={() => setCategory(value)}
            >
              {value}
              {value === "Needs decision" && <span>{workspace.messages.filter(m => m.needsDecision && allowedThreads.some(t => t.id === m.threadId)).length}</span>}
              {value === "Needs routing" && (
                <span>{workspace.quarantine.length}</span>
              )}
            </button>
          ))}
        </div>
        <span className="field-hint">
          {settings.mail.receiveEnabled &&
          settings.app.mailboxWorkspace === workspace.id
            ? "Monitoring this workspace"
            : settings.mail.receiveEnabled && settings.app.mailboxWorkspace
              ? "Mailbox routes to another workspace"
              : "Mailbox connection is optional until delivery"}
        </span>
      </div>
      {category === "Needs routing" ? (
        <div className="draft-list">
          {workspace.quarantine.length ? (
            workspace.quarantine.map((item) => (
              <article className="draft-card" key={item.id}>
                <header>
                  <div>
                    <strong>{item.direction === "Outbound" ? "To " + item.to : item.from}</strong>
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
          title="Your correspondence starts with a contact"
          action={
            <Button variant="primary" onClick={() => navigate("Contacts")}>
              <Plus />
              Add contact
            </Button>
          }
        >
          Keep separate campaigns and conversations under one relationship
          history. Agents receive only the relevant contact and conversation
          context.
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
          defaultWidth={320}
          minWidth={260}
        />
      )}
    </div>
  );
}
function CheckInboxIcon() {
  return <FileText size={24} />;
}
