import { Mail, Plus, Pencil, Ban, Check } from "lucide-react";
import { useState } from "react";
import { Modal } from "./Modal";
import {
  useClient,
  useRows,
  FieldSearch,
  Pager,
  Empty,
  type Contact,
} from "./shared";

export function ContactForm({
  contact,
  address,
  close,
}: {
  contact?: Contact;
  address?: string;
  close: () => void;
}) {
  const { run, busy } = useClient();
  return (
    <Modal title={contact ? "Edit contact" : "New contact"} onClose={close}>
      <form
        className="stack"
        onSubmit={async (e) => {
          e.preventDefault();
          const data = new FormData(e.currentTarget);
          const saved = await run(
            "save_contact",
            {
              ...Object.fromEntries(data),
              tags: String(data.get("tags"))
                .split(",")
                .map((s) => s.trim())
                .filter(Boolean),
            },
            "Contact saved",
          );
          if (saved) close();
        }}
      >
        <label>
          Email
          <input
            type="email"
            name="email"
            required
            readOnly={!!contact || !!address}
            defaultValue={contact?.email || address}
          />
        </label>
        <label>
          Name
          <input
            name="name"
            maxLength={120}
            defaultValue={contact?.name}
            data-autofocus
          />
        </label>
        <label>
          Tags
          <input
            name="tags"
            placeholder="Separate tags with commas"
            defaultValue={contact?.tags.join(", ")}
          />
        </label>
        <label>
          Notes
          <textarea
            name="notes"
            rows={4}
            maxLength={4000}
            defaultValue={contact?.notes}
          />
        </label>
        <p>
          Saving an address does not grant permission to send marketing mail.
        </p>
        <button className="primary" disabled={busy}>
          Save contact
        </button>
      </form>
    </Modal>
  );
}

export function Contacts() {
  const { go, route, run, busy } = useClient();
  const [query, setQuery] = useState(route.query || "");
  const [offset, setOffset] = useState(0);
  const [edit, setEdit] = useState<Contact | "new">();
  const rows = useRows<Contact>("search_contacts", { query, offset });
  return (
    <div className="scroll">
      <div className="content">
        <div className="line">
          <FieldSearch
            label="Search contacts"
            value={query}
            change={(q) => {
              setQuery(q);
              setOffset(0);
            }}
          />
          <button className="primary" onClick={() => setEdit("new")}>
            <Plus /> New contact
          </button>
        </div>
        {!rows?.length && (
          <Empty
            title={
              !rows
                ? "Loading…"
                : query
                  ? "No matching contacts"
                  : "Your address book is empty"
            }
          >
            <p>Save people from a thread or add an address here.</p>
          </Empty>
        )}
        {rows?.map((c) => (
          <article key={c.email} className="event stack">
            <div className="line">
              <b>{c.name || c.email}</b>
              {c.name && <span>{c.email}</span>}
              {c.blocked && <small className="warning">Blocked</small>}
              {c.tags.map((tag) => (
                <small className="pill" key={tag}>
                  {tag}
                </small>
              ))}
            </div>
            {c.notes && <p className="prose">{c.notes}</p>}
            <div className="line">
              <button onClick={() => go({ page: "Inbox", query: c.email })}>
                <Mail />
                Related threads
              </button>
              <button onClick={() => setEdit(c)}>
                <Pencil />
                Edit
              </button>
              <button
                disabled={busy}
                onClick={() => {
                  if (
                    !c.blocked ||
                    confirm(
                      "Allow delivery to this recipient again? Check their consent first.",
                    )
                  )
                    run("set_blocked", { email: c.email, blocked: !c.blocked });
                }}
              >
                {c.blocked ? (
                  <>
                    <Check />
                    Unblock
                  </>
                ) : (
                  <>
                    <Ban />
                    Block
                  </>
                )}
              </button>
            </div>
          </article>
        ))}
        <Pager offset={offset} count={rows?.length} setOffset={setOffset} />
        {edit && (
          <ContactForm
            contact={edit === "new" ? undefined : edit}
            close={() => setEdit(undefined)}
          />
        )}
      </div>
    </div>
  );
}
