import { useState } from "react";
import type { FormEvent } from "react";
import { Check, Copy, Send } from "lucide-react";
import { Badge, Button, Field, Modal } from "@unasserted/ui";
import { api } from "./api";
import { useApp } from "./context";
import { ContactReviewDialog } from "./ContactReview";
import type {
  Campaign,
  Contact,
  ContactGroup,
  DialogState,
  Draft,
  Grant,
  Workspace,
  ContactFilterCriteria,
  SavedFilter,
} from "./types";
import {
  dateInput,
  eligible,
  formatDate,
  matches,
  splitList,
  terminal,
  contactFilterCriteria,
} from "./types";

const submit = (event: FormEvent, task: () => Promise<unknown>) => {
  event.preventDefault();
  void task();
};
const Footer = ({
  onClose,
  busy,
  label = "Save changes",
}: {
  onClose: () => void;
  busy: boolean;
  label?: string;
}) => (
  <footer className="form-footer">
    <Button onClick={onClose}>Cancel</Button>
    <Button type="submit" variant="primary" disabled={busy}>
      {busy ? "Saving…" : label}
    </Button>
  </footer>
);

export function Dialogs({
  dialog,
  onClose,
}: {
  dialog: DialogState;
  onClose: () => void;
}) {
  switch (dialog.kind) {
    case "contact":
      return <ContactDialog contact={dialog.contact} onClose={onClose} />;
    case "group":
      return <GroupDialog group={dialog.group} onClose={onClose} />;
    case "campaign":
      return <CampaignDialog dialog={dialog} onClose={onClose} />;
    case "reviewContacts":
      return (
        <ContactReviewDialog contactIds={dialog.contactIds} onClose={onClose} />
      );
    case "addToCampaign":
      return <AddToCampaignDialog dialog={dialog} onClose={onClose} />;
    case "saveFilter":
      return <SaveFilterDialog dialog={dialog} onClose={onClose} />;
    case "draft":
      return <DraftDialog dialog={dialog} onClose={onClose} />;
    case "release":
      return (
        <ReleaseDialog
          drafts={dialog.drafts}
          campaign={dialog.campaign}
          onClose={onClose}
        />
      );
    case "workspace":
      return <WorkspaceDialog onClose={onClose} />;
    case "simulate":
      return <SimulateDialog dialog={dialog} onClose={onClose} />;
    case "grant":
      return <GrantDialog onClose={onClose} />;
  }
}

