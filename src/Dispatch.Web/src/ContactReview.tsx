import { useState } from "react";
import { ArrowUpRight, Check, Plus, ShieldCheck, X } from "lucide-react";
import { Badge, Button, Field, Modal } from "@unasserted/ui";
import { useApp } from "./context";
import type {
  Contact,
  ContactReviewProposal,
  EvidenceReference,
} from "./types";
import { contactReviewLabel, eligible, formatDate } from "./types";
import "./workflow.css";

export interface ReviewDecision {
  id: string;
  version: number;
  addressStatus: Contact["addressStatus"];
  submissionPreference: Contact["submissionPreference"];
  outreachAuthorization: Contact["outreachAuthorization"];
  reviewEvidence: EvidenceReference[];
  reviewNote: string;
  submissionRestrictions: string;
  contactBasis: string;
  suppressed: boolean;
  suppressionReason: string;
  proposalId?: string;
}
export function latestProposal(
  contact: Contact,
  proposals: ContactReviewProposal[],
) {
  return proposals
    .filter(
      (p) =>
        p.contactId === contact.id &&
        p.status === "Pending" &&
        p.email === contact.email,
    )
    .at(-1);
}
export function reviewDecision(
  contact: Contact,
  proposal?: ContactReviewProposal,
): ReviewDecision {
  return {
    id: contact.id,
    version: contact.version,
    addressStatus:
      proposal?.addressStatus || contact.addressStatus || "Unverified",
    submissionPreference:
      proposal?.submissionPreference ||
      contact.submissionPreference ||
      "Unknown",
    outreachAuthorization: contact.outreachAuthorization || "Unreviewed",
    reviewEvidence: (proposal?.evidence?.length
      ? proposal.evidence
      : contact.reviewEvidence?.length
        ? contact.reviewEvidence
        : contact.sources.map((url) => ({ url, note: "" }))
    ).map((e) => ({ ...e })),
    reviewNote: contact.reviewNote || "",
    submissionRestrictions:
      proposal?.submissionRestrictions ?? contact.submissionRestrictions ?? "",
    contactBasis: contact.contactBasis || "Unknown",
    suppressed: contact.suppressed,
    suppressionReason: contact.suppressionReason || "",
    ...(proposal ? { proposalId: proposal.id } : {}),
  };
}
export const addressLabels = {
  Unverified: "Not verified",
  Verified: "Verified professional address",
  Invalid: "Invalid / unsuitable address",
};
export const preferenceLabels = {
  Unknown: "No published submission policy found",
  OpenToPitches: "Relevant pitches explicitly welcome",
  OptInOnly: "Contact only with prior opt-in",
  NoPitches: "Do not send pitches",
};

