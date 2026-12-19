import { CreatorDecisions } from "./CreatorDecisions";
import { BatchRelease } from "./Release";
import { CampaignProduct } from "./Outreach";
import { useEffect, useState } from "react";
import { Check, FileText, Megaphone, Plus, Send, Users } from "lucide-react";
import { Badge, Button, EmptyState, Field } from "@unasserted/ui";
import { action } from "./api";
import { useApp } from "./context";
import { CampaignReviewQueue, DraftReviewEditor } from "./DraftReview";
import { InboxView } from "./Inbox";
import type {
  Campaign,
  CampaignStatus,
  Contact,
  OpenDialog,
  Page,
} from "./types";
import { contactReviewLabel, eligible, formatDate, labelState } from "./types";
import "./workflow.css";

type CampaignTab = "Overview" | "Review" | "Delivery" | "Replies";
export function CampaignsView({
  open,
}: {
  open: OpenDialog;
  review: (id: string) => void;
  navigate: (page: Page) => void;
}) {
  const {
    workspace,
    selectedCampaignId,
    selectCampaign,
    selectedFolderId,
    mutate,
    busy,
  } = useApp();
  const [tab, setTab] = useState<CampaignTab>("Overview");
  const [status, setStatus] = useState<CampaignStatus | null>(null);
  const [statusError, setStatusError] = useState("");
  const folders = new Set<string>(selectedFolderId ? [selectedFolderId] : []);
  for (let pass = 0; pass < (workspace.folders || []).length; pass++)
    for (const f of workspace.folders || [])
      if (f.parentId && folders.has(f.parentId)) folders.add(f.id);
  const campaigns = workspace.campaigns.filter(
    (c) =>
      c.state !== "Archived" &&
      (!selectedFolderId || (!!c.folderId && folders.has(c.folderId))),
  );
  const campaign =
    workspace.campaigns.find((c) => c.id === selectedCampaignId) ||
    (!selectedCampaignId ? campaigns[0] : undefined);
  useEffect(() => {
    setTab("Overview");
    setStatus(null);
  }, [campaign?.id]);
  useEffect(() => {
    if (!campaign) return;
    let cancelled = false;
    setStatusError("");
    void action<CampaignStatus>(workspace.id, "get_campaign_status", {
      campaignId: campaign.id,
    })
      .then((result) => {
        if (!cancelled) setStatus(result);
      })
      .catch((error) => {
        if (!cancelled)
          setStatusError(
            error instanceof Error
              ? error.message
              : "Campaign status is unavailable.",
          );
      });
    return () => {
      cancelled = true;
    };
  }, [workspace.id, workspace.revision, campaign?.id]);
  if (!campaign)
    return (
      <EmptyState
        icon={<Megaphone />}
        title="Prepare a campaign"
        action={
          <Button variant="primary" onClick={() => open({ kind: "campaign" })}>
            <Plus />
            New campaign
          </Button>
        }
      >
        Start with contacts, add drafts when they are ready, and work through
        the review queue. Email setup can wait until delivery.
      </EmptyState>
    );
  if (campaign.state === "Archived")
    return (
      <section className="campaign-brief">
        <h2>{campaign.name} · Archived</h2>
        <p className="preserve-lines">{campaign.instructions}</p>
        <CreatorDecisions campaign={campaign} key={campaign.id} />
      </section>
    );
  const contactIds = campaign.contactIds || campaign.audience || [];
  const contacts = contactIds
    .map((id) => workspace.contacts.find((c) => c.id === id))
    .filter((c): c is Contact => !!c);
  const drafts = workspace.drafts.filter((d) => d.campaignId === campaign.id);
  const approved = drafts.filter((d) => d.state === "Approved");
  const sent = drafts.filter((d) => ["Sent", "Captured"].includes(d.state));
  const needsReview = contacts.filter(
    (c) =>
      !eligible(c) ||
      !drafts.some((d) => d.contactId === c.id) ||
      drafts.some(
        (d) => d.contactId === c.id && ["Draft", "Cancelled"].includes(d.state),
      ) ||
      status?.members
        .find((m) => m.contactId === c.id)
        ?.blockers.includes("stale_approval"),
  ).length;
  const warnings =
    status?.members.flatMap((m) =>
      (m.warnings || []).map((message) => ({
        contactId: m.contactId,
        name: m.name,
        message,
      })),
    ) || [];
  const counts: Record<CampaignTab, number> = {
    Overview: contacts.length,
    Review: needsReview,
    Delivery: approved.length,
    Replies: status?.inboundReplies || 0,
  };
  return (
    <div className="campaign-workspace">
      {campaigns.length > 1 && (
        <div className="campaign-switch-row">
          <Field label="Campaign">
            <select
              value={campaign.id}
              onChange={(e) => selectCampaign(e.target.value)}
            >
              {campaigns.map((c) => (
                <option key={c.id} value={c.id}>
                  {c.name}
                </option>
              ))}
            </select>
          </Field>
        </div>
      )}
      <header className="campaign-workspace-header">
        <div>
          <div className="tag-list">
            <Badge>{campaign.state}</Badge>
            {campaign.folderId && (
              <span className="field-hint">
                {
                  workspace.folders?.find((f) => f.id === campaign.folderId)
                    ?.name
                }
              </span>
            )}
          </div>
          <h2>{campaign.name}</h2>
          <p>
            {contacts.length} contacts · {drafts.length} drafts ·{" "}
            {approved.length} approved and held
          </p>
        </div>
        <BatchRelease campaignId={campaign.id} key={campaign.id} />
        <Button
          variant="primary"
          disabled={!approved.length || busy}
          onClick={() => open({ kind: "release", drafts: approved, campaign })}
        >
          <Send size={15} />
          Release approved messages
        </Button>
      </header>
      <div
        className="view-tabs campaign-view-tabs"
        role="tablist"
        aria-label="Campaign sections"
      >
        {(["Overview", "Review", "Delivery", "Replies"] as const).map(
          (value) => (
            <button
              role="tab"
              aria-selected={tab === value}
              key={value}
              className={tab === value ? "active" : ""}
              onClick={() => setTab(value)}
            >
              {value}
              <span className="count-pill">{counts[value]}</span>
            </button>
          ),
        )}
      </div>
      {statusError && (
        <div className="inline-error" role="alert">
          {statusError}
        </div>
      )}
      <div className="campaign-tab-content">
        {tab === "Overview" && (
          <>
            <div className="campaign-next-actions">
              <div>
                <h3>Next actions</h3>
                {status?.nextSteps?.length ? (
                  <ul>
                    {status.nextSteps.map((step, i) => (
                      <li key={i}>{step}</li>
                    ))}
                  </ul>
                ) : (
                  <p>
                    {contacts.length
                      ? "Prepare or review a message for each contact."
                      : "Add contacts or attach existing drafts to begin."}
                  </p>
                )}
              </div>
              <div className="row-actions">
                <Button
                  onClick={() => setTab("Review")}
                  disabled={!contacts.length}
                >
                  <Check size={14} />
                  Open review queue
                </Button>
                <Button
                  disabled={busy || !contacts.length}
                  onClick={() =>
                    void mutate(
                      "prepare_campaign",
                      { campaignId: campaign.id, version: campaign.version },
                      "Missing drafts prepared. Existing drafts were preserved.",
                    )
                  }
                >
                  <FileText size={14} />
                  Prepare missing drafts
                </Button>
              </div>
            </div>
            <div className="campaign-counts">
              <div>
                <strong>{contacts.length}</strong>
                <span>Contacts</span>
              </div>
              <div>
                <strong>{contacts.filter((c) => !eligible(c)).length}</strong>
                <span>Contact review</span>
              </div>
              <div>
                <strong>
                  {drafts.filter((d) => d.state === "Draft").length}
                </strong>
                <span>Message review</span>
              </div>
              <div>
                <strong>{approved.length}</strong>
                <span>Ready for release</span>
              </div>
              <div>
                <strong>{sent.length}</strong>
                <span>Submitted / captured</span>
              </div>
            </div>
            {!!status?.blockers?.length && (
              <div
                className="campaign-blocker-list"
                aria-label="Campaign blockers"
              >
                {status.blockers.map((item) => (
                  <div className="note-card" key={item.code}>
                    <strong>
                      {item.count} · {item.message}
                    </strong>
                  </div>
                ))}
              </div>
            )}
            {!!warnings.length && (
              <details className="campaign-warnings">
                <summary>
                  Address verification notes ({warnings.length})
                </summary>
                {warnings.map((item) => (
                  <p key={item.contactId}>
                    <strong>{item.name}</strong> · {item.message}
                  </p>
                ))}
              </details>
            )}
            {campaign.instructions && (
              <section className="campaign-brief">
                <h3>Campaign brief</h3>
                <p className="preserve-lines">{campaign.instructions}</p>
              </section>
            )}
            <CreatorDecisions
              campaign={campaign}
              key={campaign.id + campaign.version}
            />
            <CampaignMembership
              key={campaign.id}
              campaign={campaign}
              status={status}
              open={open}
              onReview={() => setTab("Review")}
            />
            <ExistingDrafts campaign={campaign} />
            <CampaignProduct key={campaign.id} campaign={campaign} />
            <CampaignSettings
              key={`${campaign.id}:settings`}
              campaign={campaign}
            />
          </>
        )}
        {tab === "Review" && (
          <CampaignReviewQueue
            contactIds={contactIds}
            campaignId={campaign.id}
            open={open}
            status={status}
          />
        )}
        {tab === "Delivery" && (
          <OutboxView open={open} campaignId={campaign.id} />
        )}
        {tab === "Replies" && (
          <InboxView
            open={open}
            navigate={() => setTab("Review")}
            campaignId={campaign.id}
          />
        )}
      </div>
    </div>
  );
}

