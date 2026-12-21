import { useEffect, useState } from "react";
import { ArrowUpRight, Box, Plus, Search } from "lucide-react";
import { Badge, Button, EmptyState, Field, Modal } from "@unasserted/ui";
import { useApp } from "./context";
import { action } from "./api";
import { formatDate, splitList } from "./types";
import type {
  Campaign,
  Contact,
  Coverage,
  CreatorChannel,
  Product,
} from "./types";
import { Inventory } from "./Inventory";
import "./inspect-minimal.css";

function Source({ url, label }: { url: string; label?: string }) {
  return /^https?:\/\//i.test(url) ? (
    <a className="outreach-link" href={url} target="_blank" rel="noreferrer">
      {label || url} <ArrowUpRight size={14} />
    </a>
  ) : (
    <span>{label || url}</span>
  );
}

function values(form: HTMLFormElement) {
  const data = new FormData(form);
  return (field: string) => String(data.get(field) ?? "").trim();
}

export function ProductsView({
  initialProductId = "",
}: {
  initialProductId?: string;
}) {
  const { workspace, mutate, busy, selectCampaign } = useApp();
  const [selected, setSelected] = useState(initialProductId);
  const [query, setQuery] = useState("");
  const matches = workspace.products.filter((p) =>
    `${p.name} ${p.storeUrl}`
      .toLowerCase()
      .includes(query.trim().toLowerCase()),
  );
  const [editing, setEditing] = useState<Product | "new" | null>(null);
  const current =
    workspace.products.find((p) => p.id === selected) ?? workspace.products[0];
  const baseline = editing && editing !== "new" ? editing : null;
  const campaigns = current
    ? workspace.campaigns.filter((c) => c.productId === current.id)
    : [];
  const add = (
    <Button variant="primary" onClick={() => setEditing("new")}>
      <Plus size={16} />
      Add product
    </Button>
  );

  async function save(form: HTMLFormElement) {
    const get = values(form);
    const result = await mutate<Product>(
      "save_product",
      {
        ...(baseline && { id: baseline.id, version: baseline.version }),
        name: get("name"),
        storeUrl: get("storeUrl"),
        languages: splitList(get("languages")),
        facts: get("facts"),
        assets: get("assets")
          .split(/\r?\n/)
          .map((x) => x.trim())
          .filter(Boolean),
        approved: get("approved") === "on",
      },
      "Product revision saved.",
    );
    if (result) {
      setSelected(result.id);
      setQuery("");
      setEditing(null);
    }
  }

  return (
    <>
      {!current ? (
        <EmptyState icon={<Box />} title="Add your first product" action={add}>
          Share approved facts, assets and links across campaigns.
        </EmptyState>
      ) : (
        <div className="product-layout product-inspector">
          <div className="product-list">
            {add}
            <select
              className="product-switcher"
              aria-label="Selected product"
              value={current.id}
              onChange={(e) => {
                setSelected(e.target.value);
                setQuery("");
              }}
            >
              {workspace.products.map((p) => (
                <option key={p.id} value={p.id}>
                  {p.name} · Revision {p.version}
                </option>
              ))}
            </select>
            {(workspace.products.length > 5 || query) && (
              <label className="search-field">
                <Search size={15} />
                <input
                  type="search"
                  aria-label="Search products"
                  placeholder="Search products"
                  value={query}
                  onChange={(e) => setQuery(e.target.value)}
                />
              </label>
            )}
            {!matches.length && (
              <p className="field-hint">No matching products.</p>
            )}
            {matches.map((p) => (
              <button
                type="button"
                key={p.id}
                aria-pressed={p.id === current.id}
                onClick={() => setSelected(p.id)}
              >
                <strong>{p.name}</strong>
                <small>
                  {p.approved ? "Approved" : "Draft"} · Revision {p.version}
                </small>
              </button>
            ))}
          </div>
          <div className="outreach-detail">
            <div className="row-actions">
              <h2>{current.name}</h2>
              <Badge tone={current.approved ? "good" : "neutral"}>
                {current.approved ? "Approved" : "Draft"}
              </Badge>
              <Button className="small" onClick={() => setEditing(current)}>
                Edit product
              </Button>
            </div>
            <Source url={current.storeUrl} />
            {!!current.languages.length && (
              <p className="field-hint">
                Languages · {current.languages.join(", ")}
              </p>
            )}
            <p className="preserve-lines">
              {current.facts || "No product facts recorded."}
            </p>
            {!!current.assets.length && (
              <section>
                <h3>Press assets</h3>
                {current.assets.map((a) => (
                  <p key={a}>
                    <Source url={a} />
                  </p>
                ))}
              </section>
            )}
            <section>
              <h3>Campaigns using this product</h3>
              {campaigns.length ? (
                <div className="row-actions">
                  {campaigns.map((c) => (
                    <Button
                      className="small"
                      key={c.id}
                      onClick={() => selectCampaign(c.id)}
                    >
                      {c.name}
                      {c.state === "Archived" && " · Archived"}
                      <ArrowUpRight size={13} />
                    </Button>
                  ))}
                </div>
              ) : (
                <p className="field-hint">
                  {current.approved
                    ? "No linked campaigns yet."
                    : "Approve a revision before linking a campaign."}
                </p>
              )}
            </section>
            <Inventory key={current.id} productId={current.id} />
          </div>
        </div>
      )}
      {editing && (
        <Modal
          title={baseline ? "Edit product" : "New product"}
          onClose={() => setEditing(null)}
        >
          <form
            onSubmit={(e) => {
              e.preventDefault();
              void save(e.currentTarget);
            }}
          >
            <div className="form-fields">
              <Field label="Product name">
                <input
                  data-autofocus
                  required
                  name="name"
                  defaultValue={baseline?.name}
                />
              </Field>
              <Field label="Store URL">
                <input
                  type="url"
                  required
                  name="storeUrl"
                  defaultValue={baseline?.storeUrl}
                />
              </Field>
              <Field label="Languages" hint="Separate languages with commas.">
                <input
                  name="languages"
                  defaultValue={baseline?.languages.join(", ")}
                />
              </Field>
              <Field
                label="Product facts"
                hint="Use only details you are ready to share."
              >
                <textarea
                  required
                  name="facts"
                  rows={5}
                  defaultValue={baseline?.facts}
                />
              </Field>
              <Field label="Press assets" hint="One public URL per line.">
                <textarea
                  name="assets"
                  rows={2}
                  defaultValue={baseline?.assets.join("\n")}
                />
              </Field>
              <label className="check-row">
                <input name="approved" type="checkbox" />
                <span>
                  Approve this revision for outreach
                  <small>
                    Leave unchecked to save a draft. Changes may invalidate
                    prepared messages.
                  </small>
                </span>
              </label>
            </div>
            <footer className="form-footer">
              <Button onClick={() => setEditing(null)}>Cancel</Button>
              <Button type="submit" variant="primary" disabled={busy}>
                Save product
              </Button>
            </footer>
          </form>
        </Modal>
      )}
    </>
  );
}

