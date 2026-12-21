import { CreatorResearch } from "./Outreach";
import { useEffect, useRef, useState } from "react";
import {
  ArrowLeft,
  ArrowUpRight,
  Edit3,
  Mail,
  Plus,
  Search,
  ShieldCheck,
  X,
} from "lucide-react";
import { Button, EmptyState } from "@unasserted/ui";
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
import "./people-minimal.css";

export function ContactsView({
  open,
  initialContactId = "",
}: {
  open: OpenDialog;
  initialContactId?: string;
}) {
  const { workspace, mutate, busy } = useApp();
  const [criteria, setCriteria] = useState<ContactFilterCriteria>(emptyFilter);
  const [savedFilterId, setSavedFilterId] = useState("");
  const [focused, setFocused] = useState(initialContactId);
  const list = useRef<HTMLDivElement>(null);
  const inspector = useRef<HTMLElement>(null);
  const [section, setSection] = useState("Profile");
  const [selected, setSelected] = useState<Set<string>>(new Set());
  const contacts = workspace.contacts.filter((c) => filterMatches(c, criteria));
  const contact = contacts.find((c) => c.id === focused) || contacts[0];
  const platforms = new Map<string, Set<string>>();
  for (const channel of workspace.creatorChannels) {
    const names = platforms.get(channel.contactId) ?? new Set<string>();
    names.add(channel.platform);
    platforms.set(channel.contactId, names);
  }
  // Keep the selected creator visible when arriving from global search.
  useEffect(() => {
    if (!initialContactId) return;
    list.current
      ?.querySelector(".contact-cell[aria-current=true]")
      ?.scrollIntoView({ block: "nearest" });
    if (window.matchMedia("(max-width: 1140px)").matches) {
      inspector.current?.scrollIntoView({ block: "start" });
    }
  }, [initialContactId]);
  function inspect(id: string) {
    setFocused(id);
    if (window.matchMedia("(max-width: 1140px)").matches) {
      inspector.current?.focus({ preventScroll: true });
      inspector.current?.scrollIntoView({ block: "start" });
    }
  }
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
    <div className="contacts-browser people-list" ref={list}>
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
          <option value="">All contacts</option>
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
          <option value="">All permissions</option>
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
          <option value="">All tags</option>
          {tags
            .filter((t) => !criteria.tagsAll.includes(t))
            .map((t) => (
              <option key={t}>{t}</option>
            ))}
        </select>
      </div>
      {criteria.tagsAll.length > 0 && (
        <div className="contact-tags-navigation" aria-label="Tag filters">
          {criteria.tagsAll.map((tag) => (
            <button
              key={tag}
              className="tag-filter active"
              aria-label={`Remove tag filter ${tag}`}
              onClick={() => toggleTag(tag)}
            >
              {tag}
              <X size={11} />
            </button>
          ))}
        </div>
      )}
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
          title="No contacts yet"
          action={
            <Button variant="primary" onClick={() => open({ kind: "contact" })}>
              <Plus />
              Add contact
            </Button>
          }
        >
          Profiles added here or through MCP will appear in this list.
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
                <th>Platform</th>
                <th>Language</th>
                <th>Email status</th>
              </tr>
            </thead>
            <tbody>
              {contacts.map((c, index) => {
                const active = c.id === contact?.id;
                const platform = [...(platforms.get(c.id) ?? [])].join(", ");
                const status = c.suppressed
                  ? "Suppressed"
                  : c.evidenceHold || c.routeHold
                    ? "On hold"
                    : c.email
                      ? contactReviewLabel(c)
                      : "No email";
                return (
                  <tr
                    key={c.id}
                    className={active ? "selected" : ""}
                    onClick={(event) => {
                      if (!(event.target as Element).closest("input,button"))
                        inspect(c.id);
                    }}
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
                        aria-current={active}
                        onClick={() => inspect(c.id)}
                        onKeyDown={(event) => {
                          if (
                            event.key !== "ArrowUp" &&
                            event.key !== "ArrowDown"
                          )
                            return;
                          event.preventDefault();
                          const next =
                            index + (event.key === "ArrowUp" ? -1 : 1);
                          if (!contacts[next]) return;
                          setFocused(contacts[next].id);
                          list.current
                            ?.querySelectorAll<HTMLButtonElement>(
                              ".contact-cell",
                            )
                            [next]?.focus();
                        }}
                      >
                        <span>
                          <strong>{c.name}</strong>
                          <small>
                            {c.email || c.region || platform || "—"}
                          </small>
                        </span>
                      </button>
                    </td>
                    <td title={platform}>{platform || "—"}</td>
                    <td title={c.region}>{c.language || "—"}</td>
                    <td>
                      <button
                        className="review-contact-link"
                        title={`Review ${c.name}`}
                        onClick={() =>
                          open({ kind: "reviewContacts", contactIds: [c.id] })
                        }
                      >
                        {status}
                      </button>
                    </td>
                  </tr>
                );
              })}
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
    <aside
      className="contact-inspector people-detail"
      aria-label={contact.name}
      tabIndex={-1}
      ref={inspector}
    >
      <button
        className="people-back"
        onClick={() => {
          list.current
            ?.querySelector<HTMLButtonElement>(
              ".contact-cell[aria-current=true]",
            )
            ?.focus();
          list.current?.scrollIntoView({ block: "start" });
        }}
      >
        <ArrowLeft size={14} /> All contacts
      </button>
      <div className="people-tabs" role="group" aria-label="Contact details">
        {["Profile", "Campaigns & decisions", "Correspondence"].map((label) => (
          <button
            key={label}
            aria-pressed={section === label}
            onClick={() => setSection(label)}
          >
            {label}
          </button>
        ))}
      </div>
      {section !== "Profile" && <h2>{contact.name}</h2>}
      {section === "Profile" && (
        <>
          <div className="inspector-actions">
            <Button
              className="small"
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
              title="Edit contact"
              onClick={() => open({ kind: "contact", contact })}
            >
              <Edit3 size={15} />
            </Button>
            {contact.email && (
              <Button
                className="icon-button"
                variant="ghost"
                aria-label="Write message"
                title="Write message"
                onClick={() => open({ kind: "draft", contactId: contact.id })}
              >
                <Mail size={15} />
              </Button>
            )}
          </div>
          <ContactEvidence
            contact={contact}
            proposal={latestProposal(contact, workspace.contactReviewProposals)}
          />
          <ContactRoutes contact={contact} />
          <div className="tag-list">
            {contact.tags.map((tag) => (
              <button
                className="tag-filter"
                key={tag}
                aria-pressed={criteria.tagsAll.includes(tag)}
                onClick={() => toggleTag(tag)}
              >
                {tag}
              </button>
            ))}
          </div>
          <CreatorResearch key={contact.id} contact={contact} />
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
        </>
      )}
      {section === "Campaigns & decisions" && (
        <CampaignHistory contact={contact} open={open} />
      )}
      {section === "Correspondence" && (
        <ContactHistory key={contact.id} contact={contact} open={open} />
      )}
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
      defaultWidth={680}
      minWidth={320}
    />
  );
}