function ContactDialog({
  contact,
  onClose,
}: {
  contact?: Contact;
  onClose: () => void;
}) {
  const { mutate, busy } = useApp();
  const [form, setForm] = useState({
    name: contact?.name || "",
    email: contact?.email || "",
    language: contact?.language || "en",
    region: contact?.region || "",
    tags: contact?.tags.join(", ") || "",
    genres: contact?.genres.join(", ") || "",
    summary: contact?.summary || "",
    relationshipNotes: contact?.relationshipNotes || "",
    sources: contact?.sources.join("\n") || "",
  });
  const set = (key: keyof typeof form, value: string) =>
    setForm((old) => ({ ...old, [key]: value }));
  async function save() {
    const saved = await mutate<Contact>(
      "upsert_contact",
      {
        ...form,
        ...(contact ? { id: contact.id, version: contact.version } : {}),
        tags: splitList(form.tags),
        genres: splitList(form.genres),
        sources: form.sources
          .split("\n")
          .map((x) => x.trim())
          .filter(Boolean),
      },
      contact
        ? "Contact updated. Review is preserved for notes and tags; changes to recipient identity require fresh review."
        : "Contact created.",
    );
    if (saved) onClose();
  }
  return (
    <Modal
      title={contact ? "Edit contact" : "New contact"}
      description="Keep the relationship, useful context, and source references together."
      onClose={onClose}
      wide
    >
      <form onSubmit={(e) => submit(e, save)}>
        <div className="form-fields">
          <div className="field-grid">
            <Field label="Name">
              <input
                autoFocus
                required
                maxLength={160}
                value={form.name}
                onChange={(e) => set("name", e.target.value)}
              />
            </Field>
            <Field label="Email">
              <input
                type="email"
                required
                maxLength={254}
                value={form.email}
                onChange={(e) => set("email", e.target.value)}
              />
            </Field>
            <Field
              label="Language"
              hint="Use a language code, such as en, ja, or es."
            >
              <input
                maxLength={40}
                value={form.language}
                onChange={(e) => set("language", e.target.value)}
              />
            </Field>
            <Field label="Region">
              <input
                maxLength={80}
                placeholder="e.g. Japan"
                value={form.region}
                onChange={(e) => set("region", e.target.value)}
              />
            </Field>
            <Field label="Tags" hint="Separate tags with commas.">
              <input
                placeholder="creator, YouTube"
                value={form.tags}
                onChange={(e) => set("tags", e.target.value)}
              />
            </Field>
            <Field
              label="Genres / interests"
              hint="Separate interests with commas."
            >
              <input
                placeholder="action, roguelite"
                value={form.genres}
                onChange={(e) => set("genres", e.target.value)}
              />
            </Field>
          </div>
          <Field
            label="Research summary"
            hint="A compact handoff from your research, with the facts that matter for this relationship."
          >
            <textarea
              maxLength={6000}
              value={form.summary}
              onChange={(e) => set("summary", e.target.value)}
            />
          </Field>
          <Field
            label="Source links"
            hint="One http(s) URL per line, up to 20."
          >
            <textarea
              rows={3}
              value={form.sources}
              onChange={(e) => set("sources", e.target.value)}
            />
          </Field>
          <Field label="Relationship notes">
            <textarea
              maxLength={6000}
              placeholder="Preferences, commitments, and useful history."
              value={form.relationshipNotes}
              onChange={(e) => set("relationshipNotes", e.target.value)}
            />
          </Field>
          <div className="inline-note">
            Profile information and outreach review are separate. After saving,
            use <strong>Review contact</strong> to verify the evidence and
            record your outreach decision. You can draft messages before that
            decision.
          </div>
          {contact?.suppressed && (
            <div className="inline-note">
              This contact is suppressed. Editing their profile does not enable
              outreach.
            </div>
          )}
        </div>
        <Footer
          onClose={onClose}
          busy={busy}
          label={contact ? "Save contact" : "Create contact"}
        />
      </form>
    </Modal>
  );
}

function GroupDialog({
  group,
  onClose,
}: {
  group?: ContactGroup;
  onClose: () => void;
}) {
  const { workspace, mutate, busy } = useApp();
  const [form, setForm] = useState({
    name: group?.name || "",
    language: group?.language || "",
    region: group?.region || "",
    tags: group?.tags.join(", ") || "",
    genres: group?.genres.join(", ") || "",
  });
  const [ids, setIds] = useState<string[]>(group?.contactIds || []);
  const [manual, setManual] = useState(Boolean(group?.contactIds.length));
  const set = (key: keyof typeof form, value: string) =>
    setForm((old) => ({ ...old, [key]: value }));
  const proposed = {
    ...form,
    id: "",
    version: 1,
    tags: splitList(form.tags),
    genres: splitList(form.genres),
    contactIds: manual ? ids : [],
  };
  const members = workspace.contacts.filter((c) => matches(c, proposed));
  async function save() {
    if (manual && ids.length === 0) return;
    const result = await mutate(
      "save_group",
      {
        ...proposed,
        ...(group ? { id: group.id, version: group.version } : {}),
      },
      "Group saved.",
    );
    if (result) onClose();
  }
  return (
    <Modal
      title={group ? "Edit group" : "New group"}
      description="Groups can follow filters or a set of selected contacts."
      onClose={onClose}
    >
      <form onSubmit={(e) => submit(e, save)}>
        <div className="form-fields">
          <Field label="Group name">
            <input
              autoFocus
              required
              maxLength={160}
              value={form.name}
              onChange={(e) => set("name", e.target.value)}
            />
          </Field>
          <div className="field-grid">
            <Field label="Language">
              <input
                maxLength={40}
                placeholder="Any language"
                value={form.language}
                onChange={(e) => set("language", e.target.value)}
              />
            </Field>
            <Field label="Region">
              <input
                maxLength={80}
                placeholder="Any region"
                value={form.region}
                onChange={(e) => set("region", e.target.value)}
              />
            </Field>
            <Field label="Required tags">
              <input
                placeholder="creator, YouTube"
                value={form.tags}
                onChange={(e) => set("tags", e.target.value)}
              />
            </Field>
            <Field label="Required interests">
              <input
                placeholder="roguelite"
                value={form.genres}
                onChange={(e) => set("genres", e.target.value)}
              />
            </Field>
          </div>
          <label className="check-row">
            <input
              type="checkbox"
              checked={manual}
              onChange={(e) => setManual(e.target.checked)}
            />
            <span>
              Restrict to selected contacts
              <small>All filters also apply to these contacts.</small>
            </span>
          </label>
          {manual && (
            <div className="check-list">
              {workspace.contacts.length ? (
                workspace.contacts.map((c) => (
                  <label className="check-row" key={c.id}>
                    <input
                      type="checkbox"
                      checked={ids.includes(c.id)}
                      onChange={(e) =>
                        setIds(
                          e.target.checked
                            ? [...ids, c.id]
                            : ids.filter((id) => id !== c.id),
                        )
                      }
                    />
                    <span>
                      {c.name}
                      <small>{c.email}</small>
                    </span>
                  </label>
                ))
              ) : (
                <small>Create a contact first.</small>
              )}
              {ids.length === 0 && <small>Select at least one contact.</small>}
            </div>
          )}
          <div className="inline-note">
            <strong>
              {manual && ids.length === 0 ? 0 : members.length} matching
              contacts
            </strong>{" "}
            · {manual && ids.length === 0 ? 0 : members.filter(eligible).length}{" "}
            eligible for outreach.
            <br />A prepared campaign keeps its reviewed audience even when a
            group changes.
          </div>
        </div>
        <footer className="form-footer">
          <Button onClick={onClose}>Cancel</Button>
          <Button
            type="submit"
            variant="primary"
            disabled={busy || (manual && !ids.length)}
          >
            Save group
          </Button>
        </footer>
      </form>
    </Modal>
  );
}

