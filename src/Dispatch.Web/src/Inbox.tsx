import { useState, useEffect } from "react";
import {
  ArrowLeft,
  Maximize2,
  X,
  Search,
  SlidersHorizontal,
  Inbox as Tray,
  PenLine,
  Send,
  Trash2,
  UserRoundPlus,
  Reply,
  User,
  MailOpen,
  RefreshCw,
} from "lucide-react";
import {
  useClient,
  useRows,
  Empty,
  Pager,
  FieldSearch,
  date,
  type Message,
  type Preview,
  type Contact,
} from "./shared";
import { Modal } from "./Modal";
import { ThreadTasks } from "./Tasks";
import { ContactForm } from "./Contacts";
import { windowCommand } from "./desktop";

type Compose = {
  mode: "new" | "reply" | "edit" | "simulate";
  message?: Message;
};
const peer = (message: Message | Preview) =>
  ["inbox","filed"].includes(message.direction) ? message.sender : message.recipient;
function Composer({
  mode,
  message,
  close,
  open,
}: { close: () => void; open: (thread: string) => void } & Compose) {
  const { status, run, busy } = useClient();
  const simulation = mode === "simulate";
  const [changed, setChanged] = useState(false);
  function dismiss() {
    if (!busy && (!changed || confirm("Discard unsaved message changes?")))
      close();
  }
  const title = {
    new: "New message",
    reply: "Reply",
    edit: "Edit draft",
    simulate: "Simulate incoming mail",
  }[mode];
  return (
    <Modal title={title} onClose={dismiss}>
      <form
        className="stack"
        onChange={() => setChanged(true)}
        onSubmit={async (e) => {
          e.preventDefault();
          const data = Object.fromEntries(new FormData(e.currentTarget));
          const input =
            mode === "edit"
              ? { id: message?.id, body: data.body }
              : mode === "reply"
                ? { thread: message?.thread, to: data.to, body: data.body }
                : data;
          const result = await run<{ thread: string }>(
            simulation ? "capture_inbound" : "save_draft",
            input,
            simulation ? "Captured locally" : "Draft saved",
          );
          if (result) {
            open(result.thread);
            close();
          }
        }}
      >
        <p>
          {simulation
            ? "Add a fictional message to this mailbox. This may trigger an enabled agent."
            : "From " + status.email}
        </p>
        <label>
          {simulation ? "From" : "To"}
          <input
            type="email"
            required
            data-autofocus={!message || undefined}
            name={simulation ? "from" : "to"}
            readOnly={!!message}
            defaultValue={message && peer(message)}
          />
        </label>
        <label>
          Subject
          <input
            name="subject"
            required={!message}
            maxLength={500}
            readOnly={!!message}
            defaultValue={message?.subject}
          />
        </label>
        <label>
          Message
          <textarea
            name="body"
            required
            rows={9}
            maxLength={30000}
            data-autofocus={!!message || undefined}
            defaultValue={mode === "edit" ? message?.body : ""}
          />
        </label>
        <button className="primary" disabled={busy}>
          {simulation ? "Add to Inbox" : "Save draft"}
        </button>
      </form>
    </Modal>
  );
}