export function CreatorResearch({ contact }: { contact: Contact }) {
  const { workspace, busy, mutate } = useApp();
  const [editing, setEditing] = useState<CreatorChannel | "new" | null>(null);
  const channel = editing && editing !== "new" ? editing : null;
  const channels = workspace.creatorChannels.filter(
    (c) => c.contactId === contact.id,
  );
  async function save(form: HTMLFormElement) {
    const get = values(form);
    const result = await mutate(
      "upsert_creator_evidence",
      {
        contactId: contact.id,
        platform: get("platform"),
        language: get("language"),
        url: get("url"),
        samples: get("sample")
          ? [
              {
                url: get("sample"),
                title: get("title"),
                views: Number(get("views")),
                publishedAt: new Date(get("date")).toISOString(),
              },
            ]
          : [],
      },
      "Channel evidence saved.",
    );
    if (result) setEditing(null);
  }
  return (
    <section>
      <div className="row-actions">
        <h3>Creator research</h3>
        <Button className="small" onClick={() => setEditing("new")}>
          Add channel
        </Button>
      </div>
      {channels.map((c) => (
        <details key={c.id} className="outreach-channel">
          <summary>
            {c.platform} · {c.language}
          </summary>
          <Source url={c.url} />
          {workspace.contentSamples
            .filter((s) => s.channelId === c.id)
            .map((s) => (
              <p key={s.id}>
                <Source url={s.url} label={s.title} />
                <br />
                <small>
                  {s.views.toLocaleString()} views · {formatDate(s.publishedAt)}
                </small>
              </p>
            ))}
          <Button className="small" onClick={() => setEditing(c)}>
            Add content sample
          </Button>
        </details>
      ))}
      {editing && (
        <Modal
          title={channel ? "Add content sample" : "Add creator channel"}
          onClose={() => setEditing(null)}
        >
          <form
            onSubmit={(e) => {
              e.preventDefault();
              void save(e.currentTarget);
            }}
          >
            <div className="form-fields">
              <Field label="Platform">
                <input
                  name="platform"
                  required
                  readOnly={!!channel}
                  defaultValue={channel?.platform}
                />
              </Field>
              <Field label="Channel URL">
                <input
                  type="url"
                  name="url"
                  required
                  readOnly={!!channel}
                  defaultValue={channel?.url}
                />
              </Field>
              <Field label="Channel language">
                <input
                  name="language"
                  readOnly={!!channel}
                  defaultValue={channel?.language || contact.language}
                />
              </Field>
              {channel && (
                <>
                  <Field label="Content title">
                    <input required name="title" />
                  </Field>
                  <Field label="Content URL">
                    <input required type="url" name="sample" />
                  </Field>
                  <Field label="View count">
                    <input required type="number" min={0} name="views" />
                  </Field>
                  <Field label="Published">
                    <input required type="date" name="date" />
                  </Field>
                </>
              )}
            </div>
            <footer className="form-footer">
              <Button onClick={() => setEditing(null)}>Cancel</Button>
              <Button type="submit" disabled={busy} variant="primary">
                Save evidence
              </Button>
            </footer>
          </form>
        </Modal>
      )}
    </section>
  );
}

