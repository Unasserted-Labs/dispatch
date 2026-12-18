# Mail in Dispatch V2

Use one dedicated studio account with a single sender. The provider holds original messages. Dispatch keeps a local copy of conversation text, attachments' media types, identifiers, timestamps, classifications, drafts and delivery state. It does not synchronize webmail drafts, removals or read flags. It does not host a public SMTP server.

## First connection

1. Start with both switches off. This is the default. A released capture writes one local .eml per delivery in the V2 data directory. No message is submitted.
2. In **Settings → AI & mailbox**, enter your sender email, display name, mailbox login, password and the two server names and ports. Expand **TLS, Sent folder and sync options** if needed. This version supports username and password over verified TLS. Use a revocable app password if the provider requires one. OAuth-only accounts need a future adapter.
3. Use **Test connection** to check the entered settings before saving. The owner-only POST /api/mail/test checks IMAP credentials and folder access plus SMTP authentication. It neither submits a test message nor imports history. It does not prove that an individual recipient can receive mail.
4. Check **Sync Inbox and Sent**, select the destination workspace, click **Save provider & mailbox** and wait for the Inbox and Sent sync to succeed. Keep SMTP submission disabled for initial testing. Use a dedicated test workspace and addresses under your control. Check that a new incoming reply appears and an answer sent through webmail cancels a scheduled follow-up.
5. Separately enable live sending when ready. Review sender identity, provider rules, applicable outreach eligibility, approved campaign footer and recipient evidence. Changing the sender or transport invalidates old approval. Check the actual received message at a controlled address for SPF, DKIM and DMARC alignment. Never use an imported or captured simulation as an SMTP recipient list.

### Saving and changing credentials

Owner saves take effect without a restart. Dispatch stores the mailbox profile and optional API key locally using ASP.NET Data Protection. Protect the whole data directory, including its key ring. Leave the password blank to retain it. Re-enter it when changing servers, ports, TLS or login. Use **Forget password and disable mail** and save to clear it.

The variables below supply startup defaults. Editing and saving mailbox fields overrides the whole mailbox profile on this installation. The OpenAI key has a separate override. Clearing a credential in the UI masks the corresponding host value. The UI does not modify system environment variables. Host-only changes require restarting the process.

### Optional host configuration

| Environment variable | Default | Purpose |
|---|---|---|
| Mail__ReceiveEnabled | false | Poll the selected workspace's mailbox |
| Mail__LiveSendingEnabled | false | Submit approved deliveries through SMTP. Requires receive enabled |
| Mail__From | capture@dispatch.local | Real mailbox address for live use. Also used as Reply-To |
| Mail__DisplayName | empty | Sender display name |
| Mail__Username | empty | Login for both protocols |
| Mail__Password | empty | Protected host credential |
| Mail__SmtpHost / Mail__SmtpPort | empty / 465 | SMTP submission |
| Mail__ImapHost / Mail__ImapPort | empty / 993 | IMAP retrieval |
| Mail__ImplicitTls | false | Force implicit TLS on custom ports. Otherwise ports 465 and 993 use implicit TLS and other ports require STARTTLS |
| Mail__SentFolder | Sent | Full IMAP folder path. Use the provider's actual localized or nested path |
| Mail__AppendSent | false | Enable only if the provider does not already save outgoing messages in Sent |
| Mail__HistoryCount | 0 | Number of most recent messages to import per folder when first binding, capped at 200 |
| Mail__ReplayLimit | 200 | Maximum folder size for automatic reconciliation after UIDVALIDITY changes, configurable up to 10,000 |
| Mail__PollSeconds | 60 | Base polling delay, clamped to 2–300 seconds with jitter and error backoff |

## Reliability and limitations

- An active Dispatch process is required. On startup live sends wait for both folders. Missing credentials, an unavailable folder, failed synchronization or a backlog block further live submissions. Pause before changing workspace or mailbox configuration. An in-flight submission cannot be recalled.
- First sync records a per-folder boundary. Historical import does not generate reply jobs. A change of IMAP UIDVALIDITY initiates a bounded historical replay. For a larger folder, review the account and adjust the replay limit before restarting. If the folder exceeds the maximum, use webmail to reconcile and archive older copies before resuming. Review imported or quarantined messages individually. For an unmatched Sent message, add the external recipient to Contacts and retry routing. Unresolved mail blocks first-touch batches. If you import a contact after an opt-out reaches quarantine, that address starts suppressed.
- Each cursor advance commits with all corresponding occurrences, message routing and hold decisions. Message-ID and participants reconcile copies. Conflicts and unrecognized senders require owner inspection. Webmail answers invalidate queued drafts for the recipient. There can be a gap of one polling interval before external mail is observed.
- The monitor retrieves MIME messages up to 1 MiB. Larger messages are held for webmail review. It extracts at most 30,000 characters of plain text, converting HTML into text without rendering remote content. Review original messages for exact formatting, attachments and body truncation. It cannot guarantee identification of every phrase, bounce, quoted footer, spoofed sender or opt-out. Pending responses always warrant review.
- Submitted means the SMTP server accepted the message. The provider can still bounce it. A failed Sent append never resubmits SMTP. For Unknown delivery check the provider using the Message-ID derived from the delivery ID and sender domain before deciding on any replacement. Automatic retries after ambiguous submission are unsafe.
- Use the isolated TLS loopback integration test in tests/mail-loopback.py for repeatable checks without studio credentials. Real provider behavior, rate limits and permitted use remain account-specific.