function CampaignMembership({
  campaign,
  status,
  open,
  onReview,
}: {
  campaign: Campaign;
  status: CampaignStatus | null;
  open: OpenDialog;
  onReview: () => void;
}) {
  const { workspace, mutate, busy } = useApp();
  const ids = campaign.contactIds || campaign.audience || [];
  const [addIds, setAddIds] = useState<string[]>([]);
  const locked = status
    ? !status.canEditMembership
    : campaign.state === "Released";
  const contacts = ids
    .map((id) => workspace.contacts.find((c) => c.id === id))
    .filter((c): c is Contact => !!c);
  async function add() {
    if (
      await mutate(
        "add_campaign_contacts",
        {
          campaignId: campaign.id,
          version: campaign.version,
          contactIds: addIds,
        },
        "Contacts added with their current review state.",
      )
    )
      setAddIds([]);
  }
  return (
    <section className="campaign-members-section">
      <div className="section-title">
        <h3>Campaign contacts</h3>
        <Button
          className="small"
          disabled={!contacts.length}
          onClick={() => open({ kind: "reviewContacts", contactIds: ids })}
        >
          <Users size={14} />
          Review contacts together
        </Button>
      </div>
      <div className="table-scroll">
        <table>
          <thead>
            <tr>
              <th>Contact</th>
              <th>Contact decision</th>
              <th>Messages</th>
              <th>Next action</th>
              <th>
                <span className="sr-only">Membership</span>
              </th>
            </tr>
          </thead>
          <tbody>
            {contacts.map((c) => {
              const drafts = workspace.drafts.filter(
                (d) => d.campaignId === campaign.id && d.contactId === c.id,
              );
              const member = status?.members.find((m) => m.contactId === c.id);
              return (
                <tr key={c.id}>
                  <td>
                    <strong>{c.name}</strong>
                    <small className="block">{c.email}</small>
                  </td>
                  <td>
                    <Badge tone={eligible(c) ? "good" : "neutral"}>
                      {contactReviewLabel(c)}
                    </Badge>
                  </td>
                  <td>
                    {drafts.length ? (
                      <div className="tag-list">
                        {[...new Set(drafts.map((d) => d.state))].map((s) => (
                          <Badge key={s}>{labelState(s)}</Badge>
                        ))}
                      </div>
                    ) : (
                      <span className="field-hint">No draft yet</span>
                    )}
                  </td>
                  <td>
                    <button className="text-button" onClick={onReview}>
                      {member?.nextSteps?.[0] ||
                        (!eligible(c)
                          ? "Review contact"
                          : drafts.length
                            ? "Review message"
                            : "Prepare a draft")}
                    </button>
                  </td>
                  <td>
                    {!locked && (
                      <Button
                        className="small"
                        variant="ghost"
                        disabled={busy}
                        onClick={() =>
                          void mutate(
                            "remove_campaign_contacts",
                            {
                              campaignId: campaign.id,
                              version: campaign.version,
                              contactIds: [c.id],
                            },
                            "Contact removed from campaign.",
                          )
                        }
                      >
                        Remove
                      </Button>
                    )}
                  </td>
                </tr>
              );
            })}
          </tbody>
        </table>
        {!contacts.length && (
          <p className="inline-empty">This campaign has no contacts yet.</p>
        )}
      </div>
      {!locked ? (
        <details className="campaign-add-contacts">
          <summary>Add contacts to this campaign</summary>
          <div className="check-list">
            {workspace.contacts
              .filter((c) => !ids.includes(c.id))
              .map((c) => (
                <label key={c.id} className="check-row">
                  <input
                    type="checkbox"
                    checked={addIds.includes(c.id)}
                    onChange={(e) =>
                      setAddIds(
                        e.target.checked
                          ? [...addIds, c.id]
                          : addIds.filter((id) => id !== c.id),
                      )
                    }
                  />
                  <span>
                    {c.name}
                    <small>
                      {c.email} · {contactReviewLabel(c)}
                    </small>
                  </span>
                </label>
              ))}
            {workspace.contacts.every((c) => ids.includes(c.id)) && (
              <p className="field-hint">
                All workspace contacts are already included.
              </p>
            )}
          </div>
          <Button disabled={busy || !addIds.length} onClick={() => void add()}>
            Add selected contacts
          </Button>
        </details>
      ) : (
        <p className="field-hint">
          Campaign membership is fixed after the first release. Follow-up
          conversations remain connected to these contacts.
        </p>
      )}
    </section>
  );
}