export function ContactEvidence({
  contact,
  proposal,
  showHistory = false,
}: {
  contact: Contact;
  proposal?: ContactReviewProposal;
  showHistory?: boolean;
}) {
  const { workspace } = useApp();
  const previous = workspace.audit
    .filter(
      (a) =>
        a.entityId === contact.id && a.action.startsWith("previous_email:"),
    )
    .at(-1)
    ?.action.slice("previous_email:".length);
  const history = workspace.threads
    .filter((t) => t.contactId === contact.id)
    .slice()
    .sort((a, b) => b.updatedAt.localeCompare(a.updatedAt));
  const evidence = proposal?.evidence?.length
    ? proposal.evidence
    : contact.reviewEvidence?.length
      ? contact.reviewEvidence
      : contact.sources.map((url) => ({ url, note: "" }));
  return (
    <div className="contact-evidence">
      <div className="review-contact-heading">
        <span className="avatar">{contact.name.slice(0, 2).toUpperCase()}</span>
        <div>
          <strong>{contact.name}</strong>
          <span>
            {!contact.reviewedAt &&
              previous &&
              previous !== contact.email &&
              previous + " → "}
            {contact.email}
          </span>
        </div>
        <Badge tone={eligible(contact) ? "good" : "neutral"}>
          {contactReviewLabel(contact)}
        </Badge>
      </div>
      <dl className="evidence-facts">
        <div>
          <dt>Address</dt>
          <dd>{addressLabels[contact.addressStatus] || "Not verified"}</dd>
        </div>
        <div>
          <dt>Recipient preference</dt>
          <dd>
            {preferenceLabels[contact.submissionPreference] ||
              preferenceLabels.Unknown}
          </dd>
        </div>
        <div>
          <dt>Your authorization</dt>
          <dd>
            {contact.outreachAuthorization === "Approved"
              ? "Authorized"
              : contact.outreachAuthorization === "Declined"
                ? "Declined"
                : "Awaiting your decision"}
          </dd>
        </div>
      </dl>
      {proposal && (
        <div className="proposal-handoff">
          <span className="eyebrow">AGENT PROPOSAL · NOT AUTHORIZATION</span>
          <p>
            {proposal.summary ||
              "The agent prepared these findings for your review."}
          </p>
          <div className="tag-list">
            {contact.evidenceHold && (
              <strong>Outreach paused pending review</strong>
            )}
            {contact.addressStatus !== proposal.addressStatus && (
              <span>{addressLabels[contact.addressStatus]} → </span>
            )}
            <Badge>{addressLabels[proposal.addressStatus]}</Badge>
            {contact.submissionPreference !== proposal.submissionPreference && (
              <span>{preferenceLabels[contact.submissionPreference]} → </span>
            )}
            {contact.submissionRestrictions !==
              proposal.submissionRestrictions && (
              <p>
                Restrictions changed from{" "}
                {contact.submissionRestrictions || "none"} to{" "}
                {proposal.submissionRestrictions || "none"}
              </p>
            )}
            <Badge>{preferenceLabels[proposal.submissionPreference]}</Badge>
          </div>
          <small>
            {proposal.proposedBy} · {formatDate(proposal.proposedAt)}
          </small>
        </div>
      )}
      <section>
        <h3>Research & fit</h3>
        <p className="preserve-lines">
          {contact.summary || "No research summary has been provided."}
        </p>
      </section>
      {(contact.submissionRestrictions || proposal?.submissionRestrictions) && (
        <section>
          <h3>Submission restrictions</h3>
          <p className="preserve-lines">
            {proposal?.submissionRestrictions || contact.submissionRestrictions}
          </p>
        </section>
      )}
      <section>
        <h3>Source evidence</h3>
        {evidence.length ? (
          <div className="evidence-links">
            {evidence.map((e, index) => (
              <div key={`${index}:${e.url}`}>
                {e.url && (
                  <a href={e.url} target="_blank" rel="noreferrer">
                    {safeHost(e.url)}
                    <ArrowUpRight size={13} />
                  </a>
                )}
                {e.note && <p>{e.note}</p>}
              </div>
            ))}
          </div>
        ) : (
          <p>No supporting source has been recorded yet.</p>
        )}
      </section>
      {contact.relationshipNotes && (
        <section>
          <h3>Relationship notes</h3>
          <p className="preserve-lines">{contact.relationshipNotes}</p>
        </section>
      )}
      {showHistory && !!history.length && (
        <section>
          <h3>Relationship history</h3>
          <div className="relationship-review-history">
            {history.map((t) => {
              const messages = workspace.messages.filter(
                (m) => m.threadId === t.id,
              );
              return (
                <div key={t.id}>
                  <strong>{t.subject || "Untitled conversation"}</strong>
                  <small>
                    {workspace.campaigns.find((c) => c.id === t.campaignId)
                      ?.name || "Direct correspondence"}
                    {t.parentThreadId ? " · Branch" : ""} · {messages.length}{" "}
                    messages · {formatDate(t.updatedAt)}
                  </small>
                  {messages.length > 0 && (
                    <details>
                      <summary>Read conversation</summary>
                      {messages.map((m) => (
                        <p key={m.id} className="preserve-lines">
                          <strong>
                            {m.direction === "Inbound" ? contact.name : "You"} ·{" "}
                            {formatDate(m.at)}
                          </strong>
                          {"\n"}
                          {m.body}
                        </p>
                      ))}
                    </details>
                  )}
                </div>
              );
            })}
          </div>
        </section>
      )}
      {contact.reviewNote && (
        <section>
          <h3>Your review note</h3>
          <p className="preserve-lines">{contact.reviewNote}</p>
        </section>
      )}
    </div>
  );
}
function safeHost(url: string) {
  try {
    return new URL(url).hostname;
  } catch {
    return url;
  }
}

