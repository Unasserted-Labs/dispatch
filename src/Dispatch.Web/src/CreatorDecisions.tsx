import { useState } from "react";
import { Button, Field } from "@unasserted/ui";
import { useApp } from "./context";
import { action } from "./api";
import type { Campaign, CampaignStatus, OpenDialog } from "./types";
import { contactReviewLabel, labelState, formatDate } from "./types";
import { ChevronRight } from "lucide-react";
import { latestProposal } from "./ContactReview";

type Preview = {
  contactIds: string[];
  digest: string;
  instructions: string;
  overlap: number;
};
function Source({ url }: { url: string }) {
  return /^https?:[/][/]/i.test(url) ? (
    <a href={url} rel="noopener noreferrer" target="_blank">
      {url}
    </a>
  ) : (
    <span>{url}</span>
  );
}

export function CreatorDecisions({
  campaign: c,
  status,
  open,
}: {
  campaign: Campaign;
  status?: CampaignStatus | null;
  open?: OpenDialog;
}) {
  const { workspace: w, settings, busy, run, mutate, selectFolder } = useApp();
  const [source, setSource] = useState("");
  const [preview, setPreview] = useState<Preview>();
  const [query, setQuery] = useState("");
  const [filter, setFilter] = useState("All");
  const [reason, setReason] = useState("");
  const [marked, setMarked] = useState<string[]>([]);
  const scope = { campaignId: c.id, version: c.version };
  const editable =
    !["Archived", "Released"].includes(c.state) &&
    (status?.canEditMembership ?? true);
  const drafts = w.drafts.filter((d) => d.campaignId === c.id);
  const grants = settings.grants.filter(
    (g) => g.workspaceId === w.id && g.canWrite && !g.revoked,
  );
  const authority = grants.find((g) => g.id === c.selectionGrantId);
  const history = w.selectionHistory.filter((h) => h.campaignId === c.id);
  const current = new Map(history.map((h) => [h.contactId, h]));
  const rows = w.contacts
    .filter(
      (x) =>
        c.contactIds.includes(x.id) ||
        ["Reserve", "Declined"].includes(current.get(x.id)?.choice || ""),
    )
    .map((x) => ({
      ...x,
      choice: current.get(x.id)?.choice || "Candidate",
      drafts: drafts.filter((d) => d.contactId === x.id),
      member: status?.members.find((m) => m.contactId === x.id),
      proposal: latestProposal(x, w.contactReviewProposals),
      routes: w.contactRoutes.filter((r) => r.contactId === x.id),
      held:
        x.routeHold ||
        x.evidenceHold ||
        x.suppressed ||
        x.submissionPreference === "NoPitches" ||
        x.addressStatus === "Invalid",
    }))
    .sort(
      (a, b) =>
        Number(b.held) - Number(a.held) ||
        Number(!!b.proposal) - Number(!!a.proposal),
    );
  const selected = rows.filter((x) => x.choice === "Selected");
  const candidates = rows.filter((x) => x.choice === "Candidate");
  const merge = { sourceId: source, targetId: c.id };
  async function decide(ids: string[], choice: string, note = reason) {
    await mutate(
      "select_creators",
      {
        ...scope,
        items: ids.map((contactId) => ({ contactId, choice, reason: note })),
      },
      "Selection updated. Permissions unchanged.",
    );
  }
  const names = (ids: string[]) =>
    ids.map((id) => w.contacts.find((x) => x.id === id)?.name).join(", ");
  const search = query.trim().toLowerCase();
  const shown = rows.filter(
    (x) =>
      (filter === "All" ||
        filter === x.choice ||
        (filter === "Email" && x.email) ||
        (filter === "Without email" && !x.email) ||
        (filter === "On hold" && x.held) ||
        (filter === "Pending review" && x.proposal)) &&
      [
        x.name,
        x.email,
        x.language,
        x.region,
        ...x.routes.flatMap((r) => [r.kind, r.destination]),
        ...x.tags,
      ].some((value) => value.toLowerCase().includes(search)),
  );
  return (
    <section className="creator-ledger" aria-label="Campaign creators">
      <div className="creator-tools">
        <h3>
          Creators
          {(filter !== "All" || search) && (
            <small>
              {" "}
              · {shown.length} of {rows.length}
            </small>
          )}
        </h3>
        <input
          type="search"
          aria-label="Search campaign creators"
          placeholder="Search creators"
          value={query}
          onChange={(e) => setQuery(e.target.value)}
        />
        <select
          aria-label="Show creators"
          value={filter}
          onChange={(e) => setFilter(e.target.value)}
        >
          {[
            "All",
            "Email",
            "Without email",
            "On hold",
            "Pending review",
            "Selected",
            "Candidate",
            "Reserve",
            "Declined",
          ].map((x) => (
            <option key={x} value={x}>
              {x === "All" ? "All creators" : x}
            </option>
          ))}
        </select>
      </div>
      <div className="creator-counts">
        <span>{selected.length} selected</span>
        {selected.some((x) => !x.email) && (
          <span>
            {selected.filter((x) => x.email).length} selected with email
          </span>
        )}
        <span>{candidates.length} candidates</span>
        {rows.some((x) => x.choice === "Reserve") && (
          <span>
            {rows.filter((x) => x.choice === "Reserve").length} reserves
          </span>
        )}
        {rows.some((x) => x.choice === "Declined") && (
          <span>
            {rows.filter((x) => x.choice === "Declined").length} declined
          </span>
        )}
        {rows.some((x) => x.held) && (
          <span>{rows.filter((x) => x.held).length} on hold</span>
        )}
        {rows.some((x) => x.proposal) && (
          <span>{rows.filter((x) => x.proposal).length} pending reviews</span>
        )}
      </div>
      {editable && (
        <details className="creator-permissions">
          <summary>
            Selection authority ·{" "}
            {authority?.name ||
              (c.selectionGrantId ? "Connection unavailable" : "Owner only")}
          </summary>
          <Field
            label="Selection authority"
            hint="This connection can select creators for this campaign. You retain control over email authorization and sending."
          >
            <select
              disabled={busy}
              value={c.selectionGrantId || ""}
              onChange={(e) =>
                void mutate("delegate_selection", {
                  ...scope,
                  grantId: e.target.value || null,
                })
              }
            >
              <option value="">Owner only</option>
              {c.selectionGrantId && !authority && (
                <option value={c.selectionGrantId} disabled>
                  Connection unavailable
                </option>
              )}
              {grants.map((g) => (
                <option key={g.id} value={g.id}>
                  {g.name}
                </option>
              ))}
            </select>
          </Field>
        </details>
      )}
      {editable && marked.length > 0 && (
        <div className="creator-batch">
          <p>{names(marked)}</p>
          <input
            aria-label="Reason for bulk selection"
            placeholder="Reason for selection"
            value={reason}
            onChange={(e) => setReason(e.target.value)}
          />
          <Button
            disabled={!reason.trim() || busy}
            onClick={() => void decide(marked, "Selected")}
          >
            Select {marked.length} creators
          </Button>
          <Button variant="ghost" onClick={() => setMarked([])}>
            Clear
          </Button>
        </div>
      )}
      {!!shown.length && (
        <div className="creator-columns" aria-hidden="true">
          <span>Creator</span>
          <span>Selection</span>
          <span>Permission</span>
          <span>Messages</span>
        </div>
      )}
      <div className="creator-scroll">
        {shown.map((x) => (
          <div className="creator-line" key={x.id}>
            {editable && x.choice === "Candidate" && (
              <input
                type="checkbox"
                aria-label={"Mark " + x.name}
                checked={marked.includes(x.id)}
                onChange={(e) =>
                  setMarked(
                    e.target.checked
                      ? [...marked, x.id]
                      : marked.filter((id) => id !== x.id),
                  )
                }
              />
            )}
            <details className="creator-row">
              <summary>
                <span>
                  <strong>{x.name}</strong>
                  <small>
                    {x.email ||
                      x.routes.map((r) => r.kind).join(", ") ||
                      "Route needed"}
                  </small>
                </span>
                <span>{x.choice}</span>
                <span>
                  {x.held
                    ? "On hold"
                    : !x.email
                      ? "Manual"
                      : contactReviewLabel(x)}
                </span>
                <span>
                  {x.drafts.length
                    ? [
                        ...new Set(x.drafts.map((d) => labelState(d.state))),
                      ].join(", ")
                    : x.email
                      ? "No draft"
                      : "—"}
                </span>
                <ChevronRight size={14} aria-hidden="true" />
              </summary>
              <div className="creator-inspector">
                <strong>
                  {[x.name, x.language, x.region].filter(Boolean).join(" · ")}
                </strong>
                <p>{x.summary}</p>
                {x.member?.nextSteps.map((step) => <p key={step}>{step}</p>)}
                {x.proposal && (
                  <p>
                    Pending review · {x.proposal.addressStatus} ·{" "}
                    {x.proposal.submissionPreference} · {x.proposal.summary}{" "}
                    {x.proposal.submissionRestrictions}
                  </p>
                )}
                {x.suppressed && <p>Suppressed · {x.suppressionReason}</p>}
                {x.submissionRestrictions && <p>{x.submissionRestrictions}</p>}
                {x.routes.map((r, i) => (
                  <p key={i}>
                    {r.kind} · <Source url={r.destination} /> · {r.status} ·{" "}
                    <Source url={r.source} /> {r.notes}
                    {editable &&
                      r.kind === "Email" &&
                      r.destination === x.email &&
                      r.status !== "Observed" && (
                        <Button
                          disabled={busy}
                          onClick={() => {
                            if (
                              window.confirm(
                                "Confirm you verified this source and want to lift the email route hold. Contact permission remains separate.",
                              )
                            )
                              void mutate("save_contact_route", {
                                ...r,
                                status: "Observed",
                              });
                          }}
                        >
                          Mark source verified
                        </Button>
                      )}
                  </p>
                ))}
                {x.sources
                  .filter(
                    (s) =>
                      ![
                        ...x.reviewEvidence,
                        ...(x.proposal?.evidence || []),
                      ].some((e) => e.url === s),
                  )
                  .map((s) => (
                    <p key={s}>
                      <Source url={s} />
                    </p>
                  ))}
                {[...x.reviewEvidence, ...(x.proposal?.evidence || [])].map(
                  (e, i) => (
                    <p key={i}>
                      <Source url={e.url} /> {e.note}
                    </p>
                  ),
                )}
                {history
                  .filter((h) => h.contactId === x.id)
                  .reverse()
                  .map((h, i) => (
                    <p key={i}>
                      {h.choice} · {h.actor} · {formatDate(h.at)} · {h.reason}{" "}
                      {h.evidence.map((url) => (
                        <Source url={url} key={url} />
                      ))}
                    </p>
                  ))}
                {x.drafts.map((d) => (
                  <div className="creator-message" key={d.id}>
                    <strong>
                      {d.subject || "No subject"} · {labelState(d.state)}
                    </strong>
                    <p className="preserve-lines">{d.body}</p>
                  </div>
                ))}
                {open && (
                  <div className="row-actions">
                    <Button
                      className="small"
                      onClick={() =>
                        open({ kind: "reviewContacts", contactIds: [x.id] })
                      }
                    >
                      Review contact
                    </Button>
                    {editable && x.choice === "Candidate" && (
                      <Button
                        variant="ghost"
                        className="small"
                        disabled={busy}
                        onClick={() => {
                          if (
                            window.confirm(
                              "Remove " +
                                x.name +
                                " from this campaign? Any attached draft will be detached.",
                            )
                          )
                            void mutate(
                              "remove_campaign_contacts",
                              { ...scope, contactIds: [x.id] },
                              "Contact removed from campaign.",
                            );
                        }}
                      >
                        Remove from campaign
                      </Button>
                    )}
                  </div>
                )}
                {editable && (
                  <ChoiceEditor
                    current={x.choice}
                    busy={busy}
                    decide={(choice, reason) => decide([x.id], choice, reason)}
                  />
                )}
              </div>
            </details>
          </div>
        ))}
        {!shown.length && (
          <p className="field-hint">
            {rows.length
              ? "No matching creators."
              : "No creators in this campaign yet."}
          </p>
        )}
      </div>
      {editable && !w.drafts.some((d) => d.campaignId === c.id) && (
        <details>
          <summary>Merge or archive planning campaigns</summary>
          <Field label="Merge into this campaign">
            <select
              value={source}
              onChange={(e) => {
                setSource(e.target.value);
                setPreview(undefined);
              }}
            >
              <option value="">Choose a source</option>
              {w.campaigns
                .filter((x) => x.id !== c.id && x.state === "Planning")
                .map((x) => (
                  <option key={x.id} value={x.id}>
                    {x.name}
                  </option>
                ))}
            </select>
          </Field>
          <Button
            disabled={!source || busy}
            onClick={async () =>
              setPreview(
                await run(() => action<Preview>(w.id, "preview_merge", merge)),
              )
            }
          >
            Preview merge
          </Button>
          {preview && (
            <div>
              <p>
                {preview.contactIds.length} members · {preview.overlap} shared
              </p>
              <p>{names(preview.contactIds)}</p>
              <p className="preserve-lines">{preview.instructions}</p>
              <Button
                disabled={busy}
                onClick={() =>
                  void mutate("apply_merge", {
                    ...merge,
                    digest: preview.digest,
                  })
                }
              >
                Merge and archive source
              </Button>
            </div>
          )}
          <Button
            disabled={busy}
            onClick={async () => {
              if (
                window.confirm(
                  "Archive " + c.name + " and retain its history?",
                ) &&
                (await mutate("archive_campaign", scope))
              )
                selectFolder(null);
            }}
          >
            Archive this campaign
          </Button>
        </details>
      )}
    </section>
  );
}

function ChoiceEditor({
  current,
  busy,
  decide,
}: {
  current: string;
  busy: boolean;
  decide: (choice: string, reason: string) => Promise<void>;
}) {
  const [note, setNote] = useState("");
  return (
    <details className="creator-choice">
      <summary>Change selection</summary>
      <Field label="Reason for selection or reversal">
        <input value={note} onChange={(e) => setNote(e.target.value)} />
      </Field>
      <div className="row-actions">
        {["Selected", "Reserve", "Declined", "Candidate"]
          .filter((y) => y !== current)
          .map((y) => (
            <Button
              key={y}
              className="small"
              disabled={busy || !note.trim()}
              onClick={() => void decide(y, note)}
            >
              {y === "Candidate" ? "Return to candidates" : y}
            </Button>
          ))}
      </div>
    </details>
  );
}