import { MessageActions, WorkList } from "./Workspace";
function Reader({
  thread,
  back,
  compose,
}: {
  thread: string;
  back: () => void;
  compose: (draft: Compose) => void;
}) {
  const { status, run, busy, notify } = useClient();
  const [offset, setOffset] = useState(0);
  const [contact, setContact] = useState(false);
  const messages = useRows<Message>("get_thread", { thread, offset });
  const first = messages?.[0];
  const address = first && peer(first);
  const contacts = useRows<Contact>(
    "search_contacts",
    { query: address },
    !!address,
  );
  const person = contacts?.find((c) => c.email === address);
  async function submit(m: Message) {
    if (status.live && !confirm("Send live to " + m.recipient + "?")) return;
    const result = await run<{ state: string }>("submit_draft", {
      id: m.id,
      live: status.live,
    });
    if (result) notify(result.state);
  }
  return (
    <section className="reader scroll">
      <button className="back" onClick={back}>
        <ArrowLeft />
        Back to Inbox
      </button>
      {!first ? (
        <Empty title={messages ? "No messages on this page" : "Loading…"} />
      ) : (
        <>
          <div className="line">
            <h2>{first.subject || "(No subject)"}</h2>
          </div>
          <div className="line tools">
            {first.state !== "Draft" && offset === 0 && (
              <button
                className="primary"
                onClick={() => compose({ mode: "reply", message: first })}
              >
                <Reply />
                Reply
              </button>
            )}
            <button disabled={!contacts} onClick={() => setContact(true)}>
              {person ? (
                <>
                  <User />
                  {person.name || "Edit contact"}
                </>
              ) : (
                <>
                  <UserRoundPlus />
                  Save contact
                </>
              )}
            </button>
            <ThreadTasks thread={thread} />
            {person?.blocked && <span className="warning">Blocked</span>}
          </div>
          {[...messages]
            .sort(
              (a, b) =>
                Number(a.state === "Draft") - Number(b.state === "Draft"),
            )
            .map((m) => (
              <article className="letter" key={m.id}>
                <div className="line">
                  {m.author === "runner" && m.state === "Draft" ? (
                    <span className="review-mark uppercase tracking-[.18em] text-xs text-graphite">
                      Suggested reply
                    </span>
                  ) : (
                    <b>
                      {m.sender === status.email
                        ? "You"
                        : person?.name || m.sender}
                    </b>
                  )}
                  <time>{date(m.at)}</time>
                </div>
                <div className="line">
                  <small>To {m.recipient}</small>
                  <small className="pill">{m.state}</small>
                </div>
                <div className="prose">{m.body}</div>
                <MessageActions message={m}/>
                {m.state === "Unknown" && (
                  <p className="warning">
                    Delivery is uncertain. Check Sent before trying again.
                  </p>
                )}
                {m.state === "Draft" && (
                  <div className="line">
                    <button
                      className="primary"
                      disabled={busy || status.paused || person?.blocked}
                      onClick={() => submit(m)}
                    >
                      <Send />
                      {status.live ? "Send live" : "Capture locally"}
                    </button>
                    <button
                      onClick={() => compose({ mode: "edit", message: m })}
                    >
                      <PenLine />
                      Edit
                    </button>
                    <button
                      disabled={busy}
                      onClick={async () => {
                        if (
                          confirm("Discard this draft?") &&
                          (await run("discard_draft", { id: m.id })) &&
                          messages.length === 1
                        )
                          back();
                      }}
                    >
                      <Trash2 />
                      Discard
                    </button>
                  </div>
                )}
              </article>
            ))}
          {contact && (
            <ContactForm
              contact={person}
              address={address}
              close={() => setContact(false)}
            />
          )}
        </>
      )}
      <Pager
        offset={offset}
        count={messages?.length}
        setOffset={setOffset}
        size={10}
      />
    </section>
  );
}

