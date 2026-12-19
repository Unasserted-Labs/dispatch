import { MailboxFields, type MailForm } from "./MailboxFields";
import { DeliveryPolicy } from "./Release";
import { useEffect, useState } from "react";
import {
  ArrowUpRight,
  CheckCircle2,
  KeyRound,
  Link2,
  Settings2,
  History,
  Palette,
  Laptop,
  Moon,
  Sun,
} from "lucide-react";
import { Badge, Button, Field } from "@unasserted/ui";
import { applyTheme, readTheme } from "./theme";
import type { ThemeMode } from "./theme";
import { api } from "./api";
import { AgentConnections } from "./AgentConnections";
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
  const [mail, setMail] = useState<MailForm>({
    ...settings.mailbox,
    password: "",
    clearPassword: false,
  });
  const [revision, setRevision] = useState(settings.revision);
  const [apiKey, setApiKey] = useState("");
  const [clearApiKey, setClearApiKey] = useState(false);
  const [testingMail, setTestingMail] = useState(false);
  const [testResult, setTestResult] = useState("");
  const [theme, setTheme] = useState<ThemeMode>(readTheme);
  const [section, setSection] = useState("Workspace");
  useEffect(() => {
    const media = window.matchMedia("(prefers-color-scheme: dark)");
    const update = () => applyTheme(theme);
    media.addEventListener("change", update);
    return () => media.removeEventListener("change", update);
  }, [theme]);
  async function testMail() {
    setTestingMail(true);
    setTestResult("");
    try {
      const result = await api<{ detail: string }>(
        "/api/mail/test",
        "POST",
        mail,
      );
      setTestResult(result.detail);
    } catch (error) {
      setTestResult(
        error instanceof Error
          ? error.message
          : "Could not verify the mailbox.",
      );
    } finally {
      setTestingMail(false);
    }
  }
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
      const changed =
        JSON.stringify(mail) !==
        JSON.stringify({
          ...settings.mailbox,
          password: "",
          clearPassword: false,
        });
      const confirmLive =
        mail.liveSending &&
        (changed || mailboxWorkspace !== settings.app.mailboxWorkspace);
      if (
        confirmLive &&
        !window.confirm(
          "Enable live SMTP from " +
            mail.from +
            "? Approved messages can be sent to real recipients.",
        )
      )
        return;
      const saved = await api<{ revision: string }>("/api/settings", "PUT", {
        revision,
        confirmLive,
        ...(changed ? { mail } : {}),
        apiKey: provider === "OpenAI" ? apiKey : "",
        clearApiKey,
        aiProvider: provider,
        model: provider === "Demo" ? "" : model,
        mailboxWorkspace,
      });
      setRevision(saved.revision);
      setApiKey("");
      setClearApiKey(false);
      setMail({ ...mail, password: "", clearPassword: false });
      setTestResult("");
      await refresh();
      return true;
    }, "Provider and mailbox settings saved.");
  }
  async function connect(switchAccount: boolean) {
    const result = await run(() =>
      api<{ url: string }>("/auth/start", "POST", { switchAccount }),
    );
    if (result) {
      const destination = new URL(result.url);
      if (
        destination.protocol !== "https:" ||
        destination.hostname !== "auth.openai.com"
      ) {
        setModelError("The sign-in URL is not an official OpenAI endpoint.");
        return;
      }
      window.location.assign(destination.href);
    }
  }
  const nav = [
    "Workspace",
    "AI & mailbox",
    "Agent connections",
    "Appearance",
    "Activity",
  ];
  return (
    <div className="global-settings-layout">
      <nav className="global-settings-nav" aria-label="Settings categories">
        {nav.map((item) => (
          <button
            className={item === section ? "active" : ""}
            key={item}
            onClick={() => setSection(item)}
          >
            {item === "Workspace" ? (
              <Settings2 size={17} />
            ) : item === "AI & mailbox" ? (
              <KeyRound size={17} />
            ) : item === "Agent connections" ? (
              <Link2 size={17} />
            ) : item === "Appearance" ? (
              <Palette size={17} />
            ) : (
              <History size={17} />
            )}
            {item}
          </button>
        ))}
      </nav>
      <div className="global-settings-content">
        {section === "Workspace" && (
          <section>
            <h2>Workspace</h2>
            {workspace.suggestedName && (
              <section className="inline-note">
                <h3>Suggested by {workspace.suggestedBy}</h3>
                <strong>{workspace.suggestedName}</strong>
                <p className="preserve-lines">
                  {workspace.suggestedInstructions}
                </p>
                <Button
                  onClick={() => {
                    setName(workspace.suggestedName!);
                    setInstructions(workspace.suggestedInstructions || "");
                  }}
                >
                  Load suggestion for review
                </Button>
                <p>
                  Saving the workspace applies the fields below and clears the
                  suggestion.
                </p>
              </section>
            )}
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
              <p>Choose how incoming messages become drafts for your review.</p>
              <div className="note-card">
                <p>
                  Import contacts, prepare campaigns, write messages, and review
                  work immediately. Configure a mailbox when you are ready for
                  delivery or incoming mail.
                </p>
              </div>
              <div className="auth-card dispatch-account-card">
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
                <div className="dispatch-account-actions">
                  <Button disabled={busy} onClick={() => void connect(false)}>
                    Sign in with ChatGPT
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
                        setClearApiKey(false);
                        setApiKey("");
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
                          Sign in with ChatGPT to grant eligible plan usage,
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
                      <Field
                        label="OpenAI API key"
                        hint="API usage is billed separately from your ChatGPT plan."
                      >
                        <input
                          type="password"
                          autoComplete="new-password"
                          value={apiKey}
                          placeholder={
                            settings.apiKeyConfigured
                              ? "Leave blank to keep key"
                              : "Enter API key"
                          }
                          onChange={(e) => {
                            setApiKey(e.target.value);
                            setClearApiKey(false);
                          }}
                        />
                      </Field>
                    </>
                  )}
                  {settings.apiKeyConfigured && provider !== "OpenAI" && (
                    <label className="checkbox-field">
                      <input
                        type="checkbox"
                        checked={clearApiKey}
                        onChange={(e) => setClearApiKey(e.target.checked)}
                      />{" "}
                      Forget OpenAI API key on this device
                    </label>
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
                  <MailboxFields
                    mail={mail}
                    configured={settings.passwordConfigured}
                    local={settings.localMail}
                    change={(next) => {
                      setMail(next);
                      setTestResult("");
                    }}
                  />
                  <div>
                    <Button
                      type="button"
                      disabled={busy || testingMail}
                      onClick={() => void testMail()}
                    >
                      {testingMail ? "Testing connection…" : "Test connection"}
                    </Button>
                    <p role="status" className="field-hint">
                      {testResult ||
                        "Check SMTP sign-in and read access to Inbox and Sent without sending a message."}
                    </p>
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
                    Saved credentials are protected on this device. Test
                    connection checks the entered settings without saving or
                    sending.{" "}
                    <a
                      href="https://github.com/Unasserted-Labs/dispatch/blob/feature/dispatch-v2-creator-outreach/docs/mail.md"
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
                        testingMail ||
                        (provider === "ChatGPT" &&
                          (!settings.chatGpt.planEnabled ||
                            !models.some((m) => m.id === model))) ||
                        (provider === "OpenAI" &&
                          (!model.trim() ||
                            (!settings.apiKeyConfigured && !apiKey.trim())))
                      }
                    >
                      Save provider & mailbox
                    </Button>
                  </div>
                </div>
              </form>
              <DeliveryPolicy
                key={workspace.id + ":" + workspace.mailPolicies[0]?.version}
              />
            </section>
          </>
        )}
        {section === "Agent connections" && <AgentConnections open={open} />}
        {section === "Appearance" && (
          <section>
            <h2>Appearance</h2>
            <p className="muted">
              Your display preference applies to every workspace on this device.
            </p>
            <div
              className="theme-options"
              role="group"
              aria-label="Color theme"
            >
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
                  <small>
                    {item.value === "system"
                      ? "Follow your device"
                      : item.value === "light"
                        ? "White canvas, dark ink"
                        : "Dark canvas, soft white"}
                  </small>
                  {theme === item.value && <CheckCircle2 size={16} />}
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