function CampaignDialog({
  dialog,
  onClose,
}: {
  dialog: Extract<DialogState, { kind: "campaign" }>;
  onClose: () => void;
}) {
  const {
    workspace,
    mutate,
    busy,
    selectCampaign,
    navigate,
    selectedFolderId,
  } = useApp();
  const [name, setName] = useState("");
  const [instructions, setInstructions] = useState("");
  const [subjectTemplate, setSubjectTemplate] = useState("");
  const [bodyTemplate, setBodyTemplate] = useState("");
  const [ids, setIds] = useState<string[]>(dialog.contactIds || []);
  const [folderId, setFolderId] = useState(selectedFolderId || "");
  const [created, setCreated] = useState<Campaign | null>(null);
  async function save() {
    const campaign =
      created ||
      (await mutate<Campaign>("create_campaign", {
        name,
        instructions,
        subjectTemplate,
        bodyTemplate,
        contactIds: ids,
        folderId: folderId || null,
      }));
    if (!campaign) return;
    setCreated(campaign);
    if (dialog.draftIds?.length) {
      const attached = await mutate<Campaign>(
        "upsert_campaign_drafts",
        {
          campaignId: campaign.id,
          version: campaign.version,
          items: dialog.draftIds.map((id) => ({
            id,
            version: workspace.drafts.find((d) => d.id === id)?.version,
            contactId: workspace.drafts.find((d) => d.id === id)?.contactId,
          })),
        },
        "Existing drafts attached without regenerating their text.",
      );
      if (!attached) return;
    }
    selectCampaign(campaign.id);
    navigate("Campaigns");
    onClose();
  }
  return (
    <Modal
      title="New campaign"
      description="Start with contacts or drafts. Review and delivery can come later."
      onClose={onClose}
      wide
    >
      <form onSubmit={(e) => submit(e, save)}>
        <div className="form-fields">
          <div className="field-grid">
            <Field label="Campaign name">
              <input
                autoFocus
                required
                maxLength={160}
                value={name}
                onChange={(e) => setName(e.target.value)}
              />
            </Field>
            <Field label="Campaign folder">
              <select
                value={folderId}
                onChange={(e) => setFolderId(e.target.value)}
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
              maxLength={6000}
              rows={3}
              value={instructions}
              onChange={(e) => setInstructions(e.target.value)}
              placeholder="Purpose, context, and commitments for this campaign."
            />
          </Field>
          <details className="campaign-members-picker" open={ids.length === 0}>
            <summary>{ids.length} contacts selected</summary>
            <div className="check-list">
              {workspace.contacts.map((c) => (
                <label className="check-row" key={c.id}>
                  <input
                    type="checkbox"
                    checked={ids.includes(c.id)}
                    onChange={(e) =>
                      setIds(
                        e.target.checked
                          ? [...ids, c.id]
                          : ids.filter((id) => id !== c.id),
                      )
                    }
                  />
                  <span>
                    {c.name}
                    <small>{c.email}</small>
                  </span>
                </label>
              ))}
            </div>
          </details>
          <details className="optional-template-fields">
            <summary>Optional message template</summary>
            <div className="form-fields flush">
              <Field label="Subject template">
                <input
                  maxLength={300}
                  value={subjectTemplate}
                  onChange={(e) => setSubjectTemplate(e.target.value)}
                />
              </Field>
              <Field
                label="Message template"
                hint="Optional. Use {{name}}, {{language}}, and {{region}}, or attach drafts prepared elsewhere."
              >
                <textarea
                  rows={6}
                  maxLength={20000}
                  value={bodyTemplate}
                  onChange={(e) => setBodyTemplate(e.target.value)}
                />
              </Field>
            </div>
          </details>
          <p className="field-hint">
            No group, mailbox, or AI account is required to prepare this
            campaign. Contacts awaiting review remain visible as campaign work.
          </p>
        </div>
        <Footer onClose={onClose} busy={busy} label="Create campaign" />
      </form>
    </Modal>
  );
}