export function ReviewFields({
  value,
  onChange,
  compact = false,
}: {
  value: ReviewDecision;
  onChange: (value: ReviewDecision) => void;
  compact?: boolean;
}) {
  const change = <K extends keyof ReviewDecision>(
    key: K,
    next: ReviewDecision[K],
  ) => onChange({ ...value, [key]: next });
  return (
    <div className={`contact-review-fields ${compact ? "compact" : ""}`}>
      <div className="field-grid">
        <Field label="Address verification">
          <select
            value={value.addressStatus}
            onChange={(e) =>
              change(
                "addressStatus",
                e.target.value as Contact["addressStatus"],
              )
            }
          >
            {Object.entries(addressLabels).map(([id, label]) => (
              <option key={id} value={id}>
                {label}
              </option>
            ))}
          </select>
        </Field>
        <Field label="Recipient submission preference">
          <select
            value={value.submissionPreference}
            onChange={(e) =>
              change(
                "submissionPreference",
                e.target.value as Contact["submissionPreference"],
              )
            }
          >
            {Object.entries(preferenceLabels).map(([id, label]) => (
              <option key={id} value={id}>
                {label}
              </option>
            ))}
          </select>
        </Field>
      </div>
      {value.submissionPreference === "OptInOnly" && (
        <label className="check-row">
          <input
            type="checkbox"
            checked={value.contactBasis === "OptedIn"}
            onChange={(e) =>
              change("contactBasis", e.target.checked ? "OptedIn" : "Unknown")
            }
          />
          <span>
            The recipient has opted in
            <small>
              Record the evidence below. A published address alone does not
              establish opt-in.
            </small>
          </span>
        </label>
      )}
      <Field label="Submission restrictions">
        <textarea
          rows={2}
          maxLength={3000}
          value={value.submissionRestrictions}
          onChange={(e) => change("submissionRestrictions", e.target.value)}
          placeholder="Scope, preferred channel, limits, or instructions from the recipient."
        />
      </Field>
      <div className="review-evidence-editor">
        <div className="section-title">
          <h3>Evidence supporting this review</h3>
          <Button
            className="small"
            onClick={() =>
              change("reviewEvidence", [
                ...value.reviewEvidence,
                { url: "", note: "" },
              ])
            }
          >
            <Plus size={13} />
            Add source
          </Button>
        </div>
        {value.reviewEvidence.map((e, index) => (
          <div className="evidence-edit-row" key={index}>
            <Field label={`Source ${index + 1} URL`}>
              <input
                type="url"
                value={e.url}
                onChange={(event) =>
                  change(
                    "reviewEvidence",
                    value.reviewEvidence.map((item, i) =>
                      i === index ? { ...item, url: event.target.value } : item,
                    ),
                  )
                }
                placeholder="https://…"
              />
            </Field>
            <Field label={`Source ${index + 1} evidence`}>
              <input
                value={e.note}
                onChange={(event) =>
                  change(
                    "reviewEvidence",
                    value.reviewEvidence.map((item, i) =>
                      i === index
                        ? { ...item, note: event.target.value }
                        : item,
                    ),
                  )
                }
                placeholder="What this source establishes"
              />
            </Field>
            <Button
              className="icon-button"
              variant="ghost"
              aria-label={`Remove source ${index + 1}`}
              onClick={() =>
                change(
                  "reviewEvidence",
                  value.reviewEvidence.filter((_, i) => i !== index),
                )
              }
            >
              <X size={14} />
            </Button>
          </div>
        ))}
      </div>
      <Field label="Review note">
        <textarea
          rows={2}
          value={value.reviewNote}
          maxLength={4000}
          onChange={(e) => change("reviewNote", e.target.value)}
          placeholder="Why this contact is suitable, what you verified, and any uncertainty."
        />
      </Field>
      <Field
        label="Your outreach decision"
        hint="This authorizes contact only. Each message still requires your approval and release."
      >
        <select
          value={value.outreachAuthorization}
          onChange={(e) =>
            change(
              "outreachAuthorization",
              e.target.value as Contact["outreachAuthorization"],
            )
          }
        >
          <option value="Unreviewed">Leave for review</option>
          <option
            value="Approved"
            disabled={
              value.submissionPreference === "NoPitches" ||
              value.addressStatus === "Invalid" ||
              value.suppressed
            }
          >
            Authorize relevant outreach
          </option>
          <option value="Declined">Do not authorize outreach</option>
        </select>
      </Field>
      {value.submissionPreference === "Unknown" && (
        <p className="field-hint">
          No published policy is recorded. You can authorize relevant outreach
          based on the evidence without claiming the recipient invited it.
        </p>
      )}
      {value.suppressed && (
        <p className="inline-note">
          This contact is suppressed. Remove suppression deliberately from the
          contact profile before authorizing outreach.
        </p>
      )}
    </div>
  );
}

