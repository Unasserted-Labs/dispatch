import { useState } from "react";
import {
  Check,
  ChevronLeft,
  ChevronRight,
  FileText,
  Send,
  X,
} from "lucide-react";
import { Badge, Button, EmptyState, Field } from "@unasserted/ui";
import { useApp } from "./context";
import { InlineContactReview } from "./ContactReview";
import type { CampaignStatus, Contact, Draft, OpenDialog } from "./types";
import { dateInput, eligible, labelState, terminal } from "./types";
import "./workflow.css";

export function DraftReviewEditor({
  draft,
  open,
  onApproved,
  onSkipped,
  compact = false,
  needsReapproval = draft.needsReapproval ?? false,
}: {
  draft: Draft;
  open: OpenDialog;
  onApproved?: () => void;
  onSkipped?: () => void;
  compact?: boolean;
  needsReapproval?: boolean;
}) {
  const { workspace, mutate, busy } = useApp();
  const contact = workspace.contacts.find((c) => c.id === draft.contactId);
  const thread = workspace.threads.find((t) => t.id === draft.threadId);
  const [baseline, setBaseline] = useState(draft);
  const campaign = workspace.campaigns.find((c) => c.id === baseline.campaignId);
  const product = workspace.products.find((p) => p.id === baseline.productId);
  const sample = workspace.contentSamples.find((s) => s.id === baseline.contentId);
  const [subject, setSubject] = useState(draft.subject);
  const [body, setBody] = useState(draft.body);
  const [schedule, setSchedule] = useState(dateInput(draft.notBefore));
  const changed =
    subject !== baseline.subject ||
    body !== baseline.body ||
    schedule !== dateInput(baseline.notBefore);
  const changedElsewhere = draft.version !== baseline.version;
  const stale =
    contact?.email !== baseline.to ||
    thread?.version !== baseline.contextVersion;
  const readOnly = terminal(draft.state);
  function loadCurrent(current: Draft) {
    setBaseline(current);
    setSubject(current.subject);
    setBody(current.body);
    setSchedule(dateInput(current.notBefore));
  }
  async function save() {
    if (changedElsewhere) return;
    const result = await mutate<Draft>(
      "save_draft",
      {
        id: baseline.id,
        version: baseline.version,
        subject,
        body,
        notBefore: schedule ? new Date(schedule).toISOString() : null,
      },
      "Draft saved. Approval is a separate decision.",
    );
    if (result) loadCurrent(result);
    return result;
  }
  async function approve() {
    if (changedElsewhere) return;
    const current = changed || stale ? await save() : baseline;
    if (!current) return;
    const result = await mutate<Draft>(
      "approve_draft",
      { id: current.id, version: current.version },
      "Message approved and held for release.",
    );
    if (result) {
      loadCurrent(result);
      onApproved?.();
    }
  }
  async function reject() {
    const result = await mutate<Draft>(
      "cancel_draft",
      { id: baseline.id, version: baseline.version },
      "Draft rejected; nothing was sent.",
    );
    if (result) {
      loadCurrent(result);
      onSkipped?.();
    }
  }
  return (
    <section
      className={`inline-draft-editor ${compact ? "compact" : ""}`}
      aria-label={`Draft for ${contact?.name || draft.to}`}
    >
      <header>
        <div>
          <span className="eyebrow">MESSAGE REVIEW</span>
          <h3>{contact?.name || draft.to}</h3>
          <p>{draft.to}</p>
        </div>
        <Badge tone={draft.state === "Approved" ? "good" : "neutral"}>
          {labelState(draft.state)}
        </Badge>
      </header>
      <div className="draft-origin-line">
        <FileText size={13} />
        <span>{draft.origin}</span>
        {campaign && <span>· {campaign.name}</span>}
        {baseline.locale && <span>· {baseline.locale}</span>}
      </div>
      {(product || sample || baseline.summary) && (
        <div className="inline-note">
          {product && (
            <p>
              Prepared for {product.name} · Revision {baseline.productVersion}
              {(campaign?.productId !== product.id ||
                product.version !== baseline.productVersion ||
                !product.approved) && (
                <strong> · Product changed. Check the copy against the current facts.</strong>
              )}
            </p>
          )}
          {sample && (
            <p>
              Cited work{" "}
              <a href={sample.url} target="_blank" rel="noreferrer">
                {sample.title}
              </a>
            </p>
          )}
          {baseline.summary && (
            <p>
              <strong>Original preparation note</strong> · {baseline.summary}
            </p>
          )}
        </div>
      )}
      {changedElsewhere && (
        <div className="inline-note changed-since-opened" role="status">
          <strong>This draft changed since you opened it.</strong>
          <p>
            Your edits remain below. Copy anything you want to retain before
            loading the latest version.
          </p>
          <Button className="small" onClick={() => loadCurrent(draft)}>
            Reload latest draft
          </Button>
        </div>
      )}
      {contact && !eligible(contact) && (
        <div className="inline-note">
          <strong>Contact review is still needed.</strong> You can prepare and
          edit this message now. Authorize outreach separately before approving
          it.
        </div>
      )}
      {needsReapproval && (
        <div className="inline-note">
          Delivery settings changed after this message was approved. Review it
          again to approve the current sender and delivery mode.
        </div>
      )}
      {stale && !readOnly && !changedElsewhere && (
        <div className="inline-note">
          The conversation or recipient changed since this draft. Saving or
          approving records your review against the current context.
        </div>
      )}
      <div className="form-fields flush">
        <Field label="Message subject">
          <input
            maxLength={300}
            required
            readOnly={readOnly}
            value={subject}
            onChange={(e) => setSubject(e.target.value)}
          />
        </Field>
        <Field label="Message body">
          <textarea
            rows={compact ? 7 : 12}
            required
            maxLength={30000}
            readOnly={readOnly}
            value={body}
            onChange={(e) => setBody(e.target.value)}
          />
        </Field>
        <Field
          label="Earliest delivery"
          hint="Optional, in your local time zone. Release is always explicit."
        >
          <input
            type="datetime-local"
            disabled={readOnly}
            value={schedule}
            onChange={(e) => setSchedule(e.target.value)}
          />
        </Field>
      </div>
      {changed && draft.state === "Approved" && (
        <p className="field-hint">
          Changing an approved message revokes that approval when you save.
        </p>
      )}
      <footer className="inline-approval-actions">
        {!readOnly && (
          <Button
            disabled={
              busy || changedElsewhere || !body.trim() || !subject.trim()
            }
            onClick={() => void save()}
          >
            Save draft
          </Button>
        )}
        {!readOnly &&
          draft.state !== "Queued" &&
          draft.state !== "Cancelled" &&
          (draft.state !== "Approved" ||
            changed ||
            stale ||
            needsReapproval) && (
            <Button
              variant="primary"
              disabled={
                busy ||
                changedElsewhere ||
                !contact ||
                !eligible(contact) ||
                !subject.trim() ||
                !body.trim()
              }
              onClick={() => void approve()}
            >
              <Check size={15} />
              {onApproved ? "Approve & next" : "Approve message"}
            </Button>
          )}
        {draft.state === "Approved" &&
          !changed &&
          !stale &&
          !needsReapproval && (
            <Button
              variant="primary"
              disabled={busy || changedElsewhere}
              onClick={() => open({ kind: "release", drafts: [draft] })}
            >
              <Send size={14} />
              Release approved message
            </Button>
          )}
        {!readOnly && draft.state !== "Cancelled" && (
          <Button
            variant="ghost"
            disabled={busy || changedElsewhere}
            onClick={() => void reject()}
          >
            <X size={14} />
            Reject draft
          </Button>
        )}
        {onSkipped && (
          <Button variant="ghost" disabled={busy} onClick={onSkipped}>
            Skip for now
          </Button>
        )}
      </footer>
    </section>
  );
}

