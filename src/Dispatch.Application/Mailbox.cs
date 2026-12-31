using System.Text.Json;
using Dispatch.Domain;
using Dispatch.Mail;
using Microsoft.AspNetCore.DataProtection;
using static Dispatch.Domain.Rules;

namespace Dispatch.Application;

public sealed partial class Mailbox : IDisposable
{
    readonly string address;
    readonly IDataProtectionProvider protection;
    string actor = "owner";
    readonly FileStream? lease;
    readonly SemaphoreSlim selection = new(1,1);
    readonly System.Collections.Concurrent.ConcurrentDictionary<string,Mailbox> accounts = new();
    volatile Mailbox? selected;
    readonly System.Threading.Channels.Channel<Mailbox> registrations =
        System.Threading.Channels.Channel.CreateUnbounded<Mailbox>();
    internal IAsyncEnumerable<Mailbox> Registrations(CancellationToken ct) => registrations.Reader.ReadAllAsync(ct);

    Mailbox(Mailbox owner, DispatchStore store)
    {
        address = owner.address;
        parent = owner;
        protection = owner.protection;
        providers = owner.providers;
        db = store;
        ReviewReady += () => owner.ReviewReady?.Invoke();
        InitializeAccount();
    }
    readonly SemaphoreSlim gate = new(1, 1);
    DispatchStore db;
    public Mailbox(string root, IDataProtectionProvider protection, string address, Action<ProviderCatalog>? register = null, DatabaseSettings? database = null)
    {
        this.address = address;
        providers.RegisterBuiltins();
        register?.Invoke(providers);
        this.protection = protection;
        lease = new(Path.Combine(root, "lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        try
        {
            db = new DispatchStore(database ?? DatabaseSettings.Local(root));
            InitializeAccount();
            accounts[db.MailboxId] = selected = this;
            foreach (var id in db.Use(c => c.Accounts.Select(a => a.MailboxId).ToArray()))
                if (id != db.MailboxId) accounts[id] = new Mailbox(this, db.OpenAccount(id, activate: false));
            foreach (var account in accounts.Values) registrations.Writer.TryWrite(account);
        }
        catch
        {
            // A failed constructor never reaches the service container's disposal path.
            Dispose();
            throw;
        }
    }
    void InitializeAccount()
    {
        if (!db.CreatedAccount) db.Atomic(() =>
        {
            RetireGoogleConnection();
            Expire();
        });
        // The first worker tick follows construction and should not repeat retention scans.
        nextCleanup = Now + 3600000;
    }

    public void Dispose()
    {
        foreach (var box in accounts.Values)
            if (box != this) box.Dispose();
        db?.Dispose();
        http.Dispose();
        lease?.Dispose();
        gate.Dispose();
        selection.Dispose();
    }

    public async Task<object> Execute(JsonElement request, string? bearer, CancellationToken ct, HttpResponse? response = null)
    {
        var op = Required(request, "operation", 80);
        var input = request.TryGetProperty("input", out var args) ? args : JsonSerializer.SerializeToElement(new { });
        if (input.ValueKind != JsonValueKind.Object) throw new DomainError("Invalid input.");
        await selection.WaitAsync(ct);
        try
        {
            var active = selected!;
            if (bearer == null && op is ("create_mailbox" or "select_mailbox"))
            {
                if (Text(request,"mailboxId") != active.db.MailboxId) throw new DomainError("Reload the active mailbox.",409);
                if (op=="create_mailbox")
                {
                    var store = db.OpenAccount(Id(),Email(Required(input,"email")));
                    var added = accounts[store.MailboxId] = new Mailbox(this,store);
                    SelectAccount(added);
                    registrations.Writer.TryWrite(added);
                }
                else
                {
                    if (!accounts.TryGetValue(Required(input,"mailboxId"),out var target)) throw new DomainError("Mailbox not found.",404);
                    // Selection serializes requests, but the destination worker may
                    // still own a transaction on its account's store.
                    await target.gate.WaitAsync(ct);
                    try
                    {
                        target.db.Activate();
                        SelectAccount(target);
                    }
                    finally { target.gate.Release(); }
                }
                if (active != selected)
                {
                    await active.gate.WaitAsync(ct);
                    try { active.db.Use(c => c.Jobs.Where(j=>j.Status=="Running").ExecuteUpdate(u=>u.SetProperty(j=>j.Status,"Cancelled").SetProperty(j=>j.Result,"Mailbox changed during inference").SetProperty(j=>j.Instruction,""))); }
                    finally { active.gate.Release(); }
                }
                active = selected!;
                op = "get_status";
            }
            return await active.ExecuteHere(request,op,input,bearer,ct,response);
        }
        finally { selection.Release(); }
    }

    async Task<object> ExecuteHere(JsonElement request,string op,JsonElement input,string? bearer,CancellationToken ct,HttpResponse? response)
    {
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
            return op switch
            {
                "get_status" or "setup_status" => Status(),
                "schedule_draft" or "reschedule_email" or "cancel_scheduled" => Plan(op,input),
                "list_documents" => Documents.Select(x=>new{x.Name}).ToArray(),
                "get_document" => Documents.SingleOrDefault(x=>x.Name==Required(input,"name",160)) ?? throw new DomainError("Document missing.",404),
                "save_document" or "remove_document" => Knowledge(op,input),
                "list_permissions" => new[]{new {policy=Permissions,targets=Targets,version=Config.Version}},
                "set_permissions" => Policy(input),
                "list_attention" => Pending,
                "create_todo" or "complete_todo" or "approve_action" => await ReviewWork(op,input,ct),
                "list_folders" => Folders,
                "refresh_folders" or "create_folder" or "browse_folder" or "organize" => await ManageFolders(op,input,ct),
                "list_scheduled" => Plans.Where(x=>caller==null || x.Owner==actor).ToArray(),
                "request_setup" => RequestSetup(Required(input, "kind")),
                "dismiss_setup" => RequestSetup(""),
                "list_capabilities" => Capabilities(),
                "create_grant" => CreateGrant(input),
                "list_grants" => Grants(input),
                "revoke_grant" => Revoke(input),
                "get_agent_config" => Config,
                "update_instructions" or "set_schedule" or "pause_agent" or "resume_agent" => ChangeConfig(op, input),
                "get_providers" => ProviderStatus(),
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
                "configure_mail" => await ConnectMail(input, ct),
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
        finally
        {
            caller = null;
            actor = "owner";
            if (op is "save_draft" or "discard_draft" or "submit_draft" or "schedule_draft" or "cancel_scheduled"
                or "create_todo" or "complete_todo" or "approve_action" or "resolve_task" or "sync_mail")
                RefreshTray();
            gate.Release();
            if (op is "create_mailbox" or "select_mailbox" or "capture_inbound" or "assign_task" or "sync_mail" or
                "configure_mail" or "configure_agent" or "set_pause" or "resume_agent" or "pause_agent" or "set_schedule" or "cancel_task" or "schedule_draft" or "reschedule_email" or "cancel_scheduled")
                Wake();
        }
    }
    static long StartOfToday => new DateTimeOffset(DateTime.Today).ToUnixTimeMilliseconds();
    object Status()
    {
        var summary = ReadSummary();
        RefreshTray(summary);
        var config = Config;
        return new
        {
            mailboxId = db.MailboxId,
            email = db.Address,
            unread = db.Get<int?>("unread",null),
            sentToday = db.Use(c=>c.Messages.Count(x=>x.Direction=="sent" && x.State!="Unknown" && x.State!="Failed" && x.State!="Submitting" && x.At>=StartOfToday)),
            pending = summary.Pending,
            live = Live,
            enabled = config.Enabled,
            agentPaused = config.Paused,
            autoSend = config.AutoSend,
            reviewCount = summary.ReviewCount,
            paused = Paused,
            ai = config.Ai,
            reader = Reader,
            sender = Sender,
            setupRequest = db.Get("setupRequest", ""),
            historyIncomplete = true,
            days = Days,
            sync = summary.Sync,
            lastSync = summary.LastSync,
            mailboxes = caller == null ? db.Use(c => c.Accounts.OrderBy(a => a.Email).Select(a => new { a.MailboxId, a.Email }).ToArray()) : []
        };
    }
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
        if (db.Use(c => c.Messages.Any(m => m.External == letter.External))) return null;
        var outbound = letter.Outbound || letter.From.Equals(db.Address, StringComparison.OrdinalIgnoreCase);
        var peer = outbound ? letter.To : letter.From;
        var direction = outbound ? "sent" : "inbox";
        if (letter.MessageId.Length > 0 && db.Use(c => c.Messages.FirstOrDefault(m => m.Mid == letter.MessageId &&
            m.Sender == letter.From && m.Recipient == letter.To && (m.Direction == direction || (direction=="inbox" && m.Direction=="filed")))) is { } match)
        {
            if (letter.Outbound && match.State == "Unknown")
            {
                db.Use(c => c.Messages.Where(m => m.Id == match.Id).ExecuteUpdate(u => u.SetProperty(m => m.State, "Accepted")));
                db.Use(c => c.Jobs.Where(j => j.Draft == match.Id && j.Status == "Unknown").ExecuteUpdate(u => u.SetProperty(j => j.Status, "Accepted").SetProperty(j => j.Result, "Confirmed in Sent")));
                db.Log("mail", "reconciliation", "Confirmed in Sent", match.Thread);
            }
            return null;
        }
        var thread = db.Use(c => c.Messages.Where(m => ((letter.NativeThread != null && letter.NativeThread != "" && m.Native == letter.NativeThread) ||
            (letter.InReplyTo != null && letter.InReplyTo != "" && m.Mid == letter.InReplyTo)) && (m.Sender == peer || m.Recipient == peer))
            .OrderByDescending(m => m.At).Select(m => m.Thread).FirstOrDefault()) ?? Id();
        var messageId = Id();
        db.Insert(new MailItem(messageId, thread, letter.External, letter.MessageId, letter.NativeThread, letter.From, letter.To,
            letter.Subject, letter.Body, letter.At, direction, letter.Safe && !outbound, outbound ? "Sent" : "Received", null, Now, "mail", null));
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
        var offset = Offset(input);
        return db.Use(c =>
        {
            var matches = c.Messages.Where(m => filter == "all" || m.Direction == filter ||
                ((filter == "attention" || filter == "review") && ((filter == "review" && m.State == "Draft") || (m.State == "Unknown" || m.State == "Failed" ||
                    c.Jobs.Any(j => j.Thread == m.Thread && j.Status == "Decision")))));
            if (query.Length > 0) matches = matches.Where(m => (m.Sender + " " + m.Recipient + " " + m.Subject + " " + m.Body).ToLower().Contains(query.ToLower()));
            return c.Messages.Where(m => matches.Any(x => x.Thread == m.Thread) &&
                !c.Messages.Any(x => x.Thread == m.Thread && (x.At > m.At || (x.At == m.At && EF.Property<long>(x, "Sequence") > EF.Property<long>(m, "Sequence")))))
                .OrderByDescending(m => m.At).ThenByDescending(m => EF.Property<long>(m, "Sequence")).Skip(offset).Take(25)
                .Select(m => new
                {
                    m.Thread,
                    m.Sender,
                    m.Recipient,
                    m.Subject,
                    preview = m.Body.Substring(0, 150),
                    m.At,
                    m.Direction,
                    m.State,
                    pending = c.Messages.Count(x => x.Thread == m.Thread && (x.State == "Draft" || x.State == "Unknown" || x.State == "Failed")) +
                    c.Jobs.Count(j => j.Thread == m.Thread && (j.Status == "Queued" || j.Status == "Running" || j.Status == "Decision"))
                }).ToArray();
        });
    }
    object Thread(JsonElement input)
    {
        var thread = Required(input, "thread");
        return db.Use(c => c.Messages.Where(m => m.Thread == thread).OrderByDescending(m => m.At).ThenByDescending(m => EF.Property<long>(m, "Sequence"))
            .Skip(Offset(input)).Take(10).Select(m => new { m.Id, m.Thread, m.Sender, m.Recipient, m.Subject, m.Body, m.At, m.Direction, m.State, m.Author }).ToArray());
    }
}
