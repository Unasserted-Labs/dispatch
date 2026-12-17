import { useState } from "react";
import { Button, Field, Modal } from "@unasserted/ui";
import { action } from "./api";
import { useApp } from "./context";
import { formatDate } from "./types";
import "./release.css";

type Row = {
  id: string;
  version: number;
  name: string;
  to: string;
  language: string;
  subject: string;
  body: string;
  reason: string | null;
  notBefore: string | null;
  summary: string;
  source: string | null;
  productChanged: boolean;
  evidence: { url: string; note: string }[];
};
type Preview = {
  name: string;
  productName: string | null;
  productVersion: number | null;
  rows: Row[];
  liveSending: boolean;
  from: string;
  digest: string;
  requestId: string;
  expires: number;
};

export function BatchRelease({ campaignId }: { campaignId: string }) {
  const { workspace, run, refresh, busy } = useApp();
  const [preview, setPreview] = useState<Preview>();
  const [selected, setSelected] = useState<string[]>([]);
  const [locked, setLocked] = useState(false);
  const [error, setError] = useState("");
  async function open() {
    const data = await run(() =>
      action<Preview>(workspace.id, "preview_release", { campaignId }),
    );
    if (!data) return;
    setError("");
    setLocked(false);
    setSelected(data.rows.filter((r) => !r.reason).map((r) => r.id));
    setPreview(data);
  }
  async function submit(batch: Preview) {
    const items = batch.rows
      .filter((r) => selected.includes(r.id))
      .map(({ id, version }) => ({ id, version }));
    setLocked(true);
    const result = await run(async () => {
      try {
        const { requestId, digest, expires } = batch;
        await action(workspace.id, "approve_and_queue", {
          requestId,
          digest,
          expires,
          campaignId,
          items,
        });
        await refresh();
        return true;
      } catch (e) {
        setError(
          (e instanceof Error ? e.message : "No receipt received.") +
            " Check Delivery or retry this exact selection.",
        );
        return false;
      }
    });
    if (result) setPreview(undefined);
  }
  return (
    <>
      <Button disabled={busy} onClick={() => void open()}>
        Review batch
      </Button>
      {preview && (
        <Modal
          wide
          title="Review first contact"
          description={
            preview.from +
            " · " +
            (preview.liveSending ? "Live SMTP" : "Local capture only") +
            " · " +
            preview.rows.filter((r) => r.reason).length +
            " held"
          }
          onClose={() => {
            if (!busy) setPreview(undefined);
          }}
        >
          <div className="release-selection">
            <strong>{preview.name}</strong>
            {preview.productName && (
              <span>
                {preview.productName} · Revision {preview.productVersion}
              </span>
            )}
            <span>
              {selected.length} of {preview.rows.length} selected
            </span>
          </div>
          <div className="release-rows">
            {!preview.rows.length && (
              <p>
                No pending first-contact drafts. Prepare messages or check
                Delivery.
              </p>
            )}
            {preview.rows.map((row) => (
              <div key={row.id} className="release-row">
                <label>
                  <input
                    type="checkbox"
                    disabled={locked || !!row.reason}
                    checked={selected.includes(row.id)}
                    onChange={(e) =>
                      setSelected(
                        e.target.checked
                          ? [...selected, row.id]
                          : selected.filter((x) => x !== row.id),
                      )
                    }
                  />
                  <b>{row.name}</b> · {row.language} · {row.to}
                </label>
                <small>
                  {row.reason ??
                    (row.notBefore
                      ? formatDate(row.notBefore)
                      : "When released")}
                </small>
                {row.productChanged && (
                  <strong>
                    Product changed since drafting. Verify the current facts.
                  </strong>
                )}
                {row.summary && <span>{row.summary}</span>}
                <details>
                  <summary>{row.subject || "Missing subject"}</summary>
                  <p>{row.body}</p>
                  {row.source && (
                    <a href={row.source} target="_blank" rel="noreferrer">
                      Creator source
                    </a>
                  )}
                  {row.evidence.map((e, i) => (
                    <small key={i}>
                      {e.note}{" "}
                      {e.url && (
                        <a href={e.url} target="_blank" rel="noreferrer">
                          {e.url}
                        </a>
                      )}
                    </small>
                  ))}
                </details>
              </div>
            ))}
          </div>
          {error && <p role="alert">{error}</p>}
          <footer className="modal-footer">
            <Button disabled={busy} onClick={() => setPreview(undefined)}>
              Close
            </Button>
            <Button
              disabled={busy || !selected.length}
              variant="primary"
              onClick={() => void submit(preview)}
            >
              {locked
                ? "Retry selection"
                : preview.liveSending
                  ? "Approve and queue for sending"
                  : "Approve and capture locally"}{" "}
              ({selected.length})
            </Button>
          </footer>
        </Modal>
      )}
    </>
  );
}