function ExistingDrafts({ campaign }: { campaign: Campaign }) {
  const { workspace, mutate, busy } = useApp();
  const [selected, setSelected] = useState<string[]>([]);
  const available = workspace.drafts.filter(
    (d) =>
      !d.campaignId &&
      ![
        "Sent",
        "Captured",
        "Sending",
        "Unknown",
        "Queued",
        "Cancelled",
      ].includes(d.state) &&
      !workspace.messages.some((message) => message.threadId === d.threadId) &&
      !workspace.drafts.some(
        (other) => other.threadId === d.threadId && other.id !== d.id,
      ),
  );
  async function attach() {
    const result = await mutate(
      "upsert_campaign_drafts",
      {
        campaignId: campaign.id,
        version: campaign.version,
        items: available
          .filter((d) => selected.includes(d.id))
          .map((d) => ({
            id: d.id,
            version: d.version,
            contactId: d.contactId,
          })),
      },
      "Existing drafts attached. Message text was preserved.",
    );
    if (result) setSelected([]);
  }
  return (
    <details className="existing-drafts">
      <summary>
        Attach existing drafts{" "}
        <span className="count-pill">{available.length}</span>
      </summary>
      <p className="field-hint">
        Keep messages already prepared by you or an agent. Attaching a draft
        adds its contact and preserves its text; it does not generate a
        replacement.
      </p>
      {available.length > 0 && (
        <label className="check-row">
          <input
            type="checkbox"
            aria-label="Select all available drafts"
            checked={available.every((d) => selected.includes(d.id))}
            onChange={(e) =>
              setSelected(e.target.checked ? available.map((d) => d.id) : [])
            }
          />
          Select all available drafts
        </label>
      )}
      <div className="existing-draft-list">
        {available.map((d) => (
          <label key={d.id} className="check-row">
            <input
              type="checkbox"
              aria-label={`Attach draft ${d.subject}`}
              checked={selected.includes(d.id)}
              onChange={(e) =>
                setSelected(
                  e.target.checked
                    ? [...selected, d.id]
                    : selected.filter((id) => id !== d.id),
                )
              }
            />
            <span>
              <strong>{d.subject}</strong>
              <small>
                {workspace.contacts.find((c) => c.id === d.contactId)?.name} ·{" "}
                {d.origin}
              </small>
              <span className="draft-excerpt">
                {d.body.slice(0, 170)}
                {d.body.length > 170 ? "…" : ""}
              </span>
            </span>
          </label>
        ))}
      </div>
      {!available.length && (
        <p className="field-hint">No unattached drafts are available.</p>
      )}
      <Button
        variant="primary"
        disabled={busy || !selected.length || campaign.state === "Released"}
        onClick={() => void attach()}
      >
        Attach selected drafts
      </Button>
    </details>
  );
}

