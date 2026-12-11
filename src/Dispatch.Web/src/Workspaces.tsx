import { useState } from "react";
import {
  Check,
  ChevronRight,
  FolderOpen,
  LoaderCircle,
  Pencil,
  Plus,
  X,
} from "lucide-react";
import { Modal } from "@unasserted/ui";
import { action, api } from "./api";
import { useApp } from "./context";
import type { Workspace } from "./types";

// ATLAS Workspaces.tsx manager and row structure with DISPATCH's workspace transport.
export function WorkspacesDialog({ onClose }: { onClose: () => void }) {
  const { workspaces, workspace, selectWorkspace, run, refresh, busy } =
    useApp();
  const [creating, setCreating] = useState(false),
    [editing, setEditing] = useState<string | null>(null);
  const [name, setName] = useState(""),
    [instructions, setInstructions] = useState("");
  return (
    <Modal
      title="Your workspaces"
      subtitle="Keep independent projects, contacts, and correspondence together."
      onClose={onClose}
      wide
    >
      <div className="workspace-manager">
        <div className="workspace-manager-tools">
          <span className="field-hint">
            Each workspace has its own contacts and campaigns.
          </span>
          <button
            className="button secondary small"
            onClick={() => {
              setCreating(true);
              setEditing(null);
              setName("");
              setInstructions("");
            }}
          >
            <Plus size={15} />
            New workspace
          </button>
        </div>
        <div className="workspace-list">
          {workspaces.map((item) => (
            <div
              key={item.id}
              className={`workspace-list-row ${item.id === workspace.id ? "selected" : ""}`}
            >
              {editing === item.id ? (
                <form
                  className="workspace-inline-rename"
                  onSubmit={(event) => {
                    event.preventDefault();
                    void run(async () => {
                      const state =
                        item.id === workspace.id
                          ? workspace
                          : await action<Workspace>(item.id, "snapshot");
                      await action(item.id, "save_workspace", {
                        name: name.trim(),
                        instructions: state.instructions,
                      });
                      await refresh();
                      setEditing(null);
                    }, "Workspace renamed.");
                  }}
                >
                  <label className="sr-only" htmlFor="rename-workspace">
                    Workspace name
                  </label>
                  <input
                    id="rename-workspace"
                    value={name}
                    autoFocus
                    maxLength={120}
                    onChange={(event) => setName(event.target.value)}
                    required
                  />
                  <button
                    className="icon-button"
                    type="submit"
                    aria-label="Save workspace name"
                    disabled={busy || !name.trim()}
                  >
                    <Check size={17} />
                  </button>
                  <button
                    className="icon-button"
                    type="button"
                    aria-label="Cancel rename"
                    onClick={() => setEditing(null)}
                  >
                    <X size={16} />
                  </button>
                </form>
              ) : (
                <>
                  <button
                    className="workspace-list-select"
                    onClick={() => {
                      selectWorkspace(item.id);
                      onClose();
                    }}
                  >
                    <FolderOpen size={20} />
                    <span>
                      <strong>{item.name}</strong>
                      <small>
                        {item.id === workspace.id
                          ? "Current workspace"
                          : "Outreach workspace"}
                      </small>
                    </span>
                    {item.id === workspace.id ? (
                      <Check size={16} />
                    ) : (
                      <ChevronRight size={16} />
                    )}
                  </button>
                  <div className="workspace-row-actions">
                    <button
                      className="icon-button"
                      aria-label={`Rename ${item.name}`}
                      title="Rename workspace"
                      disabled={busy}
                      onClick={() => {
                        setEditing(item.id);
                        setCreating(false);
                        setName(item.name);
                      }}
                    >
                      <Pencil size={15} />
                    </button>
                  </div>
                </>
              )}
            </div>
          ))}
        </div>
        {creating && (
          <form
            className="workspace-create-form"
            onSubmit={(event) => {
              event.preventDefault();
              void run(async () => {
                const created = await api<Workspace>(
                  "/api/workspaces",
                  "POST",
                  { name: name.trim() },
                );
                if (instructions.trim())
                  await action(created.id, "save_workspace", {
                    name: created.name,
                    instructions: instructions.trim(),
                  });
                await refresh();
                selectWorkspace(created.id);
                onClose();
                return true;
              }, "Workspace created.");
            }}
          >
            <h3>Create a workspace</h3>
            <div className="form-fields">
              <label>
                Workspace name
                <input
                  data-autofocus
                  value={name}
                  onChange={(event) => setName(event.target.value)}
                  maxLength={120}
                  placeholder="e.g. Game outreach"
                  required
                />
              </label>
              <label>
                Correspondence instructions
                <textarea
                  value={instructions}
                  onChange={(event) => setInstructions(event.target.value)}
                  rows={3}
                  maxLength={6000}
                  placeholder="The tone, goals, and context for this project."
                />
              </label>
            </div>
            <div className="inline-form-actions">
              <button
                type="button"
                className="button subtle-button"
                onClick={() => setCreating(false)}
              >
                Cancel
              </button>
              <button
                type="submit"
                className="button primary"
                disabled={busy || !name.trim()}
              >
                {busy ? (
                  <LoaderCircle size={16} className="spin" />
                ) : (
                  <Plus size={16} />
                )}
                Create workspace
              </button>
            </div>
          </form>
        )}
      </div>
      <footer className="modal-footer">
        <button className="button secondary" onClick={onClose}>
          Done
        </button>
      </footer>
    </Modal>
  );
}