export function ContactReviewDialog({
  contactIds,
  onClose,
}: {
  contactIds: string[];
  onClose: () => void;
}) {
  const { workspace, mutate, busy } = useApp();
  const contacts = contactIds
    .map((id) => workspace.contacts.find((c) => c.id === id))
    .filter((c): c is Contact => !!c);
  const [decisions, setDecisions] = useState(() =>
    Object.fromEntries(
      contacts.map((c) => [
        c.id,
        reviewDecision(
          c,
          latestProposal(c, workspace.contactReviewProposals || []),
        ),
      ]),
    ),
  );
  const [included, setIncluded] = useState(() => new Set(contactIds));
  const [active, setActive] = useState(contactIds[0] || "");
  const current = contacts.find((c) => c.id === active) || contacts[0];
  const decision = current ? decisions[current.id] : undefined;
  const changedContacts = contacts.filter(
    (c) => included.has(c.id) && decisions[c.id]?.version !== c.version,
  );
  function reloadChanged() {
    setDecisions((old) => ({
      ...old,
      ...Object.fromEntries(
        changedContacts.map((c) => [
          c.id,
          reviewDecision(
            c,
            latestProposal(c, workspace.contactReviewProposals || []),
          ),
        ]),
      ),
    }));
  }
  async function save() {
    const items = contacts
      .filter((c) => included.has(c.id))
      .map((c) => ({
        ...decisions[c.id],
        reviewEvidence: decisions[c.id].reviewEvidence
          .filter((e) => e.url.trim() || e.note.trim())
          .map((e) => ({ ...e, url: e.url.trim() })),
      }));
    if (!items.length || changedContacts.length) return;
    if (
      await mutate(
        contactIds.length === 1 ? "review_contact" : "review_contacts",
        contactIds.length === 1 ? items[0] : { items },
        `${items.length} contact review${items.length === 1 ? "" : "s"} saved. Message approval remains separate.`,
      )
    )
      onClose();
  }
  function authorizeReviewed() {
    setDecisions((old) =>
      Object.fromEntries(
        Object.entries(old).map(([id, value]) => [
          id,
          included.has(id) &&
          value.addressStatus !== "Invalid" &&
          value.submissionPreference !== "NoPitches" &&
          !value.suppressed &&
          (value.submissionPreference !== "OptInOnly" ||
            value.contactBasis === "OptedIn")
            ? { ...value, outreachAuthorization: "Approved" }
            : value,
        ]),
      ),
    );
  }
  return (
    <Modal
      title={
        contacts.length === 1
          ? "Review contact"
          : `Review ${contacts.length} contacts`
      }
      description="Verify the source, recipient preference, and your authorization as separate decisions."
      onClose={onClose}
      wide
    >
      <div className="review-dialog-body">
        {changedContacts.length > 0 && (
          <div className="inline-note changed-since-opened" role="status">
            <strong>
              {changedContacts.length} contact review
              {changedContacts.length === 1 ? "" : "s"} changed since you opened
              this review.
            </strong>
            <p>
              Your edits remain below. Copy anything you want to retain before
              reloading the changed contacts; other contact decisions stay
              intact.
            </p>
            <Button className="small" onClick={reloadChanged}>
              Reload changed contact reviews
            </Button>
          </div>
        )}
        {contacts.length > 1 && (
          <>
            <div className="bulk-review-toolbar">
              <span>
                {included.size} selected · individual evidence is preserved
              </span>
              <Button
                className="small"
                disabled={busy}
                onClick={authorizeReviewed}
              >
                Authorize selected contacts
              </Button>
            </div>
            <div className="bulk-review-layout">
              <div className="review-person-list">
                {contacts.map((c) => (
                  <div
                    key={c.id}
                    className={c.id === current?.id ? "active" : ""}
                  >
                    <input
                      type="checkbox"
                      checked={included.has(c.id)}
                      aria-label={`Include ${c.name} in review`}
                      onChange={(e) =>
                        setIncluded((old) => {
                          const next = new Set(old);
                          e.target.checked ? next.add(c.id) : next.delete(c.id);
                          return next;
                        })
                      }
                    />
                    <button onClick={() => setActive(c.id)}>
                      <strong>{c.name}</strong>
                      <small>
                        {decisions[c.id]?.outreachAuthorization === "Approved"
                          ? "Authorize"
                          : decisions[c.id]?.outreachAuthorization ===
                              "Declined"
                            ? "Decline"
                            : "Keep for review"}
                      </small>
                    </button>
                  </div>
                ))}
              </div>
              <div>
                {current && decision && (
                  <>
                    <ContactEvidence
                      contact={current}
                      proposal={latestProposal(
                        current,
                        workspace.contactReviewProposals || [],
                      )}
                    />
                    <ReviewFields
                      value={decision}
                      onChange={(value) =>
                        setDecisions((old) => ({ ...old, [current.id]: value }))
                      }
                    />
                  </>
                )}
              </div>
            </div>
          </>
        )}
        {contacts.length === 1 && current && decision && (
          <>
            <ContactEvidence
              contact={current}
              proposal={latestProposal(
                current,
                workspace.contactReviewProposals || [],
              )}
            />
            <ReviewFields
              value={decision}
              onChange={(value) =>
                setDecisions((old) => ({ ...old, [current.id]: value }))
              }
            />
          </>
        )}
        {!contacts.length && (
          <p>These contacts are no longer available in this workspace.</p>
        )}
      </div>
      <footer className="form-footer">
        <Button onClick={onClose}>Cancel</Button>
        <Button
          variant="primary"
          disabled={busy || !included.size || changedContacts.length > 0}
          onClick={() => void save()}
        >
          <ShieldCheck size={15} />
          Save {contacts.length > 1 ? "selected reviews" : "review"}
        </Button>
      </footer>
    </Modal>
  );
}

