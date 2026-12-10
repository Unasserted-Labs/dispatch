import { useState } from "react";
import {
  ArrowUpRight,
  Edit3,
  Layers,
  Mail,
  Plus,
  Search,
  ShieldCheck,
  Users,
} from "lucide-react";
import { Badge, Button, EmptyState } from "@unasserted/ui";
import { useApp } from "./context";
import type { OpenDialog } from "./types";
import { eligible, formatDate, matches } from "./types";

export function ContactsView({ open }: { open: OpenDialog }) {
  const { workspace, mutate, busy } = useApp();
  const [search, setSearch] = useState("");
  const [selected, setSelected] = useState("");
  const contacts = workspace.contacts.filter((c) =>
    [c.name, c.email, c.region, c.language, ...c.tags, ...c.genres]
      .join(" ")
      .toLowerCase()
      .includes(search.toLowerCase()),
  );
  const contact = contacts.find((c) => c.id === selected) || contacts[0];
  if (!workspace.contacts.length)
    return (
      <EmptyState
        icon={<Users />}
        title="Start with a relationship"
        action={
          <Button variant="primary" onClick={() => open({ kind: "contact" })}>
            <Plus />
            Add your first contact
          </Button>
        }
      >
        Add someone directly, or connect an agent to bring in researched
        contacts and source links.
      </EmptyState>
    );
  return (
    <>
      <div className="list-toolbar">
        <div className="search-field">
          <Search size={16} />
          <input
            aria-label="Search contacts"
            placeholder="Search names, tags, regions…"
            value={search}
            onChange={(e) => setSearch(e.target.value)}
          />
        </div>
        <span className="muted small-text">
          {contacts.length} contacts ·{" "}
          {workspace.contacts.filter(eligible).length} eligible
        </span>
      </div>
      <div className="people-layout">
        <div className="table-scroll">
          <table className="contacts-table">
            <thead>
              <tr>
                <th>Contact</th>
                <th>Audience</th>
                <th>Outreach</th>
              </tr>
            </thead>
            <tbody>
              {contacts.map((c) => (
                <tr
                  key={c.id}
                  className={c.id === contact?.id ? "selected" : ""}
                >
                  <td>
                    <button
                      className="contact-cell"
                      onClick={() => setSelected(c.id)}
                    >
                      <span className="avatar">
                        {c.name.slice(0, 2).toUpperCase()}
                      </span>
                      <span>
                        <strong>{c.name}</strong>
                        <small>{c.email}</small>
                      </span>
                    </button>
                  </td>
                  <td>
                    <span>{c.region || "—"}</span>
                    <small className="block">
                      {c.language}{" "}
                      {c.tags.length
                        ? `· ${c.tags.slice(0, 2).join(", ")}`
                        : ""}
                    </small>
                  </td>
                  <td>
                    <Badge
                      tone={c.suppressed || !eligible(c) ? "warning" : "good"}
                    >
                      {c.suppressed
                        ? "Suppressed"
                        : eligible(c)
                          ? "Eligible"
                          : "Needs review"}
                    </Badge>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          {!contacts.length && (
            <div className="inline-empty">No contacts match your search.</div>
          )}
        </div>
        {contact && (
          <aside className="detail-panel">
            <header>
              <div className="avatar large">
                {contact.name.slice(0, 2).toUpperCase()}
              </div>
              <Button
                variant="ghost"
                className="icon-button"
                aria-label={`Edit ${contact.name}`}
                onClick={() => open({ kind: "contact", contact })}
              >
                <Edit3 size={16} />
              </Button>
            </header>
            <h2>{contact.name}</h2>
            <p className="muted break-word">{contact.email}</p>
            <div className="tag-list">
              {[...contact.tags, ...contact.genres].map((tag, index) => (
                <Badge key={`${tag}:${index}`}>{tag}</Badge>
              ))}
            </div>
            <Button
              className="full-width"
              onClick={() => open({ kind: "draft", contactId: contact.id })}
            >
              <Mail />
              Write a message
            </Button>
            <section>
              <h3>Relationship</h3>
              <p className="preserve-lines">
                {contact.relationshipNotes || "No relationship notes yet."}
              </p>
            </section>
            <section>
              <h3>Research summary</h3>
              <p className="preserve-lines">
                {contact.summary || "No research summary yet."}
              </p>
              {contact.sources.length > 0 && (
                <div className="source-links">
                  {contact.sources.map((url, i) => (
                    <a key={url} href={url} target="_blank" rel="noreferrer">
                      Source {i + 1} · {new URL(url).hostname}
                      <ArrowUpRight size={12} />
                    </a>
                  ))}
                </div>
              )}
            </section>
            <section>
              <h3>
                <ShieldCheck size={15} />
                Contact basis
              </h3>
              <p>
                {contact.contactBasis === "Unknown"
                  ? "Awaiting your review"
                  : contact.contactBasis
                      .replace("ExistingRelationship", "Existing relationship")
                      .replace("OptedIn", "Opted in")}
              </p>
              {contact.basisNote && <p>{contact.basisNote}</p>}
              <Button
                className="small"
                disabled={busy}
                onClick={() =>
                  void mutate(
                    "set_contact_policy",
                    {
                      id: contact.id,
                      version: contact.version,
                      contactBasis: contact.contactBasis,
                      basisNote: contact.basisNote,
                      suppressed: !contact.suppressed,
                    },
                    contact.suppressed
                      ? "Suppression removed. Related drafts require review."
                      : "Contact suppressed. Pending outreach cancelled.",
                  )
                }
              >
                {contact.suppressed
                  ? "Remove suppression"
                  : "Suppress outreach"}
              </Button>
            </section>
            <section>
              <h3>Conversation history</h3>
              {workspace.threads.filter((t) => t.contactId === contact.id)
                .length ? (
                workspace.threads
                  .filter((t) => t.contactId === contact.id)
                  .map((t) => (
                    <details className="thread-summary" key={t.id}>
                      <summary>
                        <span>
                          {t.parentThreadId ? "↳ " : ""}
                          {t.subject}
                        </span>
                        <small>{formatDate(t.updatedAt)}</small>
                      </summary>
                      <div>
                        {workspace.messages
                          .filter((m) => m.threadId === t.id)
                          .map((m) => (
                            <div className="history-message" key={m.id}>
                              <small>
                                {m.direction} · {formatDate(m.at)}
                                {m.simulated ? " · Simulation" : ""}
                              </small>
                              <p className="preserve-lines">{m.body}</p>
                            </div>
                          ))}
                        {!workspace.messages.some(
                          (m) => m.threadId === t.id,
                        ) && (
                          <small>No correspondence sent or received yet.</small>
                        )}
                        <Button
                          className="small"
                          onClick={() => open({ kind: "draft", thread: t })}
                        >
                          Write reply
                        </Button>
                      </div>
                    </details>
                  ))
              ) : (
                <p>No conversations yet.</p>
              )}
            </section>
          </aside>
        )}
      </div>
    </>
  );
}

export function GroupsView({ open }: { open: OpenDialog }) {
  const { workspace } = useApp();
  const [expanded, setExpanded] = useState("");
  if (!workspace.groups.length)
    return (
      <EmptyState
        icon={<Layers />}
        title="Build an audience once"
        action={
          <Button variant="primary" onClick={() => open({ kind: "group" })}>
            <Plus />
            Create your first group
          </Button>
        }
      >
        Combine language, region, tags, and interests. Your groups are ready
        whenever you start another campaign.
      </EmptyState>
    );
  return (
    <div className="group-grid">
      {workspace.groups.map((g) => {
        const members = workspace.contacts.filter((c) => matches(c, g));
        return (
          <article className="group-card" key={g.id}>
            <header>
              <span className="card-icon">
                <Layers size={19} />
              </span>
              <Badge>
                {g.contactIds.length ? "Selected contacts" : "Dynamic audience"}
              </Badge>
              <Button
                variant="ghost"
                className="icon-button"
                aria-label={`Edit ${g.name}`}
                onClick={() => open({ kind: "group", group: g })}
              >
                <Edit3 size={16} />
              </Button>
            </header>
            <h2>{g.name}</h2>
            <div className="group-count">
              <strong>{members.length}</strong>
              <span>contacts · {members.filter(eligible).length} eligible</span>
            </div>
            <div className="tag-list">
              {[
                g.language && `Language: ${g.language}`,
                g.region && `Region: ${g.region}`,
                ...g.tags,
                ...g.genres,
              ]
                .filter(Boolean)
                .map((tag, i) => (
                  <Badge key={i}>{tag}</Badge>
                ))}
              {!g.language &&
                !g.region &&
                !g.tags.length &&
                !g.genres.length && (
                  <small>
                    {g.contactIds.length
                      ? "Selected contacts, without additional filters"
                      : "All contacts in this workspace"}
                  </small>
                )}
            </div>
            <footer>
              <Button
                variant="ghost"
                className="small"
                onClick={() => setExpanded(expanded === g.id ? "" : g.id)}
              >
                {expanded === g.id ? "Hide members" : "View members"}
              </Button>
              <small>
                {workspace.campaigns.filter((c) => c.groupId === g.id).length}{" "}
                campaigns
              </small>
            </footer>
            {expanded === g.id && (
              <div className="member-list">
                {members.length ? (
                  members.map((c) => (
                    <div key={c.id}>
                      <span>
                        {c.name}
                        <small>{c.email}</small>
                      </span>
                      <Badge tone={eligible(c) ? "good" : "warning"}>
                        {eligible(c) ? "Eligible" : "Needs review"}
                      </Badge>
                    </div>
                  ))
                ) : (
                  <p>No matching contacts yet.</p>
                )}
              </div>
            )}
          </article>
        );
      })}
    </div>
  );
}
