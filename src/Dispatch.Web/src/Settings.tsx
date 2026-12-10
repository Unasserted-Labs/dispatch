import { useEffect, useState } from "react";
import {
  ArrowUpRight,
  Laptop,
  Moon,
  Plus,
  ShieldCheck,
  Sun,
} from "lucide-react";
import { applyTheme, Badge, Button, Field, readTheme } from "@unasserted/ui";
import type { ThemeMode } from "@unasserted/ui";
import { api } from "./api";
import { useApp } from "./context";
import type { OpenDialog, Settings } from "./types";
import { formatDate } from "./types";

export function SettingsView({ open }: { open: OpenDialog }) {
  const { workspace, settings, workspaces, mutate, run, refresh, busy } =
    useApp();
  const [name, setName] = useState(workspace.name);
  const [instructions, setInstructions] = useState(workspace.instructions);
  const [provider, setProvider] = useState(settings.app.aiProvider);
  const [model, setModel] = useState(settings.app.model);
  const [mailboxWorkspace, setMailboxWorkspace] = useState(
    settings.app.mailboxWorkspace,
  );
  const [models, setModels] = useState<{ id: string; name: string }[]>([]);
  const [modelError, setModelError] = useState("");
  const [loadingModels, setLoadingModels] = useState(false);
  const [theme, setTheme] = useState<ThemeMode>(readTheme);
  const [section, setSection] = useState("Workspace");
  useEffect(() => {
    const media = window.matchMedia("(prefers-color-scheme: dark)");
    const update = () => applyTheme(theme);
    media.addEventListener("change", update);
    return () => media.removeEventListener("change", update);
  }, [theme]);
  async function loadModels() {
    setLoadingModels(true);
    setModelError("");
    try {
      setModels(await api<{ id: string; name: string }[]>("/api/models"));
    } catch (e) {
      setModelError(
        e instanceof Error ? e.message : "Model catalog unavailable.",
      );
    } finally {
      setLoadingModels(false);
    }
  }
  useEffect(() => {
    if (settings.chatGpt.connected && settings.chatGpt.planEnabled)
      void loadModels();
    else setModels([]);
  }, [
    settings.chatGpt.connected,
    settings.chatGpt.planEnabled,
    settings.chatGpt.email,
  ]);
  async function saveSettings() {
    await run(async () => {
      await api("/api/settings", "PUT", {
        aiProvider: provider,
        model: provider === "Demo" ? "" : model,
        mailboxWorkspace,
      });
      await refresh();
      return true;
    }, "Provider and mailbox settings saved.");
  }
  async function connect(switchAccount: boolean) {
    const result = await run(() =>
      api<{ url: string }>("/auth/start", "POST", { switchAccount }),
    );
    if (result) window.location.assign(result.url);
  }
  const nav = [
    "Workspace",
    "AI & mailbox",
    "Agent connections",
    "Appearance",
    "Activity",
  ];
  return (
    <div className="settings-layout">
      <nav className="settings-nav" aria-label="Settings categories">
        {nav.map((item) => (
          <button
            className={item === section ? "active" : ""}
            key={item}
            onClick={() => setSection(item)}
          >
            {item}
          </button>
        ))}
      </nav>
      <div className="settings-content">
        {section === "Workspace" && (
          <section>
            <h2>Workspace</h2>
            <p className="muted">Set the context for your correspondence.</p>
            <form
              onSubmit={(e) => {
                e.preventDefault();
                void mutate(
                  "save_workspace",
                  { name, instructions },
                  "Workspace updated.",
                );
              }}
            >
              <div className="form-fields flush">
                <Field label="Workspace name">
                  <input
                    required
                    maxLength={120}
                    value={name}
                    onChange={(e) => setName(e.target.value)}
                  />
                </Field>
                <Field
                  label="Correspondence instructions"
                  hint="Your tone, recurring facts, and commitments. These are included when preparing replies in this workspace."
                >
                  <textarea
                    rows={7}
                    maxLength={6000}
                    value={instructions}
                    onChange={(e) => setInstructions(e.target.value)}
                  />
                </Field>
                <div>
                  <Button variant="primary" type="submit" disabled={busy}>
                    Save workspace
                  </Button>
                </div>
              </div>
            </form>
          </section>
        )}
        {section === "AI & mailbox" && (
          <>
            <section>
              <h2>AI & mailbox</h2>
              <p className="muted">
                Choose how incoming messages become drafts for your review.
              </p>
              <div className="account-card">
                <div>
                  <span className="eyebrow">CHATGPT ACCOUNT</span>
                  <h3>
                    {settings.chatGpt.connected
                      ? settings.chatGpt.email || "Connected account"
                      : "Connect your ChatGPT account"}
                  </h3>
                  <p>
                    {settings.chatGpt.connected
                      ? settings.chatGpt.planEnabled
                        ? "Eligible plan usage is enabled."
                        : "Signed in. Plan inference permission is not enabled."
                      : "Sign in and grant eligible plan usage for local reply drafting."}
                  </p>
                  <div className="tag-list">
                    <Badge
                      tone={settings.chatGpt.connected ? "good" : "neutral"}
                    >
                      {settings.chatGpt.connected
                        ? "Signed in"
                        : "Not connected"}
                    </Badge>
                    {settings.chatGpt.connected && (
                      <Badge
                        tone={settings.chatGpt.planEnabled ? "good" : "warning"}
                      >
                        {settings.chatGpt.planEnabled
                          ? "Plan enabled"
                          : "Plan permission required"}
                      </Badge>
                    )}
                  </div>
                </div>
                <div className="account-actions">
                  <Button disabled={busy} onClick={() => void connect(false)}>
                    Continue with ChatGPT
                  </Button>
                  {settings.chatGpt.connected && (
                    <>
                      <Button
                        variant="ghost"
                        className="small"
                        disabled={busy}
                        onClick={() => void connect(true)}
                      >
                        Switch account
                      </Button>
                      <Button
                        variant="ghost"
                        className="small"
                        disabled={busy}
                        onClick={() =>
                          void run(async () => {
                            const result = await api<{ detail: string }>(
                              "/auth/disconnect",
                              "POST",
                              {},
                            );
                            await refresh();
                            return result;
                          }).then((result) => {
                            if (result) setModelError(result.detail);
                          })
                        }
                      >
                        Disconnect
                      </Button>
                    </>
                  )}
                  <a
                    href="https://chatgpt.com/settings/usage"
                    target="_blank"
                    rel="noreferrer"
                    className="small-text"
                  >
                    Manage usage <ArrowUpRight size={12} />
                  </a>
                </div>
              </div>
              <form
                onSubmit={(e) => {
                  e.preventDefault();
                  void saveSettings();
                }}
              >
                <div className="form-fields flush">
                  <Field label="Reply provider">
                    <select
                      value={provider}
                      onChange={(e) => {
                        const next = e.target
                          .value as Settings["app"]["aiProvider"];
                        setProvider(next);
                        setModel(
                          next === settings.app.aiProvider
                            ? settings.app.model
                            : "",
                        );
                      }}
                    >
                      <option value="Demo">
                        Demo — local placeholder, no model calls
                      </option>
                      <option value="ChatGPT">
                        ChatGPT — eligible plan usage
                      </option>
                      <option value="OpenAI">
                        OpenAI API — separate API billing
                      </option>
                    </select>
                  </Field>
                  {provider === "ChatGPT" && (
                    <>
                      <Field
                        label="Model"
                        hint="Model availability follows the connected account."
                      >
                        <select
                          required
                          value={model}
                          onChange={(e) => setModel(e.target.value)}
                          disabled={
                            loadingModels || !settings.chatGpt.planEnabled
                          }
                        >
                          <option value="">
                            {loadingModels
                              ? "Loading models…"
                              : "Choose an available model"}
                          </option>
                          {model && !models.some((m) => m.id === model) && (
                            <option value={model} disabled>
                              {model} — reload availability
                            </option>
                          )}
                          {models.map((m) => (
                            <option key={m.id} value={m.id}>
                              {m.name}
                            </option>
                          ))}
                        </select>
                      </Field>
                      <div>
                        <Button
                          disabled={
                            loadingModels || !settings.chatGpt.planEnabled
                          }
                          onClick={() => void loadModels()}
                        >
                          {loadingModels ? "Loading…" : "Refresh models"}
                        </Button>
                      </div>
                      {!settings.chatGpt.planEnabled && (
                        <div className="inline-note">
                          Continue with ChatGPT to grant eligible plan usage,
                          then choose a model. An identity-only sign-in cannot
                          prepare AI replies.
                        </div>
                      )}
                    </>
                  )}
                  {provider === "OpenAI" && (
                    <>
                      <Field
                        label="Model"
                        hint="Use a Responses API model supported by your API account."
                      >
                        <input
                          required
                          maxLength={160}
                          value={model}
                          onChange={(e) => setModel(e.target.value)}
                          placeholder="Model ID"
                        />
                      </Field>
                      <div className="inline-note">
                        {settings.apiKeyConfigured ? (
                          "An OpenAI API key is configured."
                        ) : (
                          <>
                            Set <code>OPENAI_API_KEY</code> or the{" "}
                            <code>OpenAI:ApiKey</code> user secret on the server
                            first.
                          </>
                        )}{" "}
                        API usage is billed separately from your ChatGPT plan.
                      </div>
                    </>
                  )}
                  {provider === "Demo" && (
                    <div className="inline-note">
                      Demo mode prepares a clearly marked placeholder so you can
                      try the complete review workflow locally.
                    </div>
                  )}
                  {modelError && (
                    <p className="inline-note" role="status">
                      {modelError}
                    </p>
                  )}
                  {settings.aiPaused && (
                    <div className="inline-note">
                      <strong>Reply drafting is paused.</strong>
                      <p>{settings.aiPaused}</p>Update the provider settings or
                      retry the affected conversation after resolving the issue.
                    </div>
                  )}
                  <div className="section-divider" />
                  <h3>Mailbox</h3>
                  <div className="mail-status">
                    <Badge
                      tone={
                        settings.mail.mode.startsWith("Capture")
                          ? "neutral"
                          : "warning"
                      }
                    >
                      {settings.mail.mode}
                    </Badge>
                    <p>
                      From <strong>{settings.mail.from}</strong>
                    </p>
                    <p>{settings.mailStatus}</p>
                  </div>
                  <Field label="Route incoming mail to">
                    <select
                      value={mailboxWorkspace}
                      onChange={(e) => setMailboxWorkspace(e.target.value)}
                    >
                      <option value="">Do not monitor a workspace</option>
                      {workspaces.map((w) => (
                        <option key={w.id} value={w.id}>
                          {w.name}
                        </option>
                      ))}
                    </select>
                  </Field>
                  <div className="inline-note">
                    {settings.mail.receiveEnabled
                      ? "IMAP monitoring is enabled at launch."
                      : "IMAP monitoring is currently off."}{" "}
                    Mailbox credentials and live SMTP delivery are configured
                    when starting DISPATCH.{" "}
                    <a
                      href="https://github.com/Unasserted-Labs/dispatch/blob/feature/dispatch-v0/README.md"
                      target="_blank"
                      rel="noreferrer"
                    >
                      Open the setup guide
                    </a>
                    .
                  </div>
                  <div>
                    <Button
                      type="submit"
                      variant="primary"
                      disabled={
                        busy ||
                        (provider === "ChatGPT" &&
                          (!settings.chatGpt.planEnabled ||
                            !models.some((m) => m.id === model))) ||
                        (provider === "OpenAI" &&
                          (!model.trim() || !settings.apiKeyConfigured))
                      }
                    >
                      Save provider & mailbox
                    </Button>
                  </div>
                </div>
              </form>
            </section>
          </>
        )}
        {section === "Agent connections" && (
          <section>
            <div className="section-title">
              <div>
                <h2>Agent connections</h2>
                <p className="muted">
                  Give your agent a scoped way to prepare work.
                </p>
              </div>
              <Button variant="primary" onClick={() => open({ kind: "grant" })}>
                <Plus />
                New connection
              </Button>
            </div>
            <div className="inline-note">
              <ShieldCheck size={17} /> Connections are limited to one
              workspace. Agents can read or prepare; you approve and release
              messages.
            </div>
            <div className="connection-list">
              {settings.grants.length ? (
                settings.grants.map((g) => (
                  <article key={g.id}>
                    <div>
                      <strong>{g.name}</strong>
                      <small>
                        {workspaces.find((w) => w.id === g.workspaceId)?.name ||
                          "Workspace"}{" "}
                        · {g.canWrite ? "Read & prepare" : "Read only"}
                      </small>
                    </div>
                    <Badge>{g.revoked ? "Revoked" : "Active"}</Badge>
                    {!g.revoked && (
                      <Button
                        className="small"
                        disabled={busy}
                        onClick={() =>
                          void run(async () => {
                            await api(
                              `/api/connections/${encodeURIComponent(g.id)}`,
                              "DELETE",
                            );
                            await refresh();
                            return true;
                          }, "Agent connection revoked.")
                        }
                      >
                        Revoke
                      </Button>
                    )}
                  </article>
                ))
              ) : (
                <p className="inline-empty">No agents connected yet.</p>
              )}
            </div>
            <p className="muted small-text">
              New connections are created for <strong>{workspace.name}</strong>.
              Switch workspaces to connect an agent elsewhere.
            </p>
          </section>
        )}
        {section === "Appearance" && (
          <section>
            <h2>Appearance</h2>
            <p className="muted">
              A familiar workspace across Unasserted tools.
            </p>
            <div className="theme-options">
              {(
                [
                  { value: "light", label: "Light", icon: Sun },
                  { value: "dark", label: "Dark", icon: Moon },
                  { value: "system", label: "System", icon: Laptop },
                ] as const
              ).map((item) => (
                <button
                  key={item.value}
                  className={theme === item.value ? "active" : ""}
                  aria-pressed={theme === item.value}
                  onClick={() => {
                    setTheme(item.value);
                    applyTheme(item.value);
                  }}
                >
                  <item.icon size={23} />
                  <strong>{item.label}</strong>
                </button>
              ))}
            </div>
          </section>
        )}
        {section === "Activity" && (
          <section>
            <h2>Workspace activity</h2>
            <p className="muted">
              The latest recorded actions in {workspace.name}.
            </p>
            <div className="activity-list">
              {workspace.audit
                .slice(-50)
                .reverse()
                .map((entry, i) => (
                  <div key={`${entry.at}:${i}`}>
                    <span>
                      <strong>{entry.action.replaceAll("_", " ")}</strong>
                      <small>{entry.actor}</small>
                    </span>
                    <time>{formatDate(entry.at)}</time>
                  </div>
                ))}
              {!workspace.audit.length && (
                <p className="inline-empty">
                  Activity appears as you use this workspace.
                </p>
              )}
            </div>
          </section>
        )}
      </div>
    </div>
  );
}