function ContactRoutes({ contact }: { contact: Contact }) {
  const { workspace } = useApp();
  const routes = workspace.contactRoutes.filter(
    (r) => r.contactId === contact.id,
  );
  return (
    <section className="people-routes">
      <h3>Contact routes</h3>
      <small>
        {[contact.language, contact.region].filter(Boolean).join(" · ")}
      </small>
      {routes.map((route) => (
        <div key={JSON.stringify([route.kind, route.destination])}>
          <strong>
            {route.kind} · {route.status}
          </strong>
          {/^https?:\/\//i.test(route.destination) ? (
            <a href={route.destination} target="_blank" rel="noreferrer">
              {route.destination}
            </a>
          ) : (
            <p>{route.destination}</p>
          )}
          {route.notes && <p>{route.notes}</p>}
          {/^https?:\/\//i.test(route.source) && (
            <a href={route.source} target="_blank" rel="noreferrer">
              Source <ArrowUpRight size={13} />
            </a>
          )}
        </div>
      ))}
      {!routes.length && (
        <p>{contact.email ? "Email only" : "No route recorded"}</p>
      )}
    </section>
  );
}

function CampaignHistory({
  contact,
  open,
}: {
  contact: Contact;
  open: OpenDialog;
}) {
  const { workspace, selectCampaign } = useApp();
  const history = workspace.selectionHistory.filter(
    (h) => h.contactId === contact.id,
  );
  const campaigns = workspace.campaigns.filter(
    (c) =>
      c.contactIds.includes(contact.id) ||
      history.some((h) => h.campaignId === c.id),
  );
  const proposals = workspace.contactReviewProposals.filter(
    (p) => p.contactId === contact.id,
  );
  return (
    <section className="people-history">
      <Button
        className="small"
        onClick={() =>
          open({ kind: "addToCampaign", contactIds: [contact.id] })
        }
      >
        <Plus size={14} /> Add contact to campaign
      </Button>
      {!campaigns.length && <p>No campaign history yet.</p>}
      {campaigns.map((campaign) => {
        const decisions = history
          .filter((h) => h.campaignId === campaign.id)
          .reverse();
        return (
          <article key={campaign.id}>
            <button onClick={() => selectCampaign(campaign.id)}>
              {campaign.name} <ArrowUpRight size={14} />
            </button>
            <p>
              {campaign.state} · {decisions[0]?.choice || "Candidate"}
              {!campaign.contactIds.includes(contact.id) &&
                " · Outside audience"}
            </p>
            {decisions.map((d, i) => (
              <div key={i}>
                <small>
                  {d.choice} · {d.actor} · {formatDate(d.at)}
                </small>
                <p>{d.reason}</p>
                {d.evidence
                  .filter((url) => /^https?:\/\//i.test(url))
                  .map((url) => (
                    <a key={url} href={url} target="_blank" rel="noreferrer">
                      {url}
                    </a>
                  ))}
              </div>
            ))}
          </article>
        );
      })}
      <h3>Contact review</h3>
      {contact.reviewedAt && (
        <small>
          {contact.reviewedBy} · {formatDate(contact.reviewedAt)}
        </small>
      )}
      <p>{contactReviewLabel(contact)}</p>
      {contact.reviewNote && <p>{contact.reviewNote}</p>}
      {proposals.reverse().map((p) => (
        <details key={p.id}>
          <summary>
            {p.status} · {p.proposedBy} · {formatDate(p.proposedAt)}
          </summary>
          <p>
            {p.email} · {p.addressStatus} · {p.submissionPreference}
          </p>
          <p>{p.summary}</p>
          {p.submissionRestrictions && <p>{p.submissionRestrictions}</p>}
          {p.evidence.map((e, i) => (
            <p key={i}>
              {/^https?:\/\//i.test(e.url) && (
                <a href={e.url} target="_blank" rel="noreferrer">
                  {e.url}
                </a>
              )}
              {e.note}
            </p>
          ))}
          {p.reviewedAt && (
            <small>
              {p.reviewedBy} · {formatDate(p.reviewedAt)}
            </small>
          )}
        </details>
      ))}
    </section>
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