export function InlineContactReview({
  contact,
  onSaved,
}: {
  contact: Contact;
  onSaved?: () => void;
}) {
  const { workspace, mutate, busy } = useApp();
  const proposal = latestProposal(
    contact,
    workspace.contactReviewProposals || [],
  );
  const [decision, setDecision] = useState(() =>
    reviewDecision(contact, proposal),
  );
  const changedElsewhere = decision.version !== contact.version;
  async function save() {
    if (changedElsewhere) return;
    const result = await mutate<Contact>(
      "review_contact",
      {
        ...decision,
        reviewEvidence: decision.reviewEvidence.filter(
          (e) => e.url.trim() || e.note.trim(),
        ),
      },
      "Contact decision saved. Review the message separately.",
    );
    if (result) {
      setDecision(reviewDecision(result));
      onSaved?.();
    }
  }
  return (
    <div className="inline-contact-review">
      <ContactEvidence contact={contact} proposal={proposal} showHistory />
      {proposal && !changedElsewhere && (
        <Button
          disabled={busy}
          onClick={async () => {
            const result = await mutate<Contact>(
              "review_contact",
              {
                id: contact.id,
                version: contact.version,
                proposalId: proposal.id,
                rejectProposal: true,
              },
              "Proposal rejected. Prior decision retained.",
            );
            if (result) setDecision(reviewDecision(result));
          }}
        >
          Reject proposal and keep prior decision
        </Button>
      )}
      {changedElsewhere && (
        <div className="inline-note changed-since-opened" role="status">
          <strong>This contact changed since you opened the review.</strong>
          <p>
            Your edits remain below. Copy anything you want to retain before
            loading the current facts.
          </p>
          <Button
            className="small"
            onClick={() => setDecision(reviewDecision(contact, proposal))}
          >
            Reload latest contact review
          </Button>
        </div>
      )}
      {proposal && !changedElsewhere && decision.proposalId !== proposal.id && (
        <div className="inline-note">
          <p>
            A new agent proposal is available. You can use its findings as a
            starting point; your outreach decision stays separate.
          </p>
          <Button
            className="small"
            onClick={() => setDecision(reviewDecision(contact, proposal))}
          >
            Use agent findings
          </Button>
        </div>
      )}
      <details className="review-decision-details" open={!eligible(contact)}>
        <summary>
          <ShieldCheck size={15} />
          {eligible(contact)
            ? "Change contact review"
            : "Review and authorize this contact"}
        </summary>
        <ReviewFields value={decision} onChange={setDecision} />
        <Button
          variant="primary"
          disabled={busy || changedElsewhere}
          onClick={() => void save()}
        >
          <Check size={14} />
          Save contact decision
        </Button>
      </details>
    </div>
  );
}