export type Policy = {
  version: number;
  paused: boolean;
  dailyLimit: number;
  footer: string;
  replyMode: string;
  exactQuestion: string;
  exactAnswer: string;
  campaignId: string | null;
};
export function DeliveryPolicy() {
  const { workspace, settings, busy, mutate } = useApp();
  const [policy, set] = useState<Policy>(
    workspace.mailPolicies[0] ?? {
      version: 0,
      paused: false,
      dailyLimit: 25,
      footer: "",
      replyMode: "Draft",
      exactQuestion: "",
      exactAnswer: "",
      campaignId: null,
    },
  );
  return (
    <div className="delivery-policy">
      <h3>Workspace delivery rules</h3>
      <label>
        <input
          type="checkbox"
          checked={policy.paused}
          onChange={(e) => set({ ...policy, paused: e.target.checked })}
        />{" "}
        Pause queued deliveries
      </label>
      <Field label="Live submissions per rolling 24 hours">
        <input
          type="number"
          min={1}
          max={500}
          value={policy.dailyLimit}
          onChange={(e) =>
            set({ ...policy, dailyLimit: e.target.valueAsNumber })
          }
        />
      </Field>
      <Field label="First-contact campaign footer">
        <textarea
          rows={3}
          value={policy.footer}
          placeholder="Studio identity, postal address and opt-out instructions"
          onChange={(e) => set({ ...policy, footer: e.target.value })}
        />
      </Field>
      <Field label="Incoming questions and replies">
        <select
          value={policy.replyMode}
          onChange={(e) => set({ ...policy, replyMode: e.target.value })}
        >
          <option value="Disabled">Manual or MCP only</option>
          <option value="Draft">Prepare drafts for review</option>
          <option value="Exact">Answer one exact FAQ automatically</option>
        </select>
      </Field>
      {policy.replyMode === "Exact" && (
        <>
          <p className="field-hint">
            Once per verified thread in the selected campaign. Other questions
            produce drafts. Saving authorizes the exact answer in{" "}
            {settings.mail.mode} from {settings.mail.from}.
          </p>
          <Field label="Campaign with approved product">
            <select
              value={policy.campaignId ?? ""}
              onChange={(e) => set({ ...policy, campaignId: e.target.value })}
            >
              <option value="">Choose a campaign</option>
              {workspace.campaigns
                .filter((c) => c.productId)
                .map((c) => (
                  <option key={c.id} value={c.id}>
                    {c.name}
                  </option>
                ))}
            </select>
          </Field>
          <Field label="Exact question">
            <input
              value={policy.exactQuestion}
              onChange={(e) =>
                set({ ...policy, exactQuestion: e.target.value })
              }
            />
          </Field>
          <Field label="Approved plain-text reply">
            <textarea
              value={policy.exactAnswer}
              onChange={(e) => set({ ...policy, exactAnswer: e.target.value })}
            />
          </Field>
        </>
      )}
      <div>
        <Button
          disabled={busy}
          onClick={() =>
            void mutate(
              "save_mail_policy",
              policy,
              "Workspace delivery rules saved.",
            )
          }
        >
          Save delivery rules
        </Button>
      </div>
    </div>
  );
}