export function Inbox() {
  const { route, status, go, run, busy } = useClient();
  const [query, setQuery] = useState(route.query || "");
  const [filter, setFilter] = useState("all");
  const [offset, setOffset] = useState(0);
  const [selected, select] = useState(route.thread);
  const [draft, compose] = useState<Compose | undefined>(
    route.compose ? { mode: "new" } : undefined,
  );
  const [searching, setSearching] = useState(!!route.query);
  const [filtering, setFiltering] = useState(false);
  const rows = useRows<Preview>("search_threads", { query, filter, offset });
  function reset() {
    setOffset(0);
    select(undefined);
  }
  const current = selected || rows?.[0]?.thread;
  const capture = status.reader === "none" && !status.live;
  return (
    <div className={"inbox " + (selected ? "reading" : "")}>
      <div className="list">
        <div className="list-top stack">
          <div className="flex items-center gap-2">
            <h1 className="mr-auto">Inbox</h1>
            <button
              className="icon-button"
              aria-label="Search threads"
              title="Search threads"
              aria-expanded={searching}
              onClick={() => {
                if (searching) {
                  setQuery("");
                  reset();
                }
                setSearching(!searching);
              }}
            >
              <Search />
            </button>
            <button
              className="icon-button"
              aria-label="Show mailbox filters"
              title="Filters and synchronization"
              aria-expanded={filtering}
              onClick={() => setFiltering(!filtering)}
            >
              <SlidersHorizontal />
            </button>
            <button
              className="primary mobile-compose"
              onClick={() => compose({ mode: "new" })}
            >
              <PenLine />
              Compose
            </button>
          </div>
          {searching && (
            <FieldSearch
              label="Search threads"
              value={query}
              change={(q) => {
                setQuery(q);
                reset();
              }}
            />
          )}
          <div className="tabs flex items-center gap-5">
            {["all", "review"].map((k) => (
              <button
                key={k}
                className="quiet"
                aria-pressed={k === filter}
                onClick={() => {
                  setFilter(k);
                  reset();
                }}
              >
                {k === "all" ? "All" : "Needs review"}
                {k === "review" && status.reviewCount > 0 && (
                  <span>{status.reviewCount}</span>
                )}
              </button>
            ))}
            {filter !== "all" && filter !== "review" && <small>{filter}</small>}
          </div>
          {filtering && (
            <div className="line">
              {capture ? (
                <button
                  className="quiet"
                  onClick={() => compose({ mode: "simulate" })}
                >
                  Simulate mail
                </button>
              ) : (
                status.reader !== "none" && (
                  <button
                    disabled={busy}
                    className="quiet"
                    onClick={() => run("sync_mail")}
                  >
                    <RefreshCw />
                    Sync mail
                  </button>
                )
              )}
              <select
                aria-label="Filter threads"
                value={filter}
                onChange={(e) => {
                  setFilter(e.target.value);
                  reset();
                }}
              >
                <option value="all">All threads</option>
                <option value="inbox">Received</option>
                <option value="drafts">Drafts</option>
                <option value="sent">Sent</option>
                <option value="review">Needs review</option>
              </select>
              {status.historyIncomplete && (
                <small>
                  {status.reader === "none"
                    ? "Local history"
                    : "Partial history"}
                </small>
              )}
            </div>
          )}
        </div>
        <div className="scroll">
          {!rows?.length && (
            <Empty
              title={
                !rows
                  ? "Loading…"
                  : query || filter !== "all" || offset
                    ? "No matching threads"
                    : "No conversations yet"
              }
            />
          )}
          {rows?.map((row) => (
            <button
              className="thread"
              aria-current={row.thread === current ? "true" : undefined}
              key={row.thread}
              onClick={() => select(row.thread)}
            >
              <span className="line">
                <b className={row.pending ? "review-mark" : ""}>{peer(row)}</b>
                <time>
                  {new Date(row.at).toLocaleDateString(undefined, {
                    month: "short",
                    day: "numeric",
                  })}
                </time>
              </span>
              <span>{row.subject || "(No subject)"}</span>
              <small>{row.preview}</small>
              {!!row.pending && (
                <span className="pending">
                  {row.state === "Draft" && row.pending === 1
                    ? "Draft"
                    : row.pending + " pending"}
                </span>
              )}
            </button>
          ))}
          <Pager
            offset={offset}
            count={rows?.length}
            setOffset={(v) => {
              setOffset(v);
              select(undefined);
            }}
          />
        </div>
      </div>
      {current ? (
        <Reader
          key={current}
          thread={current}
          back={() => select(undefined)}
          compose={compose}
        />
      ) : (
        <section className="reader onboarding">
          <div>
            <div className="emblem">
              {status.reader === "none" ? (
                <Tray size={30} />
              ) : (
                <MailOpen size={30} />
              )}
            </div>
            {!rows ? (
              <p>Loading conversations…</p>
            ) : query || filter !== "all" || offset ? (
              <>
                <h2>No matching conversations</h2>
                <p>Try another search or clear your filters.</p>
                <button
                  onClick={() => {
                    setQuery("");
                    setFilter("all");
                    reset();
                  }}
                >
                  Clear filters
                </button>
              </>
            ) : status.reader === "none" ? (
              <>
                <h2>Bring your inbox to Dispatch</h2>
                <p>
                  {capture
                    ? "Connect an account in Settings or try a local conversation with simulated mail."
                    : "Connect a mail reader in Settings or compose a new message."}
                </p>
                {capture && (
                  <button onClick={() => compose({ mode: "simulate" })}>
                    Simulate message
                  </button>
                )}{" "}
                <button onClick={() => go({ page: "Settings" })}>
                  Open Settings
                </button>
              </>
            ) : (
              <>
                <h2>Select a conversation</h2>
                <p>{status.sync}</p>
              </>
            )}
          </div>
        </section>
      )}
      {draft && (
        <Composer
          {...draft}
          close={() => compose(undefined)}
          open={(thread) => {
            reset();
            setFilter("all");
            setQuery("");
            select(thread);
          }}
        />
      )}
    </div>
  );
}

export function Focused({ expand, initial, back }: { expand: (thread?: string) => void; initial?:string; back?:()=>void }) {
  const { status, report } = useClient();
  const rows = useRows<Preview>("search_threads", { filter: "review" });
  const [selected, select] = useState(
    initial || new URLSearchParams(location.search).get("thread") || undefined,
  );
  const [draft, compose] = useState<Compose>();
  const thread = selected || rows?.[0]?.thread;
  useEffect(() => { if(thread && !selected) select(thread); },[thread, selected]);
  const full = () => {
    // Let FRAME finish the request against the review URL before changing routes.
    void windowCommand("expand").then(() => expand(thread)).catch(report);
  };
  return (
    <main className="focused">
      <header className="flex items-center gap-3">
        <img width="26" src="/favicon.svg" alt="" />
        {back ? <button onClick={back}>← Overview</button> : <strong className="text-xl tracking-tight">Dispatch</strong>}
        <small className="ml-auto">
          {status.paused
            ? "Paused"
            : !status.live
              ? "Local capture"
              : status.autoSend && status.enabled && !status.agentPaused
                ? "Live · Automatic"
                : "Live · Manual"}
        </small>
        <button
          className="icon-button"
          title="Expand"
          aria-label="Expand"
          onClick={full}
        >
          <Maximize2 />
        </button>
        <button
          className="icon-button"
          aria-label="Close"
          onClick={() => void windowCommand("close").catch(report)}
        >
          <X />
        </button>
      </header>
      {thread ? (
        <div className="focus-body">
          <WorkList only={thread} open={()=>{}}/>
          <Reader key={thread} thread={thread} compose={compose} back={full} />
        </div>
      ) : (
        <Empty title={rows ? "Nothing needs review" : "Opening…"} />
      )}
      {draft && (
        <Composer {...draft} close={() => compose(undefined)} open={select} />
      )}
    </main>
  );
}
