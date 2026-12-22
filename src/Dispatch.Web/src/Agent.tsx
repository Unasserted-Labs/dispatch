import { Pause, Play } from "lucide-react";
import { useEffect, useState } from "react";
import { action } from "./api";
import { Empty, useClient } from "./shared";

type AgentConfig = {
  version: number;
  instructions: string;
  minutes: number;
  enabled: boolean;
  paused: boolean;
  onInbound: boolean;
  autoSend: boolean;
  ai: string;
};

function Runner({ config }: { config: AgentConfig }) {
  const { run, busy, status } = useClient();
  return (
    <section className="event stack">
      <div className="line">
        <h2>
          Agent is{" "}
          {!config.enabled
            ? "off"
            : config.paused || status.paused
              ? "paused"
              : "running"}
        </h2>
        {config.enabled && (
          <button
            className="quiet"
            disabled={busy}
            onClick={() => run(config.paused ? "resume_agent" : "pause_agent")}
          >
            {config.paused ? (
              <>
                <Play /> Resume agent
              </>
            ) : (
              <>
                <Pause /> Pause agent
              </>
            )}
          </button>
        )}
      </div>
      {config.enabled && status.paused && (
        <p>Resume mailbox submissions to allow the agent to run.</p>
      )}
      {config.enabled ? (
        <p>
          {config.ai} · {config.onInbound ? "New mail" : "Manual tasks"}
          {config.minutes > 0 && " · Scheduled check"}
          {" · "}
          {config.autoSend ? "Same-thread replies" : "Drafts only"}
        </p>
      ) : (
        <p>
          You can prepare instructions now. Mail and connected MCP clients work
          without an AI connection. Saving these settings keeps the agent off.
        </p>
      )}
    </section>
  );
}

type EditorProps = { config: AgentConfig; onSave: (next: AgentConfig) => void };

function Instructions({ config, onSave }: EditorProps) {
  const { run, busy } = useClient();
  const [edit, setEdit] = useState<{ version: number; text: string }>();
  const stale = !!edit && edit.version !== config.version;
  return (
    <form
      className="event stack"
      onSubmit={async (e) => {
        e.preventDefault();
        if (!edit || stale) return;
        const saved = await run<AgentConfig>(
          "update_instructions",
          { instructions: edit.text, version: edit.version },
          "Instructions saved",
        );
        if (saved) {
          onSave(saved);
          setEdit(undefined);
        }
      }}
    >
      <div className="line">
        <h2>Instructions</h2>
        <span className="pill">Version {config.version}</span>
      </div>
      <label>
        Markdown
        <textarea
          rows={8}
          placeholder="Describe when to draft, how to reply and what needs your review."
          maxLength={12000}
          disabled={busy}
          value={edit?.text ?? config.instructions}
          onChange={(e) =>
            setEdit({
              version: edit?.version ?? config.version,
              text: e.target.value,
            })
          }
        />
      </label>
      <small>
        Keep passwords, tokens and private keys out of instructions.
      </small>
      {stale && (
        <p className="warning">
          The saved configuration changed. Copy any edits you want to keep and
          reload the saved version.
        </p>
      )}
      <div className="line">
        <button
          className="primary"
          disabled={busy || stale || !edit || edit.text === config.instructions}
        >
          Save instructions
        </button>
        {edit && (
          <button
            type="button"
            disabled={busy}
            onClick={() => setEdit(undefined)}
          >
            {stale ? "Reload saved version" : "Discard changes"}
          </button>
        )}
      </div>
    </form>
  );
}

function Schedule({ config, onSave }: EditorProps) {
  const { run, busy } = useClient();
  const [edit, setEdit] = useState<{ version: number; value: string }>();
  const stale = !!edit && edit.version !== config.version;
  const minutes = Number(edit?.value ?? config.minutes);
  const valid = minutes === 0 || (minutes >= 5 && minutes <= 10080);
  return (
    <section className="event stack">
      <h2>Scheduled check</h2>
      <p>
        Check once after a new message arrives. A change to the conversation
        cancels the check. Set 0 to turn it off or choose 5 to 10,080 minutes.
      </p>
      <form
        className="line"
        onSubmit={async (e) => {
          e.preventDefault();
          if (!edit || stale || !valid) return;
          const saved = await run<AgentConfig>(
            "set_schedule",
            { minutes, version: edit.version },
            "Schedule saved",
          );
          if (saved) {
            onSave(saved);
            setEdit(undefined);
          }
        }}
      >
        <label>
          Delay in minutes
          <input
            type="number"
            min={0}
            max={10080}
            required
            disabled={busy}
            value={edit?.value ?? config.minutes}
            onChange={(e) =>
              setEdit({
                version: edit?.version ?? config.version,
                value: e.target.value,
              })
            }
          />
        </label>
        <button
          disabled={busy || stale || !valid || minutes === config.minutes}
        >
          Save schedule
        </button>
        {edit && (
          <button
            type="button"
            disabled={busy}
            onClick={() => setEdit(undefined)}
          >
            {stale ? "Reload saved version" : "Discard changes"}
          </button>
        )}
      </form>
      {stale && (
        <p className="warning">
          The configuration changed. Reload the saved version before editing.
        </p>
      )}
    </section>
  );
}

export function Agent() {
  const {
    status: { mailboxId },
    revision,
    report,
  } = useClient();
  const [config, setConfig] = useState<AgentConfig>();
  useEffect(() => {
    let active = true;
    action<AgentConfig>(mailboxId, "get_agent_config")
      .then((next) => {
        if (active) setConfig(next);
      })
      .catch((error) => {
        if (active) report(error);
      });
    return () => {
      active = false;
    };
  }, [mailboxId, revision, report]);
  if (!config) return <Empty title="Loading agent settings…" />;
  return (
    <div className="scroll">
      <div className="content">
        <Runner config={config} />
        <Instructions config={config} onSave={setConfig} />
        <Schedule config={config} onSave={setConfig} />
      </div>
    </div>
  );
}