function AddToCampaignDialog({
  dialog,
  onClose,
}: {
  dialog: Extract<DialogState, { kind: "addToCampaign" }>;
  onClose: () => void;
}) {
  const {
    workspace,
    mutate,
    busy,
    selectCampaign,
    navigate,
    selectedFolderId,
  } = useApp();
  const campaigns = workspace.campaigns.filter((c) => c.state !== "Released");
  const [target, setTarget] = useState(
    dialog.campaignId || campaigns[0]?.id || "new",
  );
  const [name, setName] = useState("");
  const [created, setCreated] = useState<Campaign | null>(null);
  const contacts = [
    ...new Set([
      ...dialog.contactIds,
      ...(dialog.draftIds || [])
        .map((id) => workspace.drafts.find((d) => d.id === id)?.contactId)
        .filter((id): id is string => !!id),
    ]),
  ];
  async function save() {
    let campaign = created || workspace.campaigns.find((c) => c.id === target);
    if (!campaign) {
      campaign = await mutate<Campaign>("create_campaign", {
        name,
        contactIds: contacts,
        folderId: selectedFolderId || null,
      });
      if (!campaign) return;
      setCreated(campaign);
    } else if (
      contacts.some(
        (id) => !(campaign!.contactIds || campaign!.audience).includes(id),
      )
    ) {
      const updated = await mutate<Campaign>("add_campaign_contacts", {
        campaignId: campaign.id,
        version: campaign.version,
        contactIds: contacts,
      });
      if (!updated) return;
      campaign = updated;
      setCreated(campaign);
    }
    if (dialog.draftIds?.length) {
      const attached = await mutate(
        "upsert_campaign_drafts",
        {
          campaignId: campaign.id,
          version: campaign.version,
          items: dialog.draftIds.map((id) => ({
            id,
            version: workspace.drafts.find((d) => d.id === id)?.version,
            contactId: workspace.drafts.find((d) => d.id === id)?.contactId,
          })),
        },
        "Drafts attached with their existing text.",
      );
      if (!attached) return;
    }
    selectCampaign(campaign.id);
    navigate("Campaigns");
    onClose();
  }
  return (
    <Modal
      title="Add to campaign"
      description={`${contacts.length} contacts${dialog.draftIds?.length ? ` and ${dialog.draftIds.length} existing drafts` : ""}. Review decisions and message text stay with each contact.`}
      onClose={onClose}
    >
      <form onSubmit={(e) => submit(e, save)}>
        <div className="form-fields">
          <Field label="Choose campaign">
            <select
              value={target}
              disabled={!!created}
              onChange={(e) => setTarget(e.target.value)}
            >
              <option value="new">Create a new campaign</option>
              {campaigns.map((c) => (
                <option key={c.id} value={c.id}>
                  {c.name}
                </option>
              ))}
            </select>
          </Field>
          {target === "new" && (
            <Field label="New campaign name">
              <input
                required
                maxLength={160}
                disabled={!!created}
                value={name}
                onChange={(e) => setName(e.target.value)}
              />
            </Field>
          )}
          <div className="selected-contact-preview">
            {contacts.map((id) => {
              const c = workspace.contacts.find((c) => c.id === id);
              return (
                <div key={id}>
                  <strong>{c?.name}</strong>
                  <small>{c?.email}</small>
                </div>
              );
            })}
          </div>
          <p className="field-hint">
            You can add contacts that still need review. Campaign membership
            locks when delivery is first released.
          </p>
        </div>
        <Footer
          onClose={onClose}
          busy={busy}
          label={
            dialog.draftIds?.length ? "Attach existing drafts" : "Add contacts"
          }
        />
      </form>
    </Modal>
  );
}