export function CampaignReviewQueue({
  contactIds,
  campaignId,
  open,
  status,
}: {
  contactIds: string[];
  campaignId: string;
  open: OpenDialog;
  status?: CampaignStatus | null;
}) {
  const { workspace } = useApp();
  const [index, setIndex] = useState(0);
  const [draftId, setDraftId] = useState("");
  const [filter, setFilter] = useState("Pending");
  const members = contactIds
    .map((id) => workspace.contacts.find((c) => c.id === id))
    .filter((c): c is Contact => !!c);
  const queue = members.filter(
    (c) =>
      filter === "All" ||
      !eligible(c) ||
      workspace.drafts.some(
        (d) =>
          d.campaignId === campaignId &&
          d.contactId === c.id &&
          ["Draft", "Cancelled"].includes(d.state),
      ) ||
      status?.members
        .find((m) => m.contactId === c.id)
        ?.blockers.includes("stale_approval") ||
      !workspace.drafts.some(
        (d) => d.campaignId === campaignId && d.contactId === c.id,
      ),
  );
  const position = Math.min(index, Math.max(0, queue.length - 1));
  const contact = queue[position];
  const drafts = contact
    ? workspace.drafts.filter(
        (d) => d.campaignId === campaignId && d.contactId === contact.id,
      )
    : [];
  const draft =
    drafts.find((d) => d.id === draftId) ||
    drafts.find((d) => d.state === "Draft") ||
    drafts[0];
  function advance() {
    setIndex((old) => (queue.length ? (old + 1) % queue.length : 0));
    setDraftId("");
  }
  function approved() {
    setDraftId("");
    if (filter === "All") advance();
  }
  return (
    <div className="campaign-review-queue">
      <div className="review-queue-toolbar">
        <div>
          <strong>
            {queue.length}{" "}
            {filter === "All" ? "contacts" : "contacts needing attention"}
          </strong>
          <span>Review the evidence and message together.</span>
        </div>
        <select
          aria-label="Review queue filter"
          value={filter}
          onChange={(e) => {
            setFilter(e.target.value);
            setIndex(0);
            setDraftId("");
          }}
        >
          <option value="Pending">Needs attention</option>
          <option value="All">All campaign contacts</option>
        </select>
        <div className="queue-pagination">
          <Button
            className="icon-button"
            aria-label="Previous contact"
            disabled={position === 0}
            onClick={() => {
              setIndex(Math.max(0, position - 1));
              setDraftId("");
            }}
          >
            <ChevronLeft size={17} />
          </Button>
          <span>
            {queue.length ? position + 1 : 0} / {queue.length}
          </span>
          <Button
            className="icon-button"
            aria-label="Next contact"
            disabled={position >= queue.length - 1}
            onClick={advance}
          >
            <ChevronRight size={17} />
          </Button>
        </div>
      </div>
      {!contact ? (
        <EmptyState icon={<Check />} title="The review queue is clear">
          Approved messages are held in Delivery until you explicitly release
          them. You can switch to all campaign contacts to revisit a decision.
        </EmptyState>
      ) : (
        <div className="unified-review-layout">
          <div className="review-evidence-pane">
            <InlineContactReview key={contact.id} contact={contact} />
          </div>
          <div className="review-message-pane">
            {drafts.length > 1 && (
              <Field label="Draft in this conversation">
                <select
                  value={draft?.id || ""}
                  onChange={(e) => setDraftId(e.target.value)}
                >
                  {drafts.map((d) => (
                    <option key={d.id} value={d.id}>
                      {d.subject} · {labelState(d.state)}
                    </option>
                  ))}
                </select>
              </Field>
            )}
            {draft ? (
              <DraftReviewEditor
                key={draft.id}
                draft={draft}
                open={open}
                needsReapproval={status?.members
                  .find((m) => m.contactId === contact.id)
                  ?.blockers.includes("stale_approval")}
                onApproved={approved}
                onSkipped={advance}
              />
            ) : (
              <EmptyState
                icon={<FileText />}
                title="No message prepared yet"
                action={
                  <>
                    <Button
                      variant="primary"
                      onClick={() =>
                        open({
                          kind: "draft",
                          contactId: contact.id,
                          campaignId,
                        })
                      }
                    >
                      Write campaign draft
                    </Button>
                    <Button variant="ghost" onClick={advance}>
                      Skip for now
                    </Button>
                  </>
                }
              >
                Prepare a message here, attach an existing draft, or let your
                agent write one. Contact review can be completed independently.
              </EmptyState>
            )}
          </div>
        </div>
      )}
    </div>
  );
}
