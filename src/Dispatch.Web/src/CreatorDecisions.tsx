import { useState } from "react";
import { Button, Badge, Field } from "@unasserted/ui";
import { useApp } from "./context";
import { action } from "./api";
import type { Campaign } from "./types";
import { latestProposal } from "./ContactReview";

type Preview = {
  contactIds: string[];
  digest: string;
  instructions: string;
  overlap: number;
};
export function CreatorDecisions({ campaign: c }: { campaign: Campaign }) {
  const { workspace: w, settings, busy, run, mutate, selectFolder } = useApp();
  const [source, setSource] = useState("");
  const [preview, setPreview] = useState<Preview>();
  const [filter, setFilter] = useState("All");
  const [reason, setReason] = useState("");
  const [marked, setMarked] = useState<string[]>([]);
  const scope = { campaignId: c.id, version: c.version };
  const editable = !["Archived", "Released"].includes(c.state);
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
  async function decide(ids: string[], choice: string) {
    await mutate(
      "select_creators",
      {
        ...scope,
        items: ids.map((contactId) => ({ contactId, choice, reason })),
      },
      "Selection updated. Permissions unchanged.",
    );
  }
  const names = (ids: string[]) =>
    ids.map((id) => w.contacts.find((x) => x.id === id)?.name).join(", ");
  return (
    <section className="campaign-brief">
      <h3>Creator selection</h3>
      <div className="tag-list">
        <Badge>{selected.length} selected</Badge>
        <Badge>{selected.filter((x) => x.email).length} with email</Badge>
        <Badge>{candidates.length} candidates</Badge>
        <Badge>
          {rows.filter((x) => x.choice === "Reserve").length} reserves
        </Badge>
        <Badge>{rows.filter((x) => x.held).length} on hold</Badge>
        <Badge>{rows.filter((x) => x.proposal).length} pending reviews</Badge>
      </div>
      <details>
        <summary>Review creators and evidence</summary>
        <p>
          Selection records fit only. Email approval and sending are separate.
        </p>
        {editable && (
          <>
            <Field label="Selection authority">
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
                {settings.grants
                  .filter(
                    (g) => g.workspaceId === w.id && g.canWrite && !g.revoked,
                  )
                  .map((g) => (
                    <option key={g.id} value={g.id}>
                      {g.name}
                    </option>
                  ))}
              </select>
            </Field>
            <Field label="Reason for selection or reversal">
              <input
                value={reason}
                onChange={(e) => setReason(e.target.value)}
              />
            </Field>
          </>
        )}
        <Field label="Show creators">
          <select value={filter} onChange={(e) => setFilter(e.target.value)}>
            {[
              "All",
              "Email",
              "Without email",
              "On hold",
              "Selected",
              "Candidate",
              "Reserve",
              "Declined",
            ].map((x) => (
              <option key={x}>{x}</option>
            ))}
          </select>
        </Field>
        {marked.length > 0 && editable && (
          <div>
            <p>{names(marked)}</p>
            <Button
              disabled={!reason.trim() || busy}
              onClick={() => void decide(marked, "Selected")}
            >
              Select {marked.length} creators
            </Button>
          </div>
        )}
        {rows
          .filter(
            (x) =>
              filter === "All" ||
              filter === x.choice ||
              (filter === "Email" && x.email) ||
              (filter === "Without email" && !x.email) ||
              (filter === "On hold" && x.held),
          )
          .map((x) => (
            <div key={x.id}>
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
              <details>
                <summary>
                  {x.name} · {x.choice} ·{" "}
                  {x.email ||
                    x.routes.map((r) => r.kind).join(", ") ||
                    "Route needed"}{" "}
                  {x.held && " · On hold"}
                </summary>
                <p>
                  {x.language} {x.proposal?.summary}
                </p>
                {x.routes.map((r, i) => (
                  <p key={i}>
                    {r.kind} · {r.destination} · {r.status} · {r.source}{" "}
                    {r.notes}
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
                {x.sources.map((s) => (
                  <p key={s}>{s}</p>
                ))}
                {history
                  .filter((h) => h.contactId === x.id)
                  .reverse()
                  .map((h, i) => (
                    <p key={i}>
                      {h.choice} · {h.actor} · {new Date(h.at).toLocaleString()}{" "}
                      · {h.reason} {h.evidence.join(" ")}
                    </p>
                  ))}
                {editable &&
                  ["Selected", "Reserve", "Declined", "Candidate"]
                    .filter((y) => y !== x.choice)
                    .map((y) => (
                      <Button
                        key={y}
                        disabled={busy || !reason.trim()}
                        onClick={() => void decide([x.id], y)}
                      >
                        {y === "Candidate" ? "Return to candidates" : y}
                      </Button>
                    ))}
              </details>
            </div>
          ))}
      </details>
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