function SaveFilterDialog({
  dialog,
  onClose,
}: {
  dialog: Extract<DialogState, { kind: "saveFilter" }>;
  onClose: () => void;
}) {
  const { mutate, busy } = useApp();
  const [name, setName] = useState(dialog.filter?.name || "");
  const [criteria, setCriteria] = useState<ContactFilterCriteria>(() =>
    contactFilterCriteria(dialog.criteria || dialog.filter),
  );
  const [lists, setLists] = useState(() =>
    Object.fromEntries(
      (["tagsAll", "tagsAny", "tagsNone", "regions", "languages"] as const).map(
        (key) => [key, criteria[key].join(", ")],
      ),
    ),
  );
  const field = (
    key: "tagsAll" | "tagsAny" | "tagsNone" | "regions" | "languages",
    label: string,
  ) => (
    <Field label={label}>
      <input
        value={lists[key]}
        onChange={(e) => setLists((old) => ({ ...old, [key]: e.target.value }))}
      />
    </Field>
  );
  async function save() {
    if (
      await mutate<SavedFilter>(
        "save_filter",
        {
          ...criteria,
          ...Object.fromEntries(
            Object.entries(lists).map(([key, value]) => [
              key,
              splitList(value),
            ]),
          ),
          name,
          ...(dialog.filter
            ? { id: dialog.filter.id, version: dialog.filter.version }
            : {}),
        },
        "Contact filter saved.",
      )
    )
      onClose();
  }
  return (
    <Modal
      title={dialog.filter ? "Edit saved filter" : "Save contact filter"}
      description="Saved filters are reusable contact searches. Campaigns retain their own selected contacts."
      onClose={onClose}
    >
      <form onSubmit={(e) => submit(e, save)}>
        <div className="form-fields">
          <Field label="Filter name">
            <input
              autoFocus
              required
              maxLength={160}
              value={name}
              onChange={(e) => setName(e.target.value)}
            />
          </Field>
          <Field label="Search text">
            <input
              value={criteria.query}
              onChange={(e) =>
                setCriteria((old) => ({ ...old, query: e.target.value }))
              }
            />
          </Field>
          {field("tagsAll", "All of these tags")}
          {field("tagsAny", "Any of these tags")}
          {field("tagsNone", "Exclude these tags")}
          <div className="field-grid">
            {field("regions", "Regions")}
            {field("languages", "Languages")}
          </div>
          <p className="field-hint">
            Separate values with commas. Review-state, suppression, and any
            explicit contact restrictions from your search are retained.
          </p>
        </div>
        <footer className="form-footer">
          {dialog.filter && (
            <Button
              variant="ghost"
              disabled={busy}
              onClick={() =>
                void mutate(
                  "delete_filter",
                  { id: dialog.filter!.id, version: dialog.filter!.version },
                  "Saved filter deleted.",
                ).then((result) => {
                  if (result) onClose();
                })
              }
            >
              Delete filter
            </Button>
          )}
          <Button onClick={onClose}>Cancel</Button>
          <Button type="submit" variant="primary" disabled={busy}>
            Save filter
          </Button>
        </footer>
      </form>
    </Modal>
  );
}

