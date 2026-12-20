import { Field } from "@unasserted/ui";
import type { Settings } from "./types";

export type MailForm = Settings["mailbox"] & {
  password: string;
  clearPassword: boolean;
};

export function MailboxFields({
  mail,
  change,
  configured,
  local,
}: {
  mail: MailForm;
  change: (next: MailForm) => void;
  configured: boolean;
  local: boolean;
}) {
  function field(
    key: keyof MailForm,
    label: string,
    placeholder = "",
    min = 1,
    max = 65535,
  ) {
    const value = mail[key];
    const numeric = typeof value === "number";
    return (
      <Field label={label}>
        <input
          type={numeric ? "number" : key === "from" ? "email" : "text"}
          required={numeric || key === "from"}
          min={numeric ? min : undefined}
          max={numeric ? max : undefined}
          placeholder={placeholder}
          autoComplete="off"
          spellCheck={false}
          value={numeric && Number.isNaN(value) ? "" : String(value)}
          onChange={(e) =>
            change({
              ...mail,
              [key]: numeric ? e.target.valueAsNumber : e.target.value,
            })
          }
        />
      </Field>
    );
  }
  return (
    <>
      <p className="field-hint">
        {local
          ? "Using saved mailbox settings on this device."
          : "Using startup defaults."}{" "}
        Changes apply to this installation. Only one mailbox can be active.
      </p>
      <div className="field-grid">
        {field("from", "Sender email", "press@studio.com")}
        {field("displayName", "Sender name", "Your organization")}
        {field("username", "Mailbox username", "press@studio.com")}
        <Field label="Mailbox password">
          <input
            type="password"
            autoComplete="new-password"
            maxLength={4096}
            value={mail.password}
            placeholder={
              configured && !mail.clearPassword
                ? "Leave blank to keep password"
                : "Password or app password"
            }
            onChange={(e) =>
              change({
                ...mail,
                password: e.target.value,
                clearPassword: false,
              })
            }
          />
        </Field>
        {field("smtpHost", "SMTP host", "smtp.example.com")}
        {field("smtpPort", "SMTP port")}
        {field("imapHost", "IMAP host", "imap.example.com")}
        {field("imapPort", "IMAP port")}
      </div>
      {configured && (
        <label className="checkbox-field">
          <input
            type="checkbox"
            checked={mail.clearPassword}
            onChange={(e) =>
              change({
                ...mail,
                clearPassword: e.target.checked,
                password: "",
                ...(e.target.checked
                  ? { liveSending: false, receiveEnabled: false }
                  : {}),
              })
            }
          />{" "}
          Forget password and disable mail
        </label>
      )}
      <details>
        <summary style={{ cursor: "pointer" }}>
          TLS, Sent folder and sync options
        </summary>
        <div className="form-fields flush">
          <p className="field-hint">
            Ports 465 and 993 use implicit TLS. Other ports require STARTTLS
            unless overridden here.
          </p>
          <label className="checkbox-field">
            <input
              type="checkbox"
              checked={mail.implicitTls}
              onChange={(e) =>
                change({ ...mail, implicitTls: e.target.checked })
              }
            />{" "}
            Use implicit TLS on custom ports
          </label>
          <div className="field-grid">
            {field("sentFolder", "Sent folder")}
            {field("pollSeconds", "Poll interval (2–300 seconds)", "", 2, 300)}
            {field(
              "historyCount",
              "Initial emails per folder (0–200)",
              "",
              0,
              200,
            )}
            {field(
              "replayLimit",
              "Folder replay limit (1–10,000)",
              "",
              1,
              10000,
            )}
          </div>
          <label className="checkbox-field">
            <input
              type="checkbox"
              checked={mail.appendSent}
              onChange={(e) =>
                change({ ...mail, appendSent: e.target.checked })
              }
            />{" "}
            Save a Sent copy if the provider doesn't
          </label>
        </div>
      </details>
      <label className="checkbox-field">
        <input
          type="checkbox"
          checked={mail.receiveEnabled}
          onChange={(e) =>
            change({
              ...mail,
              receiveEnabled: e.target.checked,
              liveSending: e.target.checked && mail.liveSending,
            })
          }
        />{" "}
        Sync Inbox and Sent
      </label>
      <label className="checkbox-field">
        <input
          type="checkbox"
          disabled={!mail.receiveEnabled}
          checked={mail.liveSending}
          onChange={(e) => change({ ...mail, liveSending: e.target.checked })}
        />{" "}
        Enable live SMTP sending
      </label>
      <p className="field-hint">
        {mail.liveSending
          ? "Approved messages can go to real recipients after saving."
          : "Capture mode saves released messages locally. No external email will be sent."}
      </p>
    </>
  );
}
