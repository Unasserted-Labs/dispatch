import { Link2, Plus, ShieldCheck, Unplug } from "lucide-react";
import { Button } from "@unasserted/ui";
import { api } from "./api";
import { useApp } from "./context";
import type { OpenDialog } from "./types";

/** ATLAS agent connection surface, adapted to DISPATCH's workspace preparation grants. */
export function AgentConnections({ open }: { open: OpenDialog }) {
  const { workspace, settings, workspaces, run, refresh, busy } = useApp();
  const grants = settings.grants.filter(
    (grant) => grant.workspaceId === workspace.id,
  );
  return (
    <section className="agent-settings">
      <div className="agent-settings-intro">
        <span>
          <Link2 size={22} />
        </span>
        <div>
          <h3>Connect another assistant.</h3>
          <p>
            Give your agent scoped access to research contacts, organize
            campaigns, and prepare messages.
          </p>
        </div>
      </div>
      <div className="agent-boundary-note">
        <ShieldCheck size={17} />
        <p>
          Connections can read or prepare work in this workspace. You review
          contacts and messages, then explicitly release delivery.
        </p>
      </div>
      <div className="agent-list-toolbar">
        <span>Connections for {workspace.name}</span>
        <Button
          variant="primary"
          className="small"
          onClick={() => open({ kind: "grant" })}
        >
          <Plus size={15} />
          New connection
        </Button>
      </div>
      <div className="agent-grant-list">
        {grants.map((grant) => (
          <article
            key={grant.id}
            className={`agent-grant ${grant.revoked ? "revoked" : ""}`}
          >
            <div className="agent-grant-heading">
              <Link2 size={17} />
              <h4>{grant.name}</h4>
              {grant.revoked ? (
                <span className="outline-pill">Revoked</span>
              ) : (
                <div className="agent-grant-actions">
                  <Button
                    variant="ghost"
                    className="small"
                    disabled={busy}
                    aria-label={`Revoke ${grant.name}`}
                    onClick={() =>
                      void run(async () => {
                        await api(
                          `/api/connections/${encodeURIComponent(grant.id)}`,
                          "DELETE",
                        );
                        await refresh();
                        return true;
                      }, "Agent connection revoked.")
                    }
                  >
                    <Unplug size={14} />
                    Revoke
                  </Button>
                </div>
              )}
            </div>
            <p>
              {workspaces.find((item) => item.id === grant.workspaceId)?.name ||
                "Workspace"}
            </p>
            <div className="agent-permission-tags">
              <span>{grant.canWrite ? "Read & prepare" : "Read only"}</span>
            </div>
          </article>
        ))}
      </div>
      {!grants.length && (
        <div className="agent-empty">
          <Link2 size={27} />
          <h4>No connected assistants yet.</h4>
          <p>
            Create a connection for your assistant. It can prepare contacts and
            drafts while you retain the final decision.
          </p>
        </div>
      )}
    </section>
  );
}