function DraftDialog({
  dialog,
  onClose,
}: {
  dialog: Extract<DialogState, { kind: "draft" }>;
  onClose: () => void;
}) {
  const { workspace, mutate, busy } = useApp();
  const d = dialog.draft;
  const thread = dialog.thread;
  const [contactId, setContactId] = useState(
    d?.contactId ||
      thread?.contactId ||
      dialog.contactId ||
      workspace.contacts[0]?.id ||
      "",
  );
  const [subject, setSubject] = useState(
    d?.subject ||
      (thread && !dialog.branch
        ? thread.subject.toLowerCase().startsWith("re:")
          ? thread.subject
          : `Re: ${thread.subject}`
        : ""),
  );
  const [body, setBody] = useState(d?.body || "");
  const [schedule, setSchedule] = useState(dateInput(d?.notBefore));
  const contact = workspace.contacts.find((c) => c.id === contactId);
  const readOnly = Boolean(d && terminal(d.state));
  async function save() {
    const input = {
      ...(d
        ? { id: d.id, version: d.version }
        : thread && !dialog.branch
          ? { threadId: thread.id }
          : {
              contactId,
              ...(dialog.branch && thread ? { parentThreadId: thread.id } : {}),
            }),
      subject,
      body,
      notBefore: schedule ? new Date(schedule).toISOString() : null,
    };
    if (!d && dialog.campaignId) {
      const campaign = workspace.campaigns.find(
        (c) => c.id === dialog.campaignId,
      );
      if (
        campaign &&
        (await mutate(
          "upsert_campaign_drafts",
          {
            campaignId: campaign.id,
            version: campaign.version,
            items: [
              {
                contactId,
                subject,
                body,
                notBefore: schedule ? new Date(schedule).toISOString() : null,
              },
            ],
          },
          "Campaign draft saved for review.",
        ))
      )
        onClose();
    } else if (await mutate("save_draft", input, "Draft saved for review."))
      onClose();
  }
  return (
    <Modal
      title={
        readOnly
          ? "Message details"
          : d
            ? "Edit draft"
            : dialog.branch
              ? "New conversation branch"
              : thread
                ? "Write a reply"
                : "New message"
      }
      description={
        readOnly
          ? "This message is already in flight or complete."
          : "Saving keeps the message in drafts. Approval and release are separate actions."
      }
      onClose={onClose}
      wide
    >
      <form onSubmit={(e) => submit(e, save)}>
        <div className="form-fields">
          {!d && !thread ? (
            <Field label="Recipient">
              <select
                required
                value={contactId}
                onChange={(e) => setContactId(e.target.value)}
              >
                <option value="" disabled>
                  Select a contact
                </option>
                {workspace.contacts.map((c) => (
                  <option key={c.id} value={c.id}>
                    {c.name} — {c.email}
                  </option>
                ))}
              </select>
            </Field>
          ) : (
            <div className="recipient-line">
              <strong>{contact?.name}</strong>
              <span>{d?.to || contact?.email}</span>
              {d && <Badge>{d.state}</Badge>}
            </div>
          )}
          {contact && !eligible(contact) && (
            <div className="inline-note">
              You can prepare this draft now. Review the contact before
              approving outreach.
            </div>
          )}
          <Field label="Subject">
            <input
              autoFocus
              required
              maxLength={300}
              readOnly={readOnly}
              value={subject}
              onChange={(e) => setSubject(e.target.value)}
            />
          </Field>
          <Field label="Message">
            <textarea
              required
              rows={12}
              maxLength={30000}
              readOnly={readOnly}
              value={body}
              onChange={(e) => setBody(e.target.value)}
            />
          </Field>
          <Field
            label="Earliest delivery"
            hint="Optional, in your local time zone. You must still approve and release the draft."
          >
            <input
              type="datetime-local"
              disabled={readOnly}
              value={schedule}
              onChange={(e) => setSchedule(e.target.value)}
            />
          </Field>
          {d && !readOnly && ["Approved", "Queued"].includes(d.state) && (
            <div className="inline-note">
              Saving changes cancels the queued version and removes its
              approval.
            </div>
          )}
        </div>
        {readOnly ? (
          <footer className="form-footer">
            <Button onClick={onClose}>Close</Button>
          </footer>
        ) : (
          <Footer onClose={onClose} busy={busy} label="Save draft" />
        )}
      </form>
    </Modal>
  );
}