// Ignore stale reads on navigation, a new campaign selection or a newer workspace revision.
function useReport<T>(
  name: string,
  campaignId: string,
  offset = 0,
  enabled = true,
) {
  const { workspace } = useApp();
  const [result, setResult] = useState<{ data?: T; error?: string }>({});
  useEffect(() => {
    if (!enabled) return;
    let active = true;
    setResult({});
    void action<T>(workspace.id, name, {
      ...(campaignId && { campaignId }),
      ...(name === "preview_audience" && { offset, limit: 25 }),
    })
      .then((data) => {
        if (active) setResult({ data });
      })
      .catch((e) => {
        if (active) setResult({ error: String(e) });
      });
    return () => {
      active = false;
    };
  }, [name, campaignId, offset, enabled, workspace.id, workspace.revision]);
  return result;
}

type Audience = {
  total: number;
  nextOffset: number | null;
  items: {
    contactId: string;
    name: string;
    medianViews: number | null;
    holds: string[];
    canPrepare: boolean;
  }[];
};

export function CampaignProduct({ campaign }: { campaign: Campaign }) {
  const { workspace, busy, mutate, navigate } = useApp();
  const [open, setOpen] = useState(false);
  const [offset, setOffset] = useState(0);
  const products = workspace.products.filter(
    (p) => p.approved || p.id === campaign.productId,
  );
  const { data, error } = useReport<Audience>(
    "preview_audience",
    campaign.id,
    offset,
    open,
  );
  return (
    <details
      className="campaign-settings"
      onToggle={(event) => setOpen(event.currentTarget.open)}
    >
      <summary>Product and creator fit</summary>
      <div className="outreach-detail">
        {products.length ? (
          <Field
            label="Linked product"
            hint="Changing the product can invalidate prepared messages."
          >
            <select
              value={campaign.productId || ""}
              disabled={busy || campaign.state === "Released"}
              onChange={(e) =>
                void mutate(
                  "assign_product",
                  {
                    campaignId: campaign.id,
                    version: campaign.version,
                    productId: e.target.value || null,
                  },
                  "Campaign product updated.",
                )
              }
            >
              <option value="">No product</option>
              {products.map((p) => (
                <option key={p.id} value={p.id} disabled={!p.approved}>
                  {p.name}
                  {!p.approved && " · Draft"}
                </option>
              ))}
            </select>
          </Field>
        ) : (
          <div>
            <Button onClick={() => navigate("Products")}>
              Set up a product
            </Button>
          </div>
        )}
        {error && <p role="alert">{error}</p>}
        {data && (
          <>
            <h3>Audience preview · {data.total.toLocaleString()}</h3>
            <p className="field-hint">
              Preparation eligibility is separate from permission to send.
            </p>
            <div className="table-scroll">
              <table>
                <thead>
                  <tr>
                    <th>Creator</th>
                    <th>Median views</th>
                    <th>Preparation</th>
                  </tr>
                </thead>
                <tbody>
                  {data.items.map((row) => (
                    <tr key={row.contactId}>
                      <td>{row.name}</td>
                      <td>{row.medianViews?.toLocaleString() ?? "—"}</td>
                      <td>
                        {row.canPrepare
                          ? "Ready"
                          : row.holds.join(" · ") || "Held"}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
            {(offset > 0 || data.nextOffset != null) && (
              <div className="row-actions">
                <Button
                  disabled={!offset}
                  onClick={() => setOffset(Math.max(offset - 25, 0))}
                >
                  Previous
                </Button>
                <Button
                  disabled={data.nextOffset == null}
                  onClick={() => setOffset(data.nextOffset ?? 0)}
                >
                  Next
                </Button>
              </div>
            )}
          </>
        )}
      </div>
    </details>
  );
}

type Metrics = {
  recipients: number;
  submitted: number;
  replies: number;
  coverage: number;
  views: number;
};
type Report = Metrics & {
  wishlists: number | null;
  byLanguage: (Metrics & { language: string })[];
};

export function AnalyticsView({
  initialCampaignId = "",
}: {
  initialCampaignId?: string;
}) {
  const { workspace, mutate, busy } = useApp();
  const [campaignId, setCampaignId] = useState(initialCampaignId);
  const [editing, setEditing] = useState<Coverage | "new" | "import" | null>(
    null,
  );
  const { data, error } = useReport<Report>("get_performance", campaignId);
  const campaign = workspace.campaigns.find((c) => c.id === campaignId);
  const coverage = workspace.coverage.filter(
    (c) => !campaign || c.campaignId === campaignId,
  );
  const baseline = editing && typeof editing !== "string" ? editing : null;
  const [day, setDay] = useState("");
  const previous = workspace.attributionImports.find(
    (a) => a.campaignId === campaignId && a.day === day,
  );
  const members = workspace.contacts.filter((c) =>
    campaign?.contactIds.includes(c.id),
  );
  async function save(form: HTMLFormElement) {
    const get = values(form);
    const result =
      editing === "import"
        ? await mutate(
            "import_attribution",
            {
              campaignId,
              day,
              wishlists: Number(get("wishlists")),
              version: previous?.version,
            },
            "Daily wishlist total saved.",
          )
        : await mutate(
            "record_coverage",
            {
              campaignId,
              contactId: get("contactId"),
              title: get("title"),
              url: get("url"),
              views: Number(get("views")),
              version: baseline?.version,
            },
            "Coverage verified.",
          );
    if (result) setEditing(null);
  }
  const totals = data
    ? ([
        ["Recipients", data.recipients],
        ["Submitted", data.submitted],
        ["Replies", data.replies],
        ["Verified videos", data.coverage],
        ["Views", data.views],
        ["Attributed wishlists", data.wishlists],
      ] as const)
    : [];
  return (
    <div className="outreach-detail report-inspector">
      <div className="row-actions">
        <select
          aria-label="Report campaign"
          value={campaignId}
          onChange={(e) => setCampaignId(e.target.value)}
        >
          <option value="">All campaigns</option>
          {workspace.campaigns.map((c) => (
            <option key={c.id} value={c.id}>
              {c.name}
            </option>
          ))}
        </select>
        {!!campaign && (
          <>
            <Button
              disabled={!members.length}
              onClick={() => setEditing("new")}
            >
              Record coverage
            </Button>
            <Button
              onClick={() => {
                setDay("");
                setEditing("import");
              }}
            >
              Enter wishlist total
            </Button>
          </>
        )}
      </div>
      {error && <p role="alert">{error}</p>}
      {data && (
        <>
          <div className="outreach-totals">
            {totals.map(([label, value]) => (
              <div key={label}>
                <span>{label}</span>
                <strong>{value?.toLocaleString() ?? "—"}</strong>
              </div>
            ))}
          </div>
          <p className="field-hint">
            Submissions exclude local captures.
            {data.wishlists == null && " Wishlist data unavailable."}
          </p>
          {!!data.byLanguage.length && (
            <section>
              <h3>By language</h3>
              <div className="table-scroll">
                <table>
                  <thead>
                    <tr>
                      <th>Language</th>
                      <th>Recipients</th>
                      <th>Submitted</th>
                      <th>Replies</th>
                      <th>Coverage</th>
                      <th>Views</th>
                    </tr>
                  </thead>
                  <tbody>
                    {data.byLanguage.map((row) => (
                      <tr key={row.language}>
                        <td>{row.language || "Unknown"}</td>
                        <td>{row.recipients}</td>
                        <td>{row.submitted}</td>
                        <td>{row.replies}</td>
                        <td>{row.coverage}</td>
                        <td>{row.views.toLocaleString()}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            </section>
          )}
        </>
      )}
      <section>
        <h3>Creator coverage</h3>
        {coverage.length ? (
          <div className="table-scroll">
            <table>
              <thead>
                <tr>
                  <th>Title</th>
                  <th>Creator</th>
                  <th>Views</th>
                  <th>Verification</th>
                </tr>
              </thead>
              <tbody>
                {coverage.map((c) => (
                  <tr key={c.id}>
                    <td>
                      <Source url={c.url} label={c.title} />
                    </td>
                    <td>
                      {
                        workspace.contacts.find(
                          (person) => person.id === c.contactId,
                        )?.name
                      }
                    </td>
                    <td>{c.views.toLocaleString()}</td>
                    <td>
                      <Button
                        className="small"
                        onClick={() => {
                          setCampaignId(c.campaignId);
                          setEditing(c);
                        }}
                      >
                        {c.verified ? "Update views" : "Review source"}
                      </Button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        ) : (
          <p className="field-hint">
            {campaign
              ? "No coverage recorded for this campaign."
              : "Select a campaign to enter verified coverage and daily Steam attribution."}
          </p>
        )}
      </section>
      {editing && campaign && (
        <Modal
          title={
            editing === "import"
              ? "Daily attributed wishlists"
              : "Verify creator coverage"
          }
          description={campaign.name}
          onClose={() => setEditing(null)}
        >
          <form
            onSubmit={(e) => {
              e.preventDefault();
              void save(e.currentTarget);
            }}
          >
            <div className="form-fields">
              {editing === "import" ? (
                <>
                  <Field label="Report date">
                    <input
                      required
                      type="date"
                      value={day}
                      onChange={(e) => setDay(e.target.value)}
                    />
                  </Field>
                  <Field
                    label="Wishlist count"
                    hint={
                      previous
                        ? "This will replace the existing daily total."
                        : "Enter the count attributed to this campaign."
                    }
                  >
                    <input
                      key={day}
                      type="number"
                      required
                      name="wishlists"
                      min={0}
                      defaultValue={previous?.wishlists}
                    />
                  </Field>
                </>
              ) : (
                <>
                  <Field label="Creator">
                    <select
                      required
                      name="contactId"
                      defaultValue={baseline?.contactId || ""}
                    >
                      <option disabled value="">
                        Choose a creator
                      </option>
                      {members
                        .filter((c) => !baseline || c.id === baseline.contactId)
                        .map((c) => (
                          <option key={c.id} value={c.id}>
                            {c.name}
                          </option>
                        ))}
                    </select>
                  </Field>
                  <Field label="Title">
                    <input
                      required
                      name="title"
                      defaultValue={baseline?.title}
                    />
                  </Field>
                  <Field label="Source URL">
                    <input
                      required
                      type="url"
                      name="url"
                      readOnly={!!baseline}
                      defaultValue={baseline?.url}
                    />
                  </Field>
                  <Field label="Views">
                    <input
                      type="number"
                      min={0}
                      required
                      name="views"
                      defaultValue={baseline?.views}
                    />
                  </Field>
                </>
              )}
            </div>
            <footer className="form-footer">
              <Button onClick={() => setEditing(null)}>Cancel</Button>
              <Button variant="primary" disabled={busy} type="submit">
                {editing === "import" ? "Save total" : "Verify coverage"}
              </Button>
            </footer>
          </form>
        </Modal>
      )}
    </div>
  );
}
