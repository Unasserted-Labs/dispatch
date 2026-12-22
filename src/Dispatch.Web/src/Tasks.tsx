import { useState } from "react";
import { ArrowUpRight, Check, ClipboardPlus, Eye, History } from "lucide-react";
import {
  date,
  FieldSearch,
  Pager,
  useClient,
  useRows,
  type Preview,
} from "./shared";
import { Modal } from "./Modal";

type Job = {
  id: string;
  thread: string;
  trigger: string;
  requester: string;
  status: string;
  result: string;
  due: number;
  version: number;
  canSend: boolean;
  at: number;
};
type Tryout = { action: string; body: string };

function JobRow({
  job,
  inThread,
  close,
}: {
  job: Job;
  inThread: boolean;
  close?: () => void;
}) {
  const { busy, run, go } = useClient();
  const pending = ["Queued", "Running"].includes(job.status);
  return (
    <article className="event stack">
      <div className="line">
        <b>{job.trigger.charAt(0).toUpperCase() + job.trigger.slice(1)}</b>
        <span className={job.status === "Decision" ? "warning" : "pill"}>
          {job.status}
        </span>
        <time>{date(job.at)}</time>
      </div>
      <small>
        Requested by {job.requester} · Version {job.version} ·{" "}
        {job.canSend ? "Same-thread replies" : "Drafts only"}
      </small>
      {pending && job.due > job.at && <p>Due {date(job.due)}</p>}
      {job.result && <p className="prose">{job.result}</p>}
      <div className="line">
        {!inThread && (
          <button onClick={() => go({ page: "Inbox", thread: job.thread })}>
            Open thread <ArrowUpRight />
          </button>
        )}
        {pending && (
          <button
            disabled={busy}
            onClick={async () => {
              if (
                await run(
                  "cancel_task",
                  { id: job.id },
                  "Cancellation requested",
                )
              )
                close?.();
            }}
          >
            Cancel task
          </button>
        )}
        {job.status === "Decision" && (
          <button
            disabled={busy}
            onClick={async () => {
              if (
                confirm(
                  "Mark this decision as reviewed? No reply will be sent.",
                ) &&
                (await run("resolve_task", { id: job.id }, "Decision reviewed"))
              )
                close?.();
            }}
          >
            <Check />
            Mark reviewed
          </button>
        )}
      </div>
    </article>
  );
}

export function TaskLink({ id }: { id: string }) {
  const { run, busy } = useClient();
  const [open, setOpen] = useState<Job>();
  return (
    <>
      <button
        className="quiet"
        disabled={busy}
        onClick={async () => setOpen(await run<Job>("get_task", { id }))}
      >
        Open task <ArrowUpRight />
      </button>
      {open && (
        <Modal title="Task details" onClose={() => setOpen(undefined)}>
          <JobRow
            job={open}
            inThread={false}
            close={() => setOpen(undefined)}
          />
        </Modal>
      )}
    </>
  );
}

function List({ thread }: { thread?: string }) {
  const [offset, setOffset] = useState(0);
  const rows = useRows<Job>("list_tasks", { offset, thread });
  return (
    <>
      {!rows?.length && (
        <p>{rows ? "No tasks on this page." : "Loading tasks…"}</p>
      )}
      {rows?.map((job) => (
        <JobRow key={job.id} job={job} inThread={!!thread} />
      ))}
      <Pager offset={offset} count={rows?.length} setOffset={setOffset} />
    </>
  );
}

function ChooseThread({ choose }: { choose: (row: Preview) => void }) {
  const [offset, setOffset] = useState(0);
  const [query, setQuery] = useState("");
  const rows = useRows<Preview>("search_threads", {
    filter: "inbox",
    query,
    offset,
  });
  return (
    <div className="stack">
      <FieldSearch
        label="Find an incoming thread"
        value={query}
        change={(q) => {
          setQuery(q);
          setOffset(0);
        }}
      />
      {!rows?.length && (
        <p>
          {rows ? "No incoming conversations found." : "Loading conversations…"}
        </p>
      )}
      <div>
        {rows?.map((row) => (
          <button
            className="thread"
            key={row.thread}
            onClick={() => choose(row)}
            aria-label={row.subject || "(No subject)"}
          >
            <b>{row.subject || "(No subject)"}</b>
            <small>
              {row.direction === "inbox" ? row.sender : row.recipient} ·{" "}
              {date(row.at)}
            </small>
          </button>
        ))}
      </div>
      <Pager offset={offset} count={rows?.length} setOffset={setOffset} />
    </div>
  );
}

