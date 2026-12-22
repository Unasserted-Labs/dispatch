using System.Text.Json;
using Dispatch.Domain;
using Dispatch.Mail;
using Dispatch.Persistence;
using Microsoft.AspNetCore.DataProtection;
using static Dispatch.Domain.Rules;

namespace Dispatch.Application;

public sealed partial class Mailbox : IDisposable
{
    readonly string root, address;
    readonly IDataProtectionProvider protection;
    string actor = "owner";
    string Index => Path.Combine(root, "mailboxes.json");
    record Entry(string MailboxId, string Email);
    Entry[] Accounts() => File.Exists(Index) ? JsonSerializer.Deserialize<Entry[]>(File.ReadAllText(Index))! : [];
    readonly FileStream lease;
    readonly SemaphoreSlim gate = new(1, 1);
    DispatchStore db;
    string Pointer => Path.Combine(root, "active");
    public Mailbox(string root, IDataProtectionProvider protection, string address, Action<ProviderCatalog>? register = null)
    {
        this.root = root;
        this.address = address;
        providers.RegisterBuiltins(() => Gmail);
        register?.Invoke(providers);
        this.protection = protection;
        lease = new(Path.Combine(root, "lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        db = File.Exists(Pointer) ? new(root, File.ReadAllText(Pointer)) : Create("local@example.invalid");
        Expire();
    }
    DispatchStore Create(string email)
    {
        var fresh = new DispatchStore(root, Id(), email);
        File.WriteAllText(Index + ".new", JsonSerializer.Serialize(Accounts().Append(new Entry(fresh.MailboxId, fresh.Address))));
        File.Move(Index + ".new", Index, true);
        Select(fresh);
        return fresh;
    }
    void Select(DispatchStore fresh)
    {
        File.WriteAllText(Pointer + ".new", fresh.MailboxId);
        File.Move(Pointer + ".new", Pointer, true);
    }
    public void Dispose() { db.Dispose(); http.Dispose(); lease.Dispose(); gate.Dispose(); }

    public async Task<object> Execute(JsonElement request, string? bearer, CancellationToken ct, HttpResponse? response = null)
    {
        var op = Required(request, "operation", 80);
        var input = request.TryGetProperty("input", out var args) ? args : JsonSerializer.SerializeToElement(new { });
        if (input.ValueKind != JsonValueKind.Object) throw new DomainError("Invalid input.");
        await gate.WaitAsync(ct);
        try
        {
            caller = bearer == null ? null : Authenticate(bearer);
            actor = caller?.Id ?? "owner";
            if (!Can(op)) throw new DomainError("This connection lacks permission for that operation.", 403);
            if (caller != null && (request.TryGetProperty("mailboxId", out _) || input.TryGetProperty("mailboxId", out _)))
                throw new DomainError("Mailbox is fixed by this connection.", 403);
            if (caller == null && op != "get_status" && Text(request, "mailboxId") != db.MailboxId)
                throw new DomainError("The active mailbox changed. Reload before continuing.", 409);
            if (op is "create_mailbox" or "select_mailbox")
            {
                var old = db;
                if (op == "select_mailbox")
                {
                    var id = Required(input, "mailboxId");
                    if (id == db.MailboxId) return Status();
                    var selected = new DispatchStore(root, id);
                    Select(selected);
                    db = selected;
                }
                else db = Create(Email(Required(input, "email")));
                old.Dispose();
                chat = null; gmail = null;
                nextPoll = 0;
                Expire();
                return Status();
            }
            return op switch
            {
                "get_status" or "setup_status" => Status(),
                "request_setup" => RequestSetup(Required(input, "kind")),
                "dismiss_setup" => RequestSetup(""),
                "list_capabilities" => Capabilities(),
                "create_grant" => CreateGrant(input),
                "list_grants" => Grants(input),
                "revoke_grant" => Revoke(input),
                "get_agent_config" => Config,
                "update_instructions" or "set_schedule" or "pause_agent" or "resume_agent" => ChangeConfig(op, input),
                "get_providers" => ProviderStatus(),
                "gmail_start" => BeginGmail(response!, input),
                "gmail_disconnect" => ConfigureMail(JsonSerializer.SerializeToElement(new { reader = "none", sender = "none" })),
                "chatgpt_start" => Chat.Begin(response!, Flag(input, "switchAccount")),
                "chatgpt_disconnect" => await DisconnectChat(ct),
                "chatgpt_models" => await Chat.Models(ct),
                "test_ai" => await TestAI(ct),
                "configure_ai" => ConfigureAI(input),
                "configure_agent" => ConfigureAgent(input),
                "preview_agent" => await Preview(input, ct),
                "list_tasks" => Tasks(input),
                "get_task" => TaskDetails(Required(input, "id")),
                "assign_task" => Assign(input),
                "cancel_task" or "message_agent" or "resolve_task" => EditTask(op, input),
                "capture_inbound" => CaptureInbound(input),
                "search_threads" => Search(input),
                "get_thread" => Thread(input),
                "search_contacts" => Contacts(input),
                "save_contact" => SaveContact(input),
                "set_blocked" => Block(input),
                "get_activity" => Activity(input),
                "save_draft" => Draft(input),
                "discard_draft" => Discard(input),
                "submit_draft" => await Submit(Required(input, "id"), false, ct, caller != null ? Live : Flag(input, "live")),
                "configure_mail" => ConfigureMail(input),
                "set_delivery" => Delivery(input),
                "set_pause" => Pause(input),
                "set_retention" => Retention(input),
                "purge_cache" => Purge(),
                "test_mail" => await TestMail(ct),
                "sync_mail" => await Sync(ct),
                _ => throw new DomainError("Unsupported operation.", 404)
            };
        }
        catch (DomainError e) when (caller != null && e.Status == 403)
        {
            db.Log(actor, "denied", Scope(op) == null ? "Owner operation denied" : op);
            throw;
        }
        finally { caller = null; actor = "owner"; gate.Release(); }
    }
    object Status() => new
    {
        mailboxId = db.MailboxId,
        email = db.Address,
        live = Live,
        enabled = Config.Enabled,
        paused = Paused,
        ai = Config.Ai,
        reader = Reader,
        sender = Sender,
        setupRequest = db.Get("setupRequest", ""),
        historyIncomplete = true,
        days = Days,
        sync = db.Get("sync", "Not synced"),
        lastSync = db.Get("lastSync", 0L),
        mailboxes = caller == null ? Accounts() : []
    };
    object CaptureInbound(JsonElement input)
    {
        if (Live || Reader != "none") throw new DomainError("Simulate inbound mail only in a local capture mailbox.", 403);
        var key = Header(Text(input, "external", 160, Id()));
        var letter = new Letter("capture/" + key, key + "@example.invalid", Email(Required(input, "from")), db.Address,
            Header(Required(input, "subject")), Required(input, "body", 30000), Now, Historical: Flag(input, "historical"));
        string? thread = null;
        db.Atomic(() => thread = Import(letter));
        return new { thread, inserted = thread != null };
    }
    string? Import(Letter letter)
    {
        if (db.Scalar("SELECT 1 FROM messages WHERE external=$0", letter.External) != null) return null;
        var outbound = letter.Outbound || letter.From.Equals(db.Address, StringComparison.OrdinalIgnoreCase);
        var peer = outbound ? letter.To : letter.From;
        if (letter.MessageId.Length > 0 && db.Scalar("SELECT id FROM messages WHERE mid=$0 AND sender=$1 AND recipient=$2 AND direction=$3", letter.MessageId, letter.From, letter.To, outbound ? "sent" : "inbox") is string match)
        {
            if (letter.Outbound && db.Run("UPDATE messages SET state='Accepted' WHERE id=$0 AND state='Unknown'", match) > 0)
            {
                db.Run("UPDATE jobs SET status='Accepted',result='Confirmed in Sent' WHERE draft=$0 AND status='Unknown'", match);
                db.Log("mail", "reconciliation", "Confirmed in Sent", db.Scalar("SELECT thread FROM messages WHERE id=$0", match) as string);
            }
            return null;
        }
        var thread = db.Scalar("""
            SELECT thread FROM messages WHERE ((native=$0 AND native<>'') OR (mid=$1 AND mid<>''))
            AND (sender=$2 OR recipient=$2) LIMIT 1
            """, letter.NativeThread, letter.InReplyTo, peer) as string ?? Id();
        var messageId = Id();
        db.Run("""
            INSERT INTO messages VALUES($0,$1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11,$12,NULL,$13,'mail',NULL)
            """, messageId, thread, letter.External, letter.MessageId, letter.NativeThread, letter.From, letter.To, letter.Subject,
            letter.Body, letter.At, outbound ? "sent" : "inbox", letter.Safe && !outbound, outbound ? "Sent" : "Received", Now);
        if (letter.Bounce is { Length: > 0 } bounce) SetBlock(bounce, true);
        if (!outbound && System.Text.RegularExpressions.Regex.IsMatch(letter.Body, @"(?i)\b(unsubscribe|opt[ -]?out|stop (?:emailing|sending|contacting)|do not (?:email|contact)|remove me)\b|^\s*stop\s*$"))
            SetBlock(peer, true);
        if (!letter.Historical && !outbound && letter.Safe && !Blocked(peer)) Trigger(thread, messageId, letter.External);
        db.Log("mail", "import", letter.Historical ? "History" : "New message", thread);
        return thread;
    }
    object Search(JsonElement input)
    {
        var query = Text(input, "query", 200);
        var filter = Text(input, "filter", 32, "all");
        return db.Rows("""
            WITH matches AS (SELECT thread,max(at) AS latest FROM messages
              WHERE ($0='all' OR direction=$0 OR ($0='attention' AND (state IN ('Unknown','Failed') OR thread IN (SELECT thread FROM jobs WHERE status='Decision'))))
              AND instr(lower(sender||' '||recipient||' '||subject||' '||body),lower($1))>0 GROUP BY thread)
            SELECT m.thread,m.sender,m.recipient,m.subject,substr(m.body,1,150) AS preview,m.at,m.direction,m.state,
             (SELECT count(*) FROM messages WHERE thread=m.thread AND state IN ('Draft','Unknown','Failed','Decision'))  + (SELECT count(*) FROM jobs WHERE thread=m.thread AND status IN ('Queued','Running','Decision')) AS pending
            FROM messages m JOIN matches t ON t.thread=m.thread
            WHERE m.rowid=(SELECT rowid FROM messages WHERE thread=t.thread ORDER BY at DESC,rowid DESC LIMIT 1)
            ORDER BY m.at DESC,m.rowid DESC LIMIT 25 OFFSET $2
            """, filter, query, Offset(input));
    }
    object Thread(JsonElement input) => db.Rows("""
        SELECT id,thread,sender,recipient,subject,body,at,direction,state FROM messages
        WHERE thread=$0 ORDER BY at DESC,rowid DESC LIMIT 10 OFFSET $1
        """, Required(input, "thread"), Offset(input));
}
