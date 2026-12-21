import { useEffect, useId, useRef, useState } from "react";
import { Modal } from "@unasserted/ui";
import {
  Activity,
  Box,
  CornerDownLeft,
  Inbox,
  Megaphone,
  Search,
  User,
  PanelsTopLeft,
  Settings2,
  BarChart3,
} from "lucide-react";
import { useApp } from "./context";
import type { Page, Workspace } from "./types";

export type Destination = {
  page: Page;
  id?: string;
  category?: "Correspondence" | "Needs decision" | "Needs routing";
};
export type Inspect = (target: Destination) => void;
type Hit = { title: string; subtitle: string; target: Destination };
const sections = {
  Overview: PanelsTopLeft,
  Campaigns: Megaphone,
  Contacts: User,
  Inbox,
  Products: Box,
  Analytics: BarChart3,
  Activity,
  Settings: Settings2,
} as const;

function matches(w: Workspace, query: string) {
  const words = query.toLowerCase().trim().split(/\s+/);
  const hits: Hit[] = [];
  function add(
    title: string,
    subtitle: string,
    target: Destination,
    extra = "",
  ) {
    if (
      words.every((word) =>
        (title + " " + subtitle + " " + extra).toLowerCase().includes(word),
      )
    )
      hits.push({ title, subtitle, target });
  }
  for (const page of Object.keys(sections) as (keyof typeof sections)[])
    add(page, "Go to page", { page });
  if (query.trim()) {
    for (const c of w.campaigns)
      add(c.name, "Campaign · " + c.state, { page: "Campaigns", id: c.id });
    for (const p of w.products)
      add(p.name, "Product", { page: "Products", id: p.id }, p.storeUrl);
    const contacts = new Map(w.contacts.map((c) => [c.id, c.name]));
    for (const c of w.contacts)
      add(
        c.name,
        c.email || "Contact · " + c.language,
        { page: "Contacts", id: c.id },
        [c.region, c.language, ...c.tags].join(" "),
      );
    for (const t of w.threads)
      add(
        t.subject || "Untitled conversation",
        "Inbox · " + (contacts.get(t.contactId) || "Conversation"),
        { page: "Inbox", id: t.id },
      );
  }
  return hits;
}

export function QuickFind({
  inspect,
  close,
}: {
  inspect: Inspect;
  close: () => void;
}) {
  const { workspace } = useApp();
  const [query, setQuery] = useState("");
  const [index, setIndex] = useState(0);
  const listId = useId();
  const list = useRef<HTMLDivElement>(null);
  const hits = matches(workspace, query);
  const active = Math.min(index, hits.length - 1);
  useEffect(() => {
    list.current?.children[active]?.scrollIntoView({ block: "nearest" });
  }, [active, query]);
  return (
    <Modal title="Search workspace" onClose={close}>
      <div className="find-box">
        <label>
          <Search size={16} />
          <input
            role="combobox"
            aria-expanded
            aria-autocomplete="list"
            aria-controls={listId}
            aria-activedescendant={active < 0 ? undefined : listId + active}
            data-autofocus
            aria-label="Search workspace records"
            placeholder="Pages, people, campaigns, products, subjects…"
            value={query}
            onChange={(e) => {
              setQuery(e.target.value);
              setIndex(0);
              if (list.current) list.current.scrollTop = 0;
            }}
            onKeyDown={(e) => {
              if (!hits.length || e.nativeEvent.isComposing) return;
              if (e.key === "ArrowDown" || e.key === "ArrowUp") {
                e.preventDefault();
                setIndex(
                  (active + (e.key === "ArrowDown" ? 1 : -1) + hits.length) %
                    hits.length,
                );
              }
              if (e.key === "Enter") {
                e.preventDefault();
                inspect(hits[active].target);
              }
            }}
          />
        </label>
        <div ref={list} id={listId} role="listbox" aria-label="Results">
          {hits.map(({ title, subtitle, target }, i) => {
            const Icon = sections[target.page as keyof typeof sections];
            return (
              <button
                type="button"
                role="option"
                aria-selected={i === active}
                key={target.page + target.id}
                id={listId + i}
                tabIndex={-1}
                onClick={() => inspect(target)}
              >
                <Icon size={16} />
                <span>
                  {title}
                  <small>{subtitle}</small>
                </span>
                {i === active && <CornerDownLeft size={13} />}
              </button>
            );
          })}
        </div>
        {!hits.length && <p>No matches in {workspace.name}.</p>}
      </div>
    </Modal>
  );
}