function TaskDialog({
  preview,
  close,
  canSend,
}: {
  preview: boolean;
  close: () => void;
  canSend: boolean;
}) {
  const { busy, run, status } = useClient();
  const [selected, setSelected] = useState<Preview>();
  const [output, setOutput] = useState<Tryout>();
  async function test(thread: string) {
    const result = await run<Tryout>("preview_agent", { thread });
    setOutput(result);
  }
  return (
    <Modal title={preview ? "Preview thread" : "Assign task"} onClose={close}>
      {!selected ? (
        <ChooseThread choose={setSelected} />
      ) : (
        <div className="stack">
          <div className="line">
            <b>{selected.subject || "(No subject)"}</b>
            <button
              disabled={busy}
              className="quiet"
              onClick={() => {
                setSelected(undefined);
                setOutput(undefined);
              }}
            >
              Change thread
            </button>
          </div>
          <p>{selected.preview}</p>
          {preview ? (
            <>
              <p>
                Uses saved instructions. This preview will not save a draft or
                send a message.
              </p>
              {status.ai !== "scripted" && (
                <p className="warning">
                  Thread content will go to your connected AI provider. Usage
                  limits and charges may apply.
                </p>
              )}
              <button
                className="primary"
                disabled={busy}
                onClick={() => test(selected.thread)}
              >
                Run preview
              </button>
              {output && (
                <section className="stack preview" role="status">
                  <b>{output.action}</b>
                  <div className="prose">{output.body}</div>
                </section>
              )}
            </>
          ) : (
            <form
              className="stack"
              onSubmit={async (e) => {
                e.preventDefault();
                const form = new FormData(e.currentTarget);
                const due = form.get("due");
                const task = await run(
                  "assign_task",
                  {
                    thread: selected.thread,
                    instruction: form.get("instruction"),
                    due: due ? new Date(String(due)).getTime() : undefined,
                  },
                  "Task queued",
                );
                if (task) close();
              }}
            >
              <label>
                One-time instruction
                <textarea
                  required
                  rows={4}
                  name="instruction"
                  maxLength={2000}
                />
              </label>
              <label>
                Run at local time · optional
                <input name="due" type="datetime-local" />
              </label>
              <p>
                {canSend
                  ? status.live
                    ? "This task may send a live reply to the original sender."
                    : "This task may capture a same-thread reply locally."
                  : "The agent can only prepare a draft or request a decision."}
              </p>
              <button className="primary" disabled={busy}>
                Queue task
              </button>
            </form>
          )}
        </div>
      )}
    </Modal>
  );
}

export function ThreadTasks({ thread }: { thread: string }) {
  const [show, setShow] = useState(false);
  const rows = useRows<Job>("list_tasks", { thread, offset: 0 });
  if (!rows?.length) return null;
  const decision = rows.some((job) => job.status === "Decision");
  return (
    <>
      <button
        className={decision ? "warning" : ""}
        onClick={() => setShow(true)}
      >
        <History />
        {decision ? "Review decision" : "Task history"}
      </button>
      {show && (
        <Modal title="Task history" onClose={() => setShow(false)}>
          <List thread={thread} />
        </Modal>
      )}
    </>
  );
}

export function TaskActions({
  connected,
  running,
  canSend,
}: {
  connected: boolean;
  running: boolean;
  canSend: boolean;
}) {
  const [mode, setMode] = useState<"preview" | "assign">();
  return (
    <div className="line">
      <button disabled={!connected} onClick={() => setMode("preview")}>
        <Eye />
        Preview thread
      </button>
      <button disabled={!running} onClick={() => setMode("assign")}>
        <ClipboardPlus />
        Assign task
      </button>
      <button
        className="quiet"
        onClick={() => {
          const tasks = document.getElementById("recent-tasks");
          tasks?.focus();
          tasks?.scrollIntoView();
        }}
      >
        <History />
        Recent tasks
      </button>
      {mode && (
        <TaskDialog
          preview={mode === "preview"}
          close={() => setMode(undefined)}
          canSend={canSend}
        />
      )}
    </div>
  );
}

export function Tasks() {
  return (
    <section className="event stack">
      <h2 id="recent-tasks" tabIndex={-1}>
        Recent tasks
      </h2>
      <List />
    </section>
  );
}
