# Connect a mailbox or add a provider

Start in **Settings → Add mailbox**. Enter the address of an account you control. The initial `local@example.invalid` inbox is reserved for local tests. Only the active account runs. Continue to providers. For an existing mailbox use **Connect mail** or **Edit connections**.

Keep **Local capture** on while setting up. A submission marked **Captured** stays on this device. Reading, signing in and testing a remote model can still contact providers. You can use a connected MCP client with the internal AI disconnected.

## Mail

### IMAP and SMTP

Choose **Custom IMAP / SMTP** and set either or both of the following options.

| Option | Server settings | What to check |
| --- | --- | --- |
| Read mail → IMAP | Host, implicit TLS port (usually 993), username, password or app password, Sent folder | Enter the exact folder name. Clear it for Inbox only. |
| Send mail → SMTP | Host, implicit TLS port (usually 465), username and password or app password | Confirm the server permits the mailbox address as sender. |

Use the provider's implicit TLS endpoint. STARTTLS-only and OAuth-only servers need another connection method. Dispatch checks the login. IMAP cannot reliably prove which address a login represents, and SMTP authentication alone cannot prove a server will accept a message.

Choose **Save connections**, **Test connection**, then **Sync now** if reading is enabled. The test authenticates without sending. Initial IMAP sync covers up to 50 recent messages per folder. Check Sent visibility before enabling unattended replies. A send-only connection can submit owner mail but cannot track incoming replies.

**Replacing mail connections** resets sync, revokes this mailbox's MCP grants, disables automation and restores local capture. Reconnect clients only after checking the account. Switching to an existing mailbox restores that mailbox's own settings.

### Gmail and Yahoo

Choose Gmail or Yahoo. Use [Google App Passwords](https://myaccount.google.com/apppasswords) with 2-Step Verification enabled or [Yahoo Account Security](https://login.yahoo.com/account/security) to create an app password for Dispatch. If your account disallows app passwords, these presets cannot connect. Never substitute your account password.

**Test and connect** checks both TLS logins before saving. No email is sent. Choose **Sync now** when ready. Use Custom for read-only or send-only access. Outlook.com requires Microsoft authorization and is currently unsupported.

Opening a former Gmail API mailbox retires its local credentials, disables automation and delivery, and revokes MCP grants. Reconnect in Settings. Cached messages remain subject to retention. IMAP uses different message IDs, so review recent imports before enabling automation. Revoke the previous grant in [Google Account connections](https://myaccount.google.com/connections).

## Optional AI

Choose **Settings → AI connection**. Connecting a model turns automation off until you enable it in **Agent**.

- **Connect scripted AI** runs deterministic local examples. Use it with capture to test the worker without credentials or inference fees.
- **Connect OpenAI API** takes a [project API key](https://developers.openai.com/api/docs/quickstart) and a model ID with [structured output](https://developers.openai.com/api/docs/guides/structured-outputs) support. Check project billing first. Disconnect AI to remove the saved API key and revoke it in the provider dashboard if needed.
- **Continue with ChatGPT** opens [Sign in with ChatGPT](https://developers.openai.com/siwc/token-sharing-open-source/sign-in) with a loopback callback at `/auth/callback`. Select the intended account and workspace. Identity alone cannot run inference. With eligible plan access, select **Choose ChatGPT model** and save a model from the account's catalog. Review [preview limitations](https://developers.openai.com/siwc/token-sharing-open-source/preview-limitations) and [usage](https://chatgpt.com/settings/usage). **Sign out of ChatGPT** clears saved tokens and attempts remote revocation. Check ChatGPT settings to confirm disconnection.

**Test AI connection** uses a sample prompt. Remote tests, previews and background tasks may incur charges or consume plan credits. Approve content sharing only if the provider may receive the message subject, latest body, instructions and task. MCP grants allow separate access by the named client. Review its own data handling. Dispatch never switches billing methods after a failure.

Each run allows one proposal. The app checks the hourly request limit and routes oversized or flagged messages to review. Use your provider’s billing controls for spending limits. Both OpenAI choices require a complete streamed response. Check Activity and account limits before resuming a paused agent.

## Storage and testing

Mailboxes share `DispatchMailboxV1/dispatch.sqlite` by default. PostgreSQL is optional. ASP.NET Core Data Protection protects saved credentials with mailbox-specific purposes. Windows uses DPAPI for key protection. On Linux, restrict access to the data directory and key files. Message bodies, local drafts, contacts and instructions are readable in the database. Protect backups accordingly. Keep credentials, OAuth files, launch links and MCP tokens out of instructions, screenshots and source control.

**Settings → Local history** controls retention from 1 to 365 days, with a default of 30. **Clear cached mail** removes cached messages and tasks and pauses delivery. Drafts and contacts remain. Disconnect the reader to stop further imports. Clearing this cache cannot delete copies previously shared with clients or providers.

### Controlled account checklist

Automated checks use local mail servers and simulated provider responses. Live app passwords, provider delivery, model eligibility and billable inference require separate validation.

1. Use a dedicated account with fictional Inbox and Sent messages. Leave automation off and confirm local capture.
2. Test and sync. Search both folders, save a reply and submit to capture. Restart and sync again. Check for duplicates and confirm the remote account received no submission.
3. Check read-only access first. Configure sending only if needed. Test revocation and verify that switching mailboxes exposes neither credentials nor grants from the first account.
4. Preview a single conversation with scripted AI. Use a remote model only with permission to share the content and consume funds or credits. Inspect Activity for redacted failures.
5. A live send is a separate manual test requiring explicit authorization and a controlled recipient. **Accepted** indicates provider acceptance. For **Unknown**, inspect provider records before considering another submission.

## Contribute an adapter

Adapters are compiled into Dispatch. Start with [the registration catalog](../src/Dispatch.Application/ProviderCatalog.cs) and [the contract fixtures](../tests/Dispatch.Contracts/Program.cs).

| Capability | Implementation contract | Registration |
| --- | --- | --- |
| Read | [IMailReader](../src/Dispatch.Infrastructure/Contracts.cs) identifies the account, polls bounded pages and fetches by stable external ID. Mark historical imports, incomplete pages and Sent visibility accurately. | `Reader` |
| Send | [IMailSender](../src/Dispatch.Infrastructure/Contracts.cs) validates identity and submits one immutable envelope. Report definite failure or an uncertain outcome accurately. Never replay an ambiguous submission. | `Sender` |
| Inference | [IAIProvider](../src/Dispatch.Agents/Contracts.cs) accepts bounded context and cancellation. Return a proposal or a redacted `ProviderFailure`. Set `SupportsActions` to false for text-only output. | `AI` |

1. Add an adapter under `src/Dispatch.Infrastructure` or `src/Dispatch.Agents`. Keep authorization, scheduling, recipient selection and execution in Dispatch.
2. In `RegisterBuiltins`, register only the supported roles. Supply a stable ID, label, setup type and factory. Use `server` for standard mail credentials, `key` for an API model or `local` for an offline adapter. Existing setup types populate the shared controls. A new OAuth flow needs its own owner-only consent and callback handling.
3. Document required permissions, data transfers and revocation. Add tests under `tests/Dispatch.Contracts` and call them from `Program.cs`. Exercise credentials, cancellation, unsupported roles, response limits and failure recovery. For mail, cover replay and uncertain submission. For AI, verify invalid actions cannot execute.
4. Run from the repository root with .NET 10.

```sh
dotnet run --project tests/Dispatch.Contracts -c Release
```

Use fictional fixtures and fake HTTP handlers.