function CampaignSettings({ campaign }: { campaign: Campaign }) {
  const { workspace, mutate, busy } = useApp();
  const [baselineVersion, setBaselineVersion] = useState(campaign.version);
  const [form, setForm] = useState({
    name: campaign.name,
    instructions: campaign.instructions,
    subjectTemplate: campaign.subjectTemplate,
    bodyTemplate: campaign.bodyTemplate,
    folderId: campaign.folderId || "",
  });
  const set = (key: keyof typeof form, value: string) =>
    setForm((old) => ({ ...old, [key]: value }));
  const changedElsewhere = campaign.version !== baselineVersion;
  function reload(current: Campaign) {
    setBaselineVersion(current.version);
    setForm({
      name: current.name,
      instructions: current.instructions,
      subjectTemplate: current.subjectTemplate,
      bodyTemplate: current.bodyTemplate,
      folderId: current.folderId || "",
    });
  }
  async function save() {
    if (changedElsewhere) return;
    const result = await mutate<Campaign>(
      "save_campaign",
      {
        id: campaign.id,
        version: baselineVersion,
        ...form,
        folderId: form.folderId || null,
      },
      "Campaign details saved. Existing draft text was preserved.",
    );
    if (result) reload(result);
  }
  return (
    <details className="campaign-settings">
      <summary>Edit campaign details & optional template</summary>
      {changedElsewhere && (
        <div className="inline-note changed-since-opened" role="status">
          <strong>This campaign changed since you opened it.</strong>
          <p>
            Your edits remain below. Copy anything you want to retain before
            loading the current campaign details.
          </p>
          <Button className="small" onClick={() => reload(campaign)}>
            Reload latest campaign
          </Button>
        </div>
      )}
      <form
        onSubmit={(e) => {
          e.preventDefault();
          void save();
        }}
      >
        <div className="form-fields flush">
          <div className="field-grid">
            <Field label="Campaign name">
              <input
                required
                value={form.name}
                onChange={(e) => set("name", e.target.value)}
              />
            </Field>
            <Field label="Campaign folder">
              <select
                value={form.folderId}
                onChange={(e) => set("folderId", e.target.value)}
              >
                <option value="">Workspace root</option>
                {(workspace.folders || []).map((f) => (
                  <option key={f.id} value={f.id}>
                    {f.name}
                  </option>
                ))}
              </select>
            </Field>
          </div>
          <Field label="Campaign instructions">
            <textarea
              rows={3}
              value={form.instructions}
              onChange={(e) => set("instructions", e.target.value)}
            />
          </Field>
          <Field label="Subject template">
            <input
              value={form.subjectTemplate}
              onChange={(e) => set("subjectTemplate", e.target.value)}
            />
          </Field>
          <Field
            label="Message template"
            hint="Used only for missing drafts when you choose Prepare missing drafts. Existing text stays intact."
          >
            <textarea
              rows={5}
              value={form.bodyTemplate}
              onChange={(e) => set("bodyTemplate", e.target.value)}
            />
          </Field>
          <div>
            <Button
              variant="primary"
              type="submit"
              disabled={busy || changedElsewhere}
            >
              Save campaign
            </Button>
          </div>
        </div>
      </form>
    </details>
  );
}