function ReleaseDialog({
  drafts,
  campaign,
  onClose,
}: {
  drafts: Draft[];
  campaign?: Campaign;
  onClose: () => void;
}) {
  const { settings, mutate, busy } = useApp();
  const capture = settings.mail.mode.startsWith("Capture");
  async function release() {
    if (
      await mutate(
        "queue_drafts",
        { items: drafts.map((d) => ({ id: d.id, version: d.version })) },
        capture
          ? "Released to the local capture queue."
          : "Approved messages released to the sending queue.",
      )
    )
      onClose();
  }
  return (
    <Modal
      title={
        campaign
          ? `Dispatch ${campaign.name}`
          : `Release ${drafts.length} approved ${drafts.length === 1 ? "message" : "messages"}`
      }
      description="Review the recipients and delivery mode before release."
      onClose={onClose}
      wide
    >
      <div className="form-fields">
        <div className="release-mode">
          <Send size={20} />
          <div>
            <strong>{settings.mail.mode}</strong>
            <p>From {settings.mail.from}</p>
            {capture ? (
              <small>
                Messages will be saved as .eml files on this computer. No
                external email will be sent.
              </small>
            ) : (
              <small>
                These messages will be submitted to your configured SMTP server.
                Scheduled messages wait until their earliest delivery time.
              </small>
            )}
          </div>
        </div>
        <div className="table-scroll">
          <table>
            <thead>
              <tr>
                <th>Recipient</th>
                <th>Subject</th>
                <th>Earliest delivery</th>
              </tr>
            </thead>
            <tbody>
              {drafts.map((d) => (
                <tr key={d.id}>
                  <td>{d.to}</td>
                  <td>{d.subject}</td>
                  <td>
                    {d.notBefore ? formatDate(d.notBefore) : "Immediately"}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
        <p className="muted small-text">
          Only these approved versions will be released. If a recipient,
          message, or conversation has changed, release is rejected so you can
          review it again.
        </p>
      </div>
      <footer className="form-footer">
        <Button onClick={onClose}>Keep held</Button>
        <Button
          variant="primary"
          disabled={busy || !drafts.length}
          onClick={() => void release()}
        >
          <Send />
          {capture ? "Release to capture" : "Send approved messages"}
        </Button>
      </footer>
    </Modal>
  );
}

function WorkspaceDialog({ onClose }: { onClose: () => void }) {
  const { run, refresh, selectWorkspace, busy } = useApp();
  const [name, setName] = useState("");
  async function create() {
    const result = await run(async () => {
      const w = await api<Workspace>("/api/workspaces", "POST", { name });
      await refresh();
      return w;
    }, "Workspace created.");
    if (result) {
      selectWorkspace(result.id);
      onClose();
    }
  }
  return (
    <Modal
      title="New workspace"
      description="Keep a project’s contacts, campaigns, and correspondence together."
      onClose={onClose}
    >
      <form onSubmit={(e) => submit(e, create)}>
        <div className="form-fields">
          <Field label="Workspace name">
            <input
              autoFocus
              required
              maxLength={120}
              value={name}
              onChange={(e) => setName(e.target.value)}
            />
          </Field>
        </div>
        <Footer onClose={onClose} busy={busy} label="Create workspace" />
      </form>
    </Modal>
  );
}

function SimulateDialog({
  dialog,
  onClose,
}: {
  dialog: Extract<DialogState, { kind: "simulate" }>;
  onClose: () => void;
}) {
  const { workspace, mutate, busy } = useApp();
  const contact = workspace.contacts.find(
    (c) => c.id === dialog.thread?.contactId,
  );
  const prior = workspace.messages
    .filter(
      (m) => m.threadId === dialog.thread?.id && m.direction === "Outbound",
    )
    .at(-1);
  const [from, setFrom] = useState(contact?.email || "");
  const [subject, setSubject] = useState(
    dialog.thread ? `Re: ${dialog.thread.subject}` : "",
  );
  const [body, setBody] = useState("");
  const [automatic, setAutomatic] = useState(false);
  async function simulate() {
    if (
      await mutate(
        "simulate_inbound",
        { from, subject, body, inReplyTo: prior?.messageId || "", automatic },
        "Simulated message received.",
      )
    )
      onClose();
  }
  return (
    <Modal
      title="Test an incoming message"
      description="Create a clearly marked simulation to try inbox routing and reply preparation. No email is sent."
      onClose={onClose}
    >
      <form onSubmit={(e) => submit(e, simulate)}>
        <div className="form-fields">
          <Field label="From">
            <input
              type="email"
              required
              value={from}
              onChange={(e) => setFrom(e.target.value)}
            />
          </Field>
          <Field label="Subject">
            <input
              required
              maxLength={300}
              value={subject}
              onChange={(e) => setSubject(e.target.value)}
            />
          </Field>
          <Field label="Message">
            <textarea
              required
              value={body}
              onChange={(e) => setBody(e.target.value)}
            />
          </Field>
          <label className="check-row">
            <input
              type="checkbox"
              checked={automatic}
              onChange={(e) => setAutomatic(e.target.checked)}
            />
            Automatic reply (such as out of office)
          </label>
        </div>
        <Footer onClose={onClose} busy={busy} label="Simulate incoming" />
      </form>
    </Modal>
  );
}

function GrantDialog({ onClose }: { onClose: () => void }) {
  type CreatedGrant = Grant & {
    token: string;
    configuration?: Record<string, unknown> | null;
    warning?: string;
  };
  const { workspace, run, refresh, busy } = useApp();
  const [name, setName] = useState("");
  const [canWrite, setCanWrite] = useState(true);
  const [created, setCreated] = useState<CreatedGrant | null>(null);
  const [copied, setCopied] = useState(false);
  async function create() {
    const result = await run(async () => {
      const g = await api<CreatedGrant>("/api/connections", "POST", {
        workspaceId: workspace.id,
        name,
        canWrite,
      });
      await refresh();
      return g;
    });
    if (result) setCreated(result);
  }
  const config = created?.configuration
    ? JSON.stringify(created.configuration, null, 2)
    : "";
  return (
    <Modal
      title={created ? "Connect your agent" : "New agent connection"}
      description={
        created
          ? "Copy this configuration now. The token is shown once."
          : `This connection can access only ${workspace.name}.`
      }
      onClose={onClose}
      wide
    >
      {created ? (
        <>
          <div className="form-fields agent-secret-card">
            {config ? (
              <>
                <div className="inline-note">
                  Add this configuration to your agent client and keep DISPATCH
                  running. It contains a private token for this workspace.
                </div>
                <pre className="secret-config agent-configuration">
                  {config}
                </pre>
              </>
            ) : (
              <div className="inline-error" role="alert">
                This connection was created, but DISPATCH could not determine
                its launch command. Open the standalone application and create a
                new connection, then revoke this unused connection in Settings.
                {created.warning && <p>{created.warning}</p>}
              </div>
            )}
            <Button
              disabled={!config}
              onClick={() =>
                void run(async () => {
                  await navigator.clipboard.writeText(config);
                  setCopied(true);
                  return true;
                })
              }
            >
              {copied ? <Check /> : <Copy />}
              {copied ? "Copied" : "Copy configuration"}
            </Button>
          </div>
          <footer className="form-footer">
            <Button variant="primary" onClick={onClose}>
              Done
            </Button>
          </footer>
        </>
      ) : (
        <form onSubmit={(e) => submit(e, create)}>
          <div className="form-fields">
            <Field label="Connection name">
              <input
                autoFocus
                required
                maxLength={120}
                placeholder="e.g. Codex"
                value={name}
                onChange={(e) => setName(e.target.value)}
              />
            </Field>
            <label className="check-row">
              <input
                type="checkbox"
                checked={canWrite}
                onChange={(e) => setCanWrite(e.target.checked)}
              />
              <span>
                Allow preparation
                <small>
                  Create and edit contacts, filters, campaigns, and drafts.
                  Uncheck for read-only access.
                </small>
              </span>
            </label>
            <div className="inline-note">
              Agents can prepare work for review. Approval, recipient
              permission, and release stay with you.
            </div>
          </div>
          <Footer onClose={onClose} busy={busy} label="Create connection" />
        </form>
      )}
    </Modal>
  );
}
