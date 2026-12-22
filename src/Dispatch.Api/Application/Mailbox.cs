using System.Text.Json;
using Dispatch.Domain;
using Dispatch.Mail;
using Dispatch.Persistence;
using Microsoft.AspNetCore.DataProtection;
using static Dispatch.Domain.Rules;

namespace Dispatch.Application;

public sealed partial class Mailbox : IDisposable
{
    readonly string root;
    readonly IDataProtectionProvider protection;
    readonly FileStream lease;
    readonly SemaphoreSlim gate = new(1,1);
    DispatchStore db;
    string Pointer => Path.Combine(root,"active");
    public Mailbox(string root, IDataProtectionProvider protection)
    {
        this.root = root;
        this.protection = protection;
        lease = new(Path.Combine(root, "lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        db = File.Exists(Pointer) ? new(root, File.ReadAllText(Pointer)) : Create("local@example.invalid");
    }
    DispatchStore Create(string email)
    {
        var fresh = new DispatchStore(root, Id(), email);
        File.WriteAllText(Pointer + ".new", fresh.MailboxId);
        File.Move(Pointer + ".new", Pointer, true);
        return fresh;
    }
    public void Dispose() { db.Dispose(); lease.Dispose(); gate.Dispose(); }

    public async Task<object> Execute(JsonElement request, string? bearer, CancellationToken ct)
    {
        var op = Required(request,"operation",80);
        var input = request.TryGetProperty("input", out var args) ? args : JsonSerializer.SerializeToElement(new {});
        if (input.ValueKind != JsonValueKind.Object) throw new DomainError("Invalid input.");
        await gate.WaitAsync(ct);
        try
        {
            if (bearer != null) throw new DomainError("Invalid connection.",401);
            if (op != "get_status" && Text(request,"mailboxId") != db.MailboxId)
                throw new DomainError("The active mailbox changed. Reload before continuing.",409);
            if (op == "create_mailbox")
            {
                var old = db;
                db = Create(Email(Required(input,"email")));
                old.Dispose();
                return Status();
            }
            return op switch
            {
                "get_status" => Status(),
                "capture_inbound" => CaptureInbound(input),
                "search_threads" => Search(input),
                "get_thread" => Thread(input),
                "search_contacts" => db.Rows("SELECT * FROM contacts ORDER BY email LIMIT 25 OFFSET $0", Offset(input)),
                _ => throw new DomainError("Unsupported operation.",404)
            };
        }
        finally { gate.Release(); }
    }
    object Status() => new { mailboxId = db.MailboxId, email = db.Address, live = false, enabled = false,
        paused = false, ai = "off", reader = "none", sender = "none", historyIncomplete = true };
    object CaptureInbound(JsonElement input)
    {
        var key = Header(Text(input,"external",160,Id()));
        var letter = new Letter("capture/" + key, key + "@example.invalid", Email(Required(input,"from")), db.Address,
            Header(Required(input,"subject")), Required(input,"body",30000), Now, Historical: Flag(input,"historical"));
        string? thread = null;
        db.Atomic(() => thread = Import(letter));
        return new { thread, inserted = thread != null };
    }
    string? Import(Letter letter)
    {
        if (db.Scalar("SELECT 1 FROM messages WHERE external=$0",letter.External) != null) return null;
        var outbound = letter.Outbound || letter.From.Equals(db.Address,StringComparison.OrdinalIgnoreCase);
        var peer = outbound ? letter.To : letter.From;
        var thread = db.Scalar("""
            SELECT thread FROM messages WHERE ((native=$0 AND native<>'') OR (mid=$1 AND mid<>''))
            AND (sender=$2 OR recipient=$2) LIMIT 1
            """, letter.NativeThread, letter.InReplyTo, peer) as string ?? Id();
        db.Run("""
            INSERT INTO messages VALUES($0,$1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11,$12,NULL,$13)
            """, Id(),thread,letter.External,letter.MessageId,letter.NativeThread,letter.From,letter.To,letter.Subject,
            letter.Body,letter.At,outbound ? "sent":"inbox",letter.Safe && !outbound,outbound ? "Sent":"Received",Now);
        db.Log("mail","import",letter.Historical ? "History" : "New message",thread);
        return thread;
    }
    object Search(JsonElement input)
    {
        var query = Text(input,"query",200);
        var filter = Text(input,"filter",32,"all");
        return db.Rows("""
            WITH matches AS (SELECT thread,max(at) AS latest FROM messages
              WHERE ($0='all' OR direction=$0)
              AND instr(lower(sender||' '||recipient||' '||subject||' '||body),lower($1))>0 GROUP BY thread)
            SELECT m.thread,m.sender,m.recipient,m.subject,substr(m.body,1,150) AS preview,m.at,m.direction,m.state
            FROM messages m JOIN matches t ON t.thread=m.thread
            WHERE m.rowid=(SELECT rowid FROM messages WHERE thread=t.thread ORDER BY at DESC,rowid DESC LIMIT 1)
            ORDER BY m.at DESC,m.rowid DESC LIMIT 25 OFFSET $2
            """,filter,query,Offset(input));
    }
    object Thread(JsonElement input) => db.Rows("""
        SELECT id,thread,sender,recipient,subject,body,at,direction,state FROM messages
        WHERE thread=$0 ORDER BY at DESC,rowid DESC LIMIT 10 OFFSET $1
        """,Required(input,"thread"),Offset(input));
}