export function ApprovalsView({
  open,
  campaignFilter,
}: {
  open: OpenDialog;
  campaignFilter: string;
  setCampaignFilter: (id: string) => void;
}) {
  const { workspace } = useApp();
  const campaign = workspace.campaigns.find((c) => c.id === campaignFilter);
  return campaign ? (
    <CampaignReviewQueue
      contactIds={campaign.contactIds || campaign.audience}
      campaignId={campaign.id}
      open={open}
    />
  ) : (
    <div className="draft-list">
      {workspace.drafts
        .filter((d) => d.state === "Draft")
        .map((d) => (
          <DraftReviewEditor key={d.id} draft={d} open={open} />
        ))}
    </div>
  );
}

export function OutboxView({
  open,
  campaignId,
}: {
  open: OpenDialog;
  campaignId?: string;
}) {
  const { workspace, settings, mutate, busy } = useApp();
  const [filter, setFilter] = useState("All");
  const drafts = workspace.drafts.filter(
    (d) => !campaignId || d.campaignId === campaignId,
  );
  const approved = drafts.filter((d) => d.state === "Approved");
  const deliveries = workspace.deliveries
    .filter(
      (d) =>
        drafts.some((draft) => draft.id === d.draftId) &&
        (filter === "All" || d.state === filter),
    )
    .slice()
    .reverse();
  return (
    <div className="campaign-delivery">
      <div className="delivery-setup-summary">
        <div>
          <h3>Delivery mode</h3>
          <Badge
            tone={
              settings.mail.mode.startsWith("Capture") ? "neutral" : "warning"
            }
          >
            {settings.mail.mode}
          </Badge>
          <p>From {settings.mail.from}</p>
        </div>
        <p>
          You can finish research, draft preparation, and review before
          configuring a live mailbox. Only an explicit release places approved
          messages in this queue.
        </p>
      </div>
      {approved.length > 0 && (
        <div className="held-banner">
          <div>
            <strong>{approved.length} approved messages are held</strong>
            <p>
              Review recipients, schedules, and delivery mode before release.
            </p>
          </div>
          <Button
            variant="primary"
            onClick={() =>
              open({
                kind: "release",
                drafts: approved,
                campaign: workspace.campaigns.find((c) => c.id === campaignId),
              })
            }
          >
            <Send size={15} />
            Review release
          </Button>
        </div>
      )}
      <div className="list-toolbar">
        <span className="field-hint">{deliveries.length} deliveries</span>
        <select
          aria-label="Filter delivery status"
          value={filter}
          onChange={(e) => setFilter(e.target.value)}
        >
          <option value="All">All delivery states</option>
          {[
            "Queued",
            "Sending",
            "Captured",
            "Submitted",
            "Unknown",
            "Cancelled",
          ].map((s) => (
            <option key={s}>{s}</option>
          ))}
        </select>
      </div>
      {!deliveries.length ? (
        <EmptyState icon={<Send />} title="No messages released yet">
          Approved drafts remain held until you review and release them. Sending
          is never automatic after approval.
        </EmptyState>
      ) : (
        <div className="table-scroll">
          <table>
            <thead>
              <tr>
                <th>Message</th>
                <th>Status</th>
                <th>Scheduled</th>
                <th>Result</th>
                <th>Actions</th>
              </tr>
            </thead>
            <tbody>
              {deliveries.map((item) => {
                const d = drafts.find((draft) => draft.id === item.draftId);
                return (
                  <tr key={item.id}>
                    <td>
                      <strong>{d?.subject}</strong>
                      <small className="block">{d?.to}</small>
                    </td>
                    <td>
                      <Badge
                        tone={
                          item.state === "Unknown"
                            ? "warning"
                            : ["Captured", "Submitted"].includes(item.state)
                              ? "good"
                              : "neutral"
                        }
                      >
                        {labelState(item.state)}
                      </Badge>
                    </td>
                    <td>{formatDate(item.dueAt)}</td>
                    <td>{item.detail || "Waiting for delivery."}</td>
                    <td>
                      {d && (
                        <Button
                          className="small"
                          onClick={() => open({ kind: "draft", draft: d })}
                        >
                          View message
                        </Button>
                      )}
                      {d && item.state === "Queued" && (
                        <Button
                          className="small"
                          disabled={busy}
                          onClick={() =>
                            void mutate(
                              "cancel_draft",
                              { id: d.id, version: d.version },
                              "Queued message cancelled.",
                            )
                          }
                        >
                          Cancel delivery
                        </Button>
                      )}
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      )}
      {deliveries.some((d) => d.state === "Unknown") && (
        <p className="inline-note">
          An uncertain delivery is never retried automatically. Check your
          provider before preparing another send.
        </p>
      )}
    </div>
  );
}
