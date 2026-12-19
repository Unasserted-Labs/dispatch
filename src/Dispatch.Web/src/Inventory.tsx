import { useRef, useState } from "react";
import { Button, Field } from "@unasserted/ui";
import { useApp } from "./context";
import { eligible } from "./types";

type Batch = {
  id: string;
  label: string;
  package: string;
  synthetic: boolean;
  productId: string;
};
type Asset = { id: string; batchId: string; draftId?: string };

export function Inventory({ productId }: { productId: string }) {
  const { workspace, settings, mutate, busy } = useApp();
  const [label, setLabel] = useState("");
  const [packageName, setPackageName] = useState("Creator preview");
  const [quantity, setQuantity] = useState(1);
  const [selected, setSelected] = useState("");
  const [draftId, setDraftId] = useState("");
  const file = useRef<HTMLInputElement>(null);
  const [importing, setImporting] = useState(false);
  const [error, setError] = useState("");
  const capture = settings.mail.mode.startsWith("Capture");
  const data = workspace as typeof workspace & {
    inventoryBatches: Batch[];
    inventoryAssets: Asset[];
  };
  const batches = (data.inventoryBatches || []).filter(
    (b) => b.productId === productId,
  );
  const assets = data.inventoryAssets || [];
  const available = (b: Batch) =>
    assets.filter((a) => a.batchId === b.id && !a.draftId).length;
  const drafts = workspace.drafts.filter(
    (d) =>
      workspace.campaigns.some(
        (c) => c.id === d.campaignId && c.productId === productId,
      ) &&
      d.state === "Draft" &&
      !d.reservationId &&
      (capture ||
        workspace.messages.some(
          (m) =>
            m.threadId === d.threadId &&
            m.direction === "Inbound" &&
            !m.simulated &&
            !m.automatic &&
            m.from.toLowerCase() === d.to.toLowerCase(),
        )) &&
      workspace.contacts.some(
        (c) =>
          c.id === d.contactId && eligible(c) && c.addressStatus === "Verified",
      ),
  );
  const draft = drafts.find((d) => d.id === draftId);
  const batch = batches.find(
    (b) => b.id === selected && b.synthetic === capture && available(b) > 0,
  );
  async function add() {
    setError("");
    setImporting(true);
    try {
      const input = file.current?.files?.[0];
      if (!capture && (!input || input.size > 32000)) {
        setError("Select a small text file with one key per line.");
        return;
      }
      const keys = capture
        ? undefined
        : (await input!.text())
            .split(/\r?\n/)
            .filter((k) => k.trim().length > 0);
      if (file.current) file.current.value = "";
      const added = await mutate<{ id: string }>(
        "import_inventory",
        {
          productId,
          package: packageName,
          label,
          synthetic: capture,
          count: quantity,
          keys,
        },
        "Inventory batch created.",
      );
      if (added) {
        setLabel("");
        setSelected(added.id);
      }
    } catch {
      setError("Unable to read the selected file.");
    } finally {
      setImporting(false);
    }
  }

  return (
    <details>
      <summary>
        Steam keys ·{" "}
        {batches
          .filter((b) => b.synthetic === capture)
          .reduce((n, b) => n + available(b), 0)}{" "}
        available in {capture ? "capture" : "live"} mode
      </summary>
      <div className="form-fields flush">
        <p>
          {capture
            ? "Capture uses simulated keys only."
            : "Import a private text file. The original file remains on disk. Live keys require a reply to the creator."}{" "}
          Reserving a key adds a placeholder to a draft. Approval and delivery
          are separate.
        </p>
        <Field label="Package">
          <input
            value={packageName}
            onChange={(e) => setPackageName(e.target.value)}
            maxLength={90}
          />
        </Field>
        <Field label="Batch name">
          <input
            value={label}
            onChange={(e) => setLabel(e.target.value)}
            maxLength={90}
          />
        </Field>
        {capture ? (
          <Field label="Simulated keys">
            <input
              type="number"
              min={1}
              max={500}
              value={quantity}
              onChange={(e) => setQuantity(Number(e.target.value))}
            />
          </Field>
        ) : (
          <Field label="Steam keys" hint="One per line, up to 500">
            <input type="file" ref={file} accept=".txt,text/plain" />
          </Field>
        )}
        {error && <p role="alert">{error}</p>}
        <Button
          disabled={busy || importing || !label.trim() || !packageName.trim()}
          onClick={() => void add()}
        >
          {capture ? "Generate test batch" : "Import and encrypt keys"}
        </Button>
        {batches.map((b) => {
          const rows = assets.filter((a) => a.batchId === b.id);
          return (
            <details key={b.id}>
              <summary>
                {b.label} · {b.package} · {b.synthetic ? "Test" : "Live"} ·{" "}
                {available(b)} of {rows.length} available
              </summary>
              {rows
                .filter((a) => a.draftId)
                .map((a) => {
                  const d = workspace.drafts.find((x) => x.id === a.draftId);
                  if (!d) return null;
                  return (
                    <div key={a.id}>
                      {d.to} ·{" "}
                      {d.state === "Unknown"
                        ? "Uncertain delivery, key held"
                        : d.state}
                      {["Draft", "Approved", "Cancelled"].includes(d.state) && (
                        <Button
                          disabled={busy}
                          onClick={() =>
                            void mutate(
                              "release_inventory",
                              { draftId: d.id, version: d.version },
                              "Key released. Review the draft again.",
                            )
                          }
                        >
                          Release reservation
                        </Button>
                      )}
                    </div>
                  );
                })}
            </details>
          );
        })}
        {batches.length > 0 && (
          <>
            <Field label="Available batch">
              <select
                value={batch?.id || ""}
                onChange={(e) => setSelected(e.target.value)}
              >
                <option value="">Select batch</option>
                {batches
                  .filter((b) => b.synthetic === capture && available(b) > 0)
                  .map((b) => (
                    <option key={b.id} value={b.id}>
                      {b.label} · {b.package}
                    </option>
                  ))}
              </select>
            </Field>
            <Field
              label="Unapproved campaign draft"
              hint="Requires a verified, authorized contact."
            >
              <select
                value={draft?.id || ""}
                onChange={(e) => setDraftId(e.target.value)}
              >
                <option value="">Select draft</option>
                {drafts.map((d) => (
                  <option key={d.id} value={d.id}>
                    {d.to} · {d.subject}
                  </option>
                ))}
              </select>
            </Field>
            <Button
              disabled={busy || !draft || !batch}
              onClick={() =>
                draft &&
                batch &&
                void mutate(
                  "reserve_inventory",
                  {
                    draftId: draft.id,
                    version: draft.version,
                    batchId: batch.id,
                  },
                  "Key reserved. Review the draft before release.",
                )
              }
            >
              Reserve one key
            </Button>
          </>
        )}
      </div>
    </details>
  );
}
