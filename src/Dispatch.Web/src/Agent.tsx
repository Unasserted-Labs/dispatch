import { TaskActions, Tasks } from "./Tasks";
import { Pause, Play } from "lucide-react";
import { useEffect, useState } from "react";
import { action } from "./api";
import { Empty, useClient } from "./shared";

export type AgentConfig = {
  version: number;
  instructions: string;
  minutes: number;
  enabled: boolean;
  paused: boolean;
  onInbound: boolean;
  autoSend: boolean;
  ai: string;
  model: string;
  hourlyLimit: number;
  policyOwner: string;
  scheduleOwner: string;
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
          {config.autoSend
            ? status.live
              ? "Live same-thread replies"
              : "Local same-thread capture"
            : "Drafts only"}
          {" · "}
          {config.hourlyLimit} model attempts per hour
        </p>
      ) : (
        <p>
          You can prepare instructions now. Mail and connected MCP clients work
          without an AI connection.
        </p>
      )}
      {config.enabled && (
        <small>
          Saving a new configuration cancels pending tasks. Pausing preserves
          them.
        </small>
      )}
      <TaskActions
        connected={config.ai !== "off"}
        running={config.enabled && !status.paused && !config.paused}
        canSend={config.autoSend}
      />
    </section>
  );
}

function Connection({ config }: { config: AgentConfig }) {
  const { run, busy } = useClient();
  const off = config.ai === "off";
  return (
    <section className="event stack">
      <div className="line">
        <h2>AI connection</h2>
        <span className="pill">
          {off ? "Disconnected" : config.model || config.ai}
        </span>
      </div>
      <p>
        Scripted AI uses preset replies on this device. Use it to test
        automation with local capture or drafts.
      </p>
      <div className="line">
        {off ? (
          <button
            className="primary"
            disabled={busy}
            onClick={() =>
              run("configure_ai", { ai: "scripted" }, "Scripted AI connected")
            }
          >
            Connect scripted AI
          </button>
        ) : (
          <button
            disabled={busy}
            onClick={() =>
              run("configure_ai", { ai: "off" }, "Agent disconnected")
            }
          >
            Disconnect AI
          </button>
        )}
      </div>
    </section>
  );
}

function Automation({ config }: { config: AgentConfig }) {
  const { run, busy, status } = useClient();
  const [enabled, setEnabled] = useState(config.enabled);
  const [autoSend, setAutoSend] = useState(config.autoSend);
  const connected = config.ai !== "off";
  const restricted = status.live && config.ai === "scripted";
  return (
    <form
      className="event stack"
      onSubmit={async (e) => {
        e.preventDefault();
        const values = new FormData(e.currentTarget);
        if (
          enabled &&
          autoSend &&
          status.live &&
          !confirm(
            "Allow unattended live replies from " +
              status.email +
              " to the original sender?",
          )
        )
          return;
        await run(
          "configure_agent",
          {
            version: config.version,
            enabled,
            autoSend: autoSend && !restricted,
            onInbound: values.has("inbound"),
            hourlyLimit: Number(values.get("hourlyLimit")),
            live: status.live,
          },
          "Automation saved",
        );
      }}
    >
      <h2>Automation</h2>
      <label>
        <input
          name="inbound"
          type="checkbox"
          defaultChecked={config.onInbound}
        />
        Run on incoming mail
      </label>
      <label>
        <input
          type="checkbox"
          checked={autoSend && !restricted}
          disabled={restricted}
          onChange={(e) => setAutoSend(e.target.checked)}
        />
        Automatic replies
      </label>
      <p className={autoSend && status.live ? "warning" : ""}>
        {restricted
          ? "Scripted AI cannot send live replies."
          : autoSend
            ? "Only the original sender can receive a reply on the same thread. No added recipients or attachments."
            : "Drafts stay local for review. The agent cannot send."}
      </p>
      <div className="line">
        <label>
          Model attempts per hour
          <input
            name="hourlyLimit"
            required
            type="number"
            min={1}
            max={60}
            defaultValue={config.hourlyLimit}
          />
        </label>
      </div>
      <label>
        <input
          type="checkbox"
          disabled={!connected}
          checked={enabled}
          onChange={(e) => setEnabled(e.target.checked)}
        />
        Enable automation
      </label>
      <p>
        {connected
          ? "Leave Dispatch running to process tasks after external clients close."
          : "Connect AI before enabling automation."}
      </p>
      <div className="line">
        <button className="primary" disabled={busy || !connected}>
          Save automation
        </button>
      </div>
    </form>
  );
}

type EditorProps = { config: AgentConfig; onSave: (next: AgentConfig) => void };

function Instructions({ config, onSave }: EditorProps) {
  const { run, busy } = useClient();
  const [edit, setEdit] = useState<{ version: number; text: string }>();
  const delegated = config.policyOwner !== "owner";
  const stale = !!edit && edit.version !== config.version;
  return (
    <form
      className="event stack"
      onSubmit={async (e) => {
        e.preventDefault();
        if ((!edit && !delegated) || stale) return;
        const saved = await run<AgentConfig>(
          "update_instructions",
          {
            instructions: edit?.text ?? config.instructions,
            version: edit?.version ?? config.version,
          },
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
        Markdown instructions
        <textarea
          rows={5}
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
      {delegated && (
        <p className="warning">
          An MCP client set these instructions. Review the text before saving it
          under your authority.
        </p>
      )}
      {stale && (
        <p className="warning">
          The saved configuration changed. Copy any edits you want to keep and
          reload the saved version.
        </p>
      )}
      <div className="line">
        <button
          className="primary"
          disabled={
            busy ||
            stale ||
            (!delegated && (!edit || edit.text === config.instructions))
          }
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
  const delegated = config.scheduleOwner !== "owner";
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
          if ((!edit && !delegated) || stale || !valid) return;
          const saved = await run<AgentConfig>(
            "set_schedule",
            { minutes, version: edit?.version ?? config.version },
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
          disabled={
            busy ||
            stale ||
            !valid ||
            (!delegated && minutes === config.minutes)
          }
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
      {delegated && (
        <p className="warning">
          An MCP client set the schedule. Review it before saving it under your
          authority.
        </p>
      )}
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
        <Connection config={config} />
        <Instructions config={config} onSave={setConfig} />
        <Automation
          key={JSON.stringify([
            config.enabled,
            config.onInbound,
            config.autoSend,
            config.ai,
            config.hourlyLimit,
          ])}
          config={config}
        />
        <Schedule config={config} onSave={setConfig} />
        <Tasks />
      </div>
    </div>
  );
}
