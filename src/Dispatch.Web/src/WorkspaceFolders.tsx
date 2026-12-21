import { useEffect, useRef, useState } from "react";
import { createPortal } from "react-dom";
import {
  ChevronDown,
  ChevronRight,
  Folder,
  FolderOpen,
  FolderPlus,
  Megaphone,
  MoreHorizontal,
  Pencil,
  Plus,
  Search,
  Trash2,
} from "lucide-react";
import { Button, Field, Modal } from "@unasserted/ui";
import { useApp } from "./context";
import type { Campaign, CampaignFolder } from "./types";

type FolderAction =
  | { kind: "folder"; folder?: CampaignFolder; parentId?: string | null }
  | { kind: "delete"; folder: CampaignFolder }
  | { kind: "move"; campaign: Campaign };
type MenuTarget = {
  folder?: CampaignFolder;
  campaign?: Campaign;
  x: number;
  y: number;
  trigger: HTMLElement | null;
};

/** ATLAS ConversationList hierarchy and action-popover controls, backed by campaign folders. */
export function WorkspaceFolders({ newCampaign }: { newCampaign: () => void }) {
  const {
    workspace,
    selectedCampaignId,
    selectCampaign,
    selectedFolderId,
    selectFolder,
    busy,
  } = useApp();
  const activeCampaigns = workspace.campaigns.filter(
    (c) => c.state !== "Archived",
  );
  const archived = workspace.campaigns.filter((c) => c.state === "Archived");
  const [query, setQuery] = useState("");
  const [collapsed, setCollapsed] = useState<Set<string>>(() => {
    try {
      return new Set(
        JSON.parse(
          localStorage.getItem(`dispatch.folders.${workspace.id}`) || "[]",
        ),
      );
    } catch {
      return new Set();
    }
  });
  const [menu, setMenu] = useState<MenuTarget | null>(null);
  const [editing, setEditing] = useState<FolderAction | null>(null);
  const folders = workspace.folders || [];
  const byId = new Map(folders.map((folder) => [folder.id, folder]));
  useEffect(() => {
    try {
      localStorage.setItem(
        `dispatch.folders.${workspace.id}`,
        JSON.stringify([...collapsed]),
      );
    } catch {
      /* Optional. */
    }
  }, [collapsed, workspace.id]);
  const matches = (name: string) =>
    !query || name.toLocaleLowerCase().includes(query.toLocaleLowerCase());
  const visibleFolders = new Set<string>();
  function showAncestors(id: string | null) {
    const visited = new Set<string>();
    while (id && !visited.has(id)) {
      visibleFolders.add(id);
      visited.add(id);
      id = byId.get(id)?.parentId || null;
    }
  }
  folders
    .filter((folder) => matches(folder.name))
    .forEach((folder) => showAncestors(folder.id));
  activeCampaigns
    .filter((campaign) => matches(campaign.name))
    .forEach((campaign) => showAncestors(campaign.folderId || null));
  const openMenu = (
    target: { folder?: CampaignFolder; campaign?: Campaign },
    trigger: HTMLElement,
    x?: number,
    y?: number,
  ) => {
    const rect = trigger.getBoundingClientRect();
    setMenu({ ...target, trigger, x: x ?? rect.right, y: y ?? rect.bottom });
  };
  function renderCampaign(campaign: Campaign, depth: number) {
    if (!matches(campaign.name)) return null;
    const count = workspace.drafts.filter(
      (draft) => draft.campaignId === campaign.id && draft.state === "Draft",
    ).length;
    return (
      <div
        className="conversation-row"
        style={{ paddingLeft: Math.min(depth, 8) * 13 }}
        key={campaign.id}
        onContextMenu={(event) => {
          event.preventDefault();
          openMenu(
            { campaign },
            event.currentTarget,
            event.clientX,
            event.clientY,
          );
        }}
      >
        <span className="conversation-chevron" />
        <button
          className={`conversation-link ${selectedCampaignId === campaign.id ? "active" : ""}`}
          aria-label={`Open campaign: ${campaign.name}`}
          aria-current={selectedCampaignId === campaign.id ? "page" : undefined}
          onClick={() => selectCampaign(campaign.id)}
        >
          <Megaphone size={15} />
          <span>{campaign.name}</span>
          {count > 0 && <span className="count-pill">{count}</span>}
        </button>
        <button
          className="tree-actions icon-button"
          aria-label={`Actions for ${campaign.name}`}
          aria-haspopup="menu"
          onClick={(event) => openMenu({ campaign }, event.currentTarget)}
        >
          <MoreHorizontal size={16} />
        </button>
      </div>
    );
  }
  function renderFolder(
    folder: CampaignFolder,
    depth = 0,
    ancestors = new Set<string>(),
  ) {
    if (!visibleFolders.has(folder.id) || ancestors.has(folder.id)) return null;
    const children = folders.filter(
      (candidate) =>
        candidate.parentId === folder.id && visibleFolders.has(candidate.id),
    );
    const campaigns = activeCampaigns.filter(
      (campaign) => campaign.folderId === folder.id,
    );
    const expanded = !!query || !collapsed.has(folder.id),
      next = new Set(ancestors).add(folder.id);
    const toggle = () =>
      setCollapsed((old) => {
        const value = new Set(old);
        if (expanded) value.add(folder.id);
        else value.delete(folder.id);
        return value;
      });
    return (
      <div className="conversation-branch" key={folder.id}>
        <div
          className="conversation-row"
          style={{ paddingLeft: Math.min(depth, 8) * 13 }}
          onContextMenu={(event) => {
            event.preventDefault();
            openMenu(
              { folder },
              event.currentTarget,
              event.clientX,
              event.clientY,
            );
          }}
        >
          <button
            className="conversation-chevron icon-button"
            aria-label={`${expanded ? "Collapse" : "Expand"} folder ${folder.name}`}
            aria-expanded={expanded}
            onClick={toggle}
          >
            {expanded ? <ChevronDown size={13} /> : <ChevronRight size={13} />}
          </button>
          <button
            className={`conversation-link ${selectedFolderId === folder.id && !selectedCampaignId ? "active" : ""}`}
            aria-label={`Open folder: ${folder.name}`}
            onClick={() => selectFolder(folder.id)}
          >
            {expanded ? <FolderOpen size={15} /> : <Folder size={15} />}
            <span>{folder.name}</span>
          </button>
          <button
            className="tree-actions icon-button"
            aria-label={`Actions for folder ${folder.name}`}
            aria-haspopup="menu"
            onClick={(event) => openMenu({ folder }, event.currentTarget)}
          >
            <MoreHorizontal size={16} />
          </button>
        </div>
        {expanded && (
          <>
            {children.map((child) => renderFolder(child, depth + 1, next))}
            {campaigns.map((campaign) => renderCampaign(campaign, depth + 1))}
          </>
        )}
      </div>
    );
  }
  return (
    <section className="conversation-sidebar" aria-label="Campaign folders">
      <div className="sidebar-section-label">
        <span>CAMPAIGNS</span>
        <span className="folder-heading-actions">
          <button
            className="icon-button"
            aria-label="New folder"
            title="New folder"
            onClick={() =>
              setEditing({ kind: "folder", parentId: selectedFolderId })
            }
          >
            <FolderPlus size={15} />
          </button>
          <button
            className="icon-button"
            aria-label="Create campaign from sidebar"
            title="New campaign"
            onClick={newCampaign}
          >
            <Plus size={15} />
          </button>
        </span>
      </div>
      {(folders.length > 0 || activeCampaigns.length > 5) && (
        <label className="conversation-search">
          <Search size={14} />
          <input
            aria-label="Search campaigns and folders"
            placeholder="Find a campaign…"
            value={query}
            onChange={(event) => setQuery(event.target.value)}
          />
        </label>
      )}
      <nav className="conversation-list" aria-label="Campaigns and folders">
        <button
          className={`root-tree-button ${selectedFolderId === null && !selectedCampaignId ? "active" : ""}`}
          onClick={() => selectFolder(null)}
        >
          <FolderOpen size={15} />
          <span>All campaigns</span>
          <span className="count-pill">{activeCampaigns.length}</span>
        </button>
        {folders
          .filter((folder) => !folder.parentId || !byId.has(folder.parentId))
          .map((folder) => renderFolder(folder))}
        {activeCampaigns
          .filter(
            (campaign) => !campaign.folderId || !byId.has(campaign.folderId),
          )
          .map((campaign) => renderCampaign(campaign, 0))}
        {!activeCampaigns.length && !folders.length && (
          <p className="conversation-list-empty">
            Campaigns and folders will appear here.
          </p>
        )}
        {archived.length > 0 && (
          <details>
            <summary>Archived ({archived.length})</summary>
            {archived.map((c) => (
              <button
                className="conversation-link"
                key={c.id}
                onClick={() => selectCampaign(c.id)}
              >
                {c.name}
              </button>
            ))}
          </details>
        )}
      </nav>
      {menu && (
        <FolderMenu
          menu={menu}
          onClose={() => setMenu(null)}
          onAction={(value) => {
            setEditing(value);
            setMenu(null);
          }}
          disabled={busy}
        />
      )}
      {editing && (
        <FolderDialog
          key={`${editing.kind}:${editing.kind === "move" ? editing.campaign.id : editing.folder?.id}`}
          value={editing}
          onClose={() => setEditing(null)}
        />
      )}
    </section>
  );
}
function FolderMenu({
  menu,
  onClose,
  onAction,
  disabled,
}: {
  menu: MenuTarget;
  onClose: () => void;
  onAction: (value: FolderAction) => void;
  disabled: boolean;
}) {
  const ref = useRef<HTMLDivElement>(null);
  useEffect(() => {
    ref.current?.querySelector<HTMLButtonElement>("button")?.focus();
    const click = (event: PointerEvent) => {
      if (!ref.current?.contains(event.target as Node)) onClose();
    };
    const key = (event: KeyboardEvent) => {
      if (event.key === "Escape") {
        event.preventDefault();
        onClose();
      }
      if (["ArrowDown", "ArrowUp", "Home", "End"].includes(event.key)) {
        event.preventDefault();
        const entries = [
          ...(ref.current?.querySelectorAll<HTMLButtonElement>(
            "button:not(:disabled)",
          ) || []),
        ];
        const current = entries.indexOf(
          document.activeElement as HTMLButtonElement,
        );
        entries[
          event.key === "Home"
            ? 0
            : event.key === "End"
              ? entries.length - 1
              : (current +
                  (event.key === "ArrowDown" ? 1 : entries.length - 1)) %
                entries.length
        ]?.focus();
      }
      if (event.key === "Tab") onClose();
    };
    document.addEventListener("pointerdown", click);
    document.addEventListener("keydown", key);
    return () => {
      document.removeEventListener("pointerdown", click);
      document.removeEventListener("keydown", key);
      menu.trigger?.focus();
    };
  }, []);
  return createPortal(
    <div
      ref={ref}
      role="menu"
      aria-label={menu.folder ? "Folder actions" : "Campaign actions"}
      className="chat-actions-popover folder-context-menu"
      style={{
        left: Math.max(8, Math.min(menu.x - 225, window.innerWidth - 245)),
        top: Math.max(8, Math.min(menu.y, window.innerHeight - 185)),
      }}
    >
      {menu.folder && (
        <>
          <button
            role="menuitem"
            disabled={disabled}
            onClick={() =>
              onAction({ kind: "folder", parentId: menu.folder!.id })
            }
          >
            <FolderPlus size={15} />
            New subfolder
          </button>
          <button
            role="menuitem"
            disabled={disabled}
            onClick={() => onAction({ kind: "folder", folder: menu.folder })}
          >
            <Pencil size={15} />
            Rename or move folder
          </button>
          <button
            role="menuitem"
            disabled={disabled}
            onClick={() => onAction({ kind: "delete", folder: menu.folder! })}
          >
            <Trash2 size={15} />
            Delete folder
          </button>
        </>
      )}
      {menu.campaign && (
        <button
          role="menuitem"
          disabled={disabled}
          onClick={() => onAction({ kind: "move", campaign: menu.campaign! })}
        >
          <Folder size={15} />
          Move to folder
        </button>
      )}
    </div>,
    document.body,
  );
}
function FolderDialog({
  value,
  onClose,
}: {
  value: FolderAction;
  onClose: () => void;
}) {
  const { workspace, mutate, busy, selectedFolderId, selectFolder } = useApp();
  const folder = "folder" in value ? value.folder : undefined;
  const [name, setName] = useState(folder?.name || "");
  const [parentId, setParentId] = useState(
    value.kind === "move"
      ? value.campaign.folderId || ""
      : folder?.parentId ||
          (value.kind === "folder" ? value.parentId || "" : ""),
  );
  const folders = workspace.folders || [];
  function descendant(candidate: CampaignFolder) {
    const seen = new Set<string>();
    let current: CampaignFolder | undefined = candidate;
    while (current && !seen.has(current.id)) {
      if (current.id === folder?.id) return true;
      seen.add(current.id);
      current = folders.find((item) => item.id === current?.parentId);
    }
    return false;
  }
  const title =
    value.kind === "delete"
      ? "Delete folder"
      : value.kind === "move"
        ? "Move campaign"
        : folder
          ? "Edit folder"
          : "New folder";
  async function submit() {
    let result;
    if (value.kind === "delete") {
      result = await mutate(
        "delete_folder",
        { id: value.folder.id, version: value.folder.version },
        "Folder deleted. Campaigns and child folders were preserved.",
      );
      if (result !== undefined && selectedFolderId === value.folder.id)
        selectFolder(value.folder.parentId || null);
    } else if (value.kind === "move")
      result = await mutate(
        "move_campaign",
        {
          campaignId: value.campaign.id,
          version: value.campaign.version,
          folderId: parentId || null,
        },
        "Campaign moved.",
      );
    else
      result = await mutate(
        "save_folder",
        {
          ...(folder ? { id: folder.id, version: folder.version } : {}),
          name,
          parentId: parentId || null,
        },
        "Folder saved.",
      );
    if (result !== undefined) onClose();
  }
  return (
    <Modal title={title} onClose={onClose}>
      <form
        onSubmit={(event) => {
          event.preventDefault();
          void submit();
        }}
      >
        <div className="form-fields">
          {value.kind === "delete" ? (
            <p>
              Delete <strong>{value.folder.name}</strong>? Its campaigns and
              child folders move to the parent folder. Contacts, messages, and
              approvals stay with their campaigns.
            </p>
          ) : (
            <>
              {value.kind === "folder" && (
                <Field label="Folder name">
                  <input
                    data-autofocus
                    required
                    maxLength={160}
                    value={name}
                    onChange={(event) => setName(event.target.value)}
                  />
                </Field>
              )}
              <Field
                label={
                  value.kind === "move" ? "Destination folder" : "Parent folder"
                }
              >
                <select
                  value={parentId}
                  onChange={(event) => setParentId(event.target.value)}
                >
                  <option value="">Workspace root</option>
                  {folders
                    .filter((item) => !descendant(item))
                    .map((item) => (
                      <option key={item.id} value={item.id}>
                        {item.name}
                      </option>
                    ))}
                </select>
              </Field>
            </>
          )}
        </div>
        <footer className="modal-footer">
          <Button variant="ghost" disabled={busy} onClick={onClose}>
            Cancel
          </Button>
          <Button
            variant={value.kind === "delete" ? "danger" : "primary"}
            type="submit"
            disabled={busy || (value.kind === "folder" && !name.trim())}
          >
            {value.kind === "delete"
              ? "Delete folder"
              : value.kind === "move"
                ? "Move campaign"
                : "Save folder"}
          </Button>
        </footer>
      </form>
    </Modal>
  );
}
