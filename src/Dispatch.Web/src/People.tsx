import { useState } from "react";
import { Edit3, Mail, Plus, Search, ShieldCheck, Tag, X } from "lucide-react";
import { Badge, Button, EmptyState } from "@unasserted/ui";
import { useApp } from "./context";
import { ResizablePanels } from "./WorkspaceLayout";
import {
  ContactEvidence,
  latestProposal,
  reviewDecision,
} from "./ContactReview";
import type { Contact, ContactFilterCriteria, OpenDialog } from "./types";
import {
  contactReviewLabel,
  contactFilterCriteria,
  emptyFilter,
  eligible,
  filterMatches,
  formatDate,
} from "./types";
import "./workflow.css";

export function ContactsView({ open }: { open: OpenDialog }) {
  const { workspace, mutate, busy } = useApp();
  const [criteria, setCriteria] = useState<ContactFilterCriteria>(emptyFilter);
  const [savedFilterId, setSavedFilterId] = useState("");
  const [focused, setFocused] = useState("");
  const [selected, setSelected] = useState<Set<string>>(new Set());
  const contacts = workspace.contacts.filter((c) => filterMatches(c, criteria));
  const contact = contacts.find((c) => c.id === focused) || contacts[0];
  const tags = [...new Set(workspace.contacts.flatMap((c) => c.tags))].sort(
    (a, b) => a.localeCompare(b),
  );
  const regions = [
    ...new Set(workspace.contacts.map((c) => c.region).filter(Boolean)),
  ].sort();
  const languages = [
    ...new Set(workspace.contacts.map((c) => c.language).filter(Boolean)),
  ].sort();
  function change(next: Partial<ContactFilterCriteria>) {
    setCriteria((old) => ({ ...old, ...next }));
    setSavedFilterId("");
  }
  function toggleTag(tag: string) {
    change({
      tagsAll: criteria.tagsAll.includes(tag)
        ? criteria.tagsAll.filter((t) => t !== tag)
        : [...criteria.tagsAll, tag],
    });
  }
  function toggle(id: string, checked: boolean) {
    setSelected((old) => {
      const next = new Set(old);
      checked ? next.add(id) : next.delete(id);
      return next;
    });
  }
  function toggleVisible(checked: boolean) {
    setSelected((old) => {
      const next = new Set(old);
      contacts.forEach((c) => (checked ? next.add(c.id) : next.delete(c.id)));
      return next;
    });
  }
  async function suppress(c: Contact) {
    await mutate(
      "review_contact",
      {
        ...reviewDecision(c),
        suppressed: !c.suppressed,
        suppressionReason: !c.suppressed
          ? "Suppressed by workspace owner."
          : "",
      },
      c.suppressed
        ? "Suppression removed."
        : "Contact suppressed; pending messages cancelled.",
    );
  }
  const left = (
    <div className="contacts-browser">
      <div className="contacts-filter-bar">
        <div className="search-field">
          <Search size={16} />
          <input
            aria-label="Search contacts"
            placeholder="Search contacts…"
            value={criteria.query}
            onChange={(e) => change({ query: e.target.value })}
          />
        </div>
        <select
          aria-label="Saved contact filters"
          value={savedFilterId}
          onChange={(e) => {
            const filter = workspace.savedFilters?.find(
              (f) => f.id === e.target.value,
            );
            setSavedFilterId(e.target.value);
            setCriteria(contactFilterCriteria(filter));
          }}
        >
          <option value="">All contacts / custom filter</option>
          {(workspace.savedFilters || []).map((f) => (
            <option key={f.id} value={f.id}>
              {f.name}
            </option>
          ))}
        </select>
        <Button
          className="small"
          onClick={() =>
            open({
              kind: "saveFilter",
              criteria,
              filter: workspace.savedFilters?.find(
                (f) => f.id === savedFilterId,
              ),
            })
          }
        >
          Save filter
        </Button>
      </div>
      <div className="contact-filter-row">
        <select
          aria-label="Filter region"
          value={criteria.regions[0] || ""}
          onChange={(e) =>
            change({ regions: e.target.value ? [e.target.value] : [] })
          }
        >
          <option value="">All regions</option>
          {regions.map((r) => (
            <option key={r}>{r}</option>
          ))}
        </select>
        <select
          aria-label="Filter language"
          value={criteria.languages[0] || ""}
          onChange={(e) =>
            change({ languages: e.target.value ? [e.target.value] : [] })
          }
        >
          <option value="">All languages</option>
          {languages.map((r) => (
            <option key={r}>{r}</option>
          ))}
        </select>
        <select
          aria-label="Filter review status"
          value={
            criteria.suppressed === true
              ? "Suppressed"
              : criteria.outreachAuthorizations[0] || ""
          }
          onChange={(e) =>
            change(
              e.target.value === "Suppressed"
                ? { suppressed: true, outreachAuthorizations: [] }
                : {
                    suppressed: null,
                    outreachAuthorizations: e.target.value
                      ? [e.target.value]
                      : [],
                  },
            )
          }
        >
          <option value="">All review states</option>
          <option value="Unreviewed">Needs review</option>
          <option value="Approved">Authorized</option>
          <option value="Declined">Not authorized</option>
          <option value="Suppressed">Suppressed</option>
        </select>
        <select
          aria-label="Add tag filter"
          value=""
          onChange={(e) => {
            if (e.target.value) toggleTag(e.target.value);
          }}
        >
          <option value="">Filter by tag…</option>
          {tags
            .filter((t) => !criteria.tagsAll.includes(t))
            .map((t) => (
              <option key={t}>{t}</option>
            ))}
        </select>
      </div>
      <div className="contact-tags-navigation" aria-label="Tag filters">
        <Tag size={14} />
        {(criteria.tagsAll.length ? criteria.tagsAll : tags.slice(0, 9)).map(
          (tag) => (
            <button
              key={tag}
              className={
                criteria.tagsAll.includes(tag)
                  ? "tag-filter active"
                  : "tag-filter"
              }
              aria-pressed={criteria.tagsAll.includes(tag)}
              onClick={() => toggleTag(tag)}
            >
              {tag}
              {criteria.tagsAll.includes(tag) && <X size={11} />}
            </button>
          ),
        )}
        {criteria.tagsAll.length > 0 && (
          <span className="field-hint">Matches all selected tags</span>
        )}
        {!tags.length && (
          <span className="field-hint">
            Add tags to organize your contacts.
          </span>
        )}
      </div>
      <div className="contacts-count-line">
        <span>{contacts.length} matching contacts</span>
        <span>{contacts.filter(eligible).length} authorized</span>
        {criteria.contactIds.length > 0 && (
          <span>Restricted to {criteria.contactIds.length} saved contacts</span>
        )}
        {(criteria.query ||
          criteria.tagsAll.length ||
          criteria.regions.length ||
          criteria.languages.length ||
          criteria.outreachAuthorizations.length ||
          criteria.contactIds.length ||
          criteria.suppressed !== null) && (
          <button
            className="text-button"
            onClick={() => {
              setCriteria(emptyFilter());
              setSavedFilterId("");
            }}
          >
            Clear filters
          </button>
        )}
      </div>
      {selected.size > 0 && (
        <div className="selection-bar">
          <strong>{selected.size} selected</strong>
          <Button
            className="small"
            variant="primary"
            onClick={() =>
              open({ kind: "addToCampaign", contactIds: [...selected] })
            }
          >
            Add to campaign
          </Button>
          <Button
            className="small"
            onClick={() =>
              open({ kind: "reviewContacts", contactIds: [...selected] })
            }
          >
            Review selected
          </Button>
          <Button
            className="small"
            variant="ghost"
            onClick={() => setSelected(new Set())}
          >
            Clear selection
          </Button>
        </div>
      )}
      {!workspace.contacts.length ? (
        <EmptyState
          icon={<Mail />}
          title="Bring your contacts together"
          action={
            <Button variant="primary" onClick={() => open({ kind: "contact" })}>
              <Plus />
              Add contact
            </Button>
          }
        >
          Add a contact or let an agent prepare profiles with sources, tags, and
          proposed review findings. You can prepare a campaign before connecting
          email.
        </EmptyState>
      ) : (
        <div className="table-scroll">
          <table className="workflow-contacts-table">
            <thead>
              <tr>
                <th>
                  <input
                    type="checkbox"
                    aria-label="Select all matching contacts"
                    checked={
                      contacts.length > 0 &&
                      contacts.every((c) => selected.has(c.id))
                    }
                    onChange={(e) => toggleVisible(e.target.checked)}
                  />
                </th>
                <th>Contact</th>
                <th>Tags</th>
                <th>Review</th>
              </tr>
            </thead>
            <tbody>
              {contacts.map((c) => (
                <tr
                  key={c.id}
                  className={c.id === contact?.id ? "selected" : ""}
                >
                  <td>
                    <input
                      type="checkbox"
                      aria-label={`Select ${c.name}`}
                      checked={selected.has(c.id)}
                      onChange={(e) => toggle(c.id, e.target.checked)}
                    />
                  </td>
                  <td>
                    <button
                      className="contact-cell"
                      onClick={() => setFocused(c.id)}
                    >
                      <span>
                        <strong>{c.name}</strong>
                        <small>{c.email}</small>
                        <small>
                          {[c.region, c.language].filter(Boolean).join(" · ")}
                        </small>
                        {c.tags.length > 0 && (
                          <small className="mobile-contact-tags">
                            {c.tags.join(" · ")}
                          </small>
                        )}
                      </span>
                    </button>
                  </td>
                  <td>
                    <div className="tag-list">
                      {c.tags.slice(0, 3).map((t) => (
                        <button
                          className="tag-filter"
                          key={t}
                          onClick={() => toggleTag(t)}
                        >
                          {t}
                        </button>
                      ))}
                      {c.tags.length > 3 && <small>+{c.tags.length - 3}</small>}
                    </div>
                  </td>
                  <td>
                    <button
                      className="review-contact-link"
                      onClick={() =>
                        open({ kind: "reviewContacts", contactIds: [c.id] })
                      }
                    >
                      <Badge
                        tone={
                          eligible(c)
                            ? "good"
                            : c.suppressed ||
                                c.submissionPreference === "NoPitches"
                              ? "warning"
                              : "neutral"
                        }
                      >
                        {contactReviewLabel(c)}
                      </Badge>
                      <span>Review contact</span>
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          {!contacts.length && (
            <div className="inline-empty">No contacts match these filters.</div>
          )}
        </div>
      )}
    </div>
  );
  const right = contact ? (
    <aside className="contact-inspector">
      <div className="inspector-actions">
        <Button
          variant="primary"
          onClick={() =>
            open({ kind: "reviewContacts", contactIds: [contact.id] })
          }
        >
          <ShieldCheck size={15} />
          Review contact
        </Button>
        <Button
          className="icon-button"
          variant="ghost"
          aria-label={`Edit ${contact.name}`}
          onClick={() => open({ kind: "contact", contact })}
        >
          <Edit3 size={16} />
        </Button>
      </div>
      <ContactEvidence
        contact={contact}
        proposal={latestProposal(
          contact,
          workspace.contactReviewProposals || [],
        )}
      />
      <div className="tag-list">
        {contact.tags.map((tag) => (
          <button
            className="tag-filter"
            key={tag}
            onClick={() => toggleTag(tag)}
          >
            {tag}
          </button>
        ))}
      </div>
      <div className="row-actions">
        <Button onClick={() => open({ kind: "draft", contactId: contact.id })}>
          <Mail />
          Write message
        </Button>
        <Button
          onClick={() =>
            open({ kind: "addToCampaign", contactIds: [contact.id] })
          }
        >
          Add contact to campaign
        </Button>
      </div>
      <ContactHistory contact={contact} open={open} />
      <section>
        <Button
          className="small"
          disabled={busy}
          onClick={() => void suppress(contact)}
        >
          {contact.suppressed ? "Remove suppression" : "Suppress contact"}
        </Button>
        {contact.suppressionReason && (
          <p className="field-hint">{contact.suppressionReason}</p>
        )}
      </section>
    </aside>
  ) : (
    <EmptyState title="Choose a contact" icon={<Mail />}>
      Contact evidence and relationship history appear here.
    </EmptyState>
  );
  return (
    <ResizablePanels
      id="dispatch.contacts"
      left={left}
      right={right}
      defaultWidth={620}
      minWidth={320}
    />
  );
}

export function ContactHistory({
  contact,
  open,
}: {
  contact: Contact;
  open: OpenDialog;
}) {
  const { workspace } = useApp();
  const threads = workspace.threads
    .filter((t) => t.contactId === contact.id)
    .slice()
    .sort((a, b) => b.updatedAt.localeCompare(a.updatedAt));
  return (
    <section className="contact-history">
      <h3>All correspondence</h3>
      {threads.length ? (
        threads.map((thread) => (
          <details className="thread-summary" key={thread.id}>
            <summary>
              <span>
                {thread.parentThreadId ? "↳ " : ""}
                {thread.subject}
              </span>
              <small>
                {workspace.campaigns.find((c) => c.id === thread.campaignId)
                  ?.name || "Direct correspondence"}{" "}
                · {formatDate(thread.updatedAt)}
              </small>
            </summary>
            <div>
              {workspace.messages
                .filter((m) => m.threadId === thread.id)
                .slice()
                .sort((a, b) => a.at.localeCompare(b.at))
                .map((message) => (
                  <div className="history-message" key={message.id}>
                    <small>
                      {message.direction} · {formatDate(message.at)}
                      {message.simulated ? " · Simulation" : ""}
                    </small>
                    <p className="preserve-lines">{message.body}</p>
                  </div>
                ))}
              {!workspace.messages.some((m) => m.threadId === thread.id) && (
                <p className="field-hint">
                  Prepared conversation; no email sent or received yet.
                </p>
              )}
              <div className="row-actions">
                <Button
                  className="small"
                  onClick={() => open({ kind: "draft", thread })}
                >
                  Reply in thread
                </Button>
                <Button
                  className="small"
                  onClick={() => open({ kind: "draft", thread, branch: true })}
                >
                  New branch
                </Button>
              </div>
            </div>
          </details>
        ))
      ) : (
        <p className="muted small-text">No correspondence yet.</p>
      )}
    </section>
  );
}

// Compatibility for contextual links to the old Groups view; filters are optional contact tools.
export function GroupsView({ open }: { open: OpenDialog }) {
  const { workspace } = useApp();
  return (
    <div className="saved-filter-list">
      <div className="section-title">
        <h2>Saved contact filters</h2>
        <Button
          onClick={() => open({ kind: "saveFilter", criteria: emptyFilter() })}
        >
          <Plus />
          Save filter
        </Button>
      </div>
      {(workspace.savedFilters || []).map((filter) => (
        <article className="note-card" key={filter.id}>
          <h3>{filter.name}</h3>
          <p>
            {workspace.contacts.filter((c) => filterMatches(c, filter)).length}{" "}
            matching contacts
          </p>
          <Button onClick={() => open({ kind: "saveFilter", filter })}>
            Edit filter
          </Button>
        </article>
      ))}
    </div>
  );
}
