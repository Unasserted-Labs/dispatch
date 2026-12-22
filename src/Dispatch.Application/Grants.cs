using Dispatch.Domain;
using System.Text.Json;
using static Dispatch.Domain.Rules;

namespace Dispatch.Application;

public sealed partial class Mailbox
{
    static readonly string[] Scopes = ["read", "draft", "contacts", "delegate", "configure", "send"];
    sealed record Grant(string Id, string Name, string[] Scopes, bool Live, bool Revoked);
    Grant? caller;
    Grant? FindGrant(string id)
    {
        var row = db.Rows("SELECT * FROM grants WHERE id=$0", id).SingleOrDefault();
        return row == null ? null : new(id, (string)row["name"]!,
            JsonSerializer.Deserialize<string[]>((string)row["scopes"]!)!,
            (long)row["live"]! == 1, (long)row["revoked"]! == 1);
    }
    Grant Authenticate(string bearer)
    {
        if (bearer.Length == 71 && bearer.StartsWith("Bearer ", StringComparison.Ordinal) &&
            db.Scalar("SELECT id FROM grants WHERE hash=$0 AND revoked=0", Hash(bearer[7..])) is string id &&
            FindGrant(id) is { } grant) return grant;
        throw new DomainError("Invalid, revoked or inactive mailbox connection.", 401);
    }
    static string? Scope(string op) => op switch
    {
        "get_status" or "list_capabilities" or "get_activity" or "search_threads" or "get_thread" or "search_contacts"
            or "get_task" or "list_tasks" or "setup_status" => "read",
        "save_contact" => "contacts",
        "save_draft" => "draft",
        "submit_draft" => "send",
        "assign_task" or "message_agent" or "cancel_task" => "delegate",
        "request_setup" or "get_agent_config" or "update_instructions" or "set_schedule" or "pause_agent" or "resume_agent" => "configure",
        _ => null
    };
    bool Can(string op)
    {
        if (caller == null) return true;
        if (Scope(op) is not string scope || !caller.Scopes.Contains(scope)) return false;
        if (scope == "send" || (scope == "configure" && op != "get_agent_config" && Config.AutoSend))
            return caller.Scopes.Contains("send") && (!Live || caller.Live);
        return true;
    }
    object RequestSetup(string kind)
    {
        if (kind is not ("mail" or "ai" or "")) throw new DomainError("Choose mail or ai.");
        if (db.Get("setupRequest", "") != kind)
        {
            db.Set("setupRequest", kind);
            db.Log(actor, "setup", kind == "" ? "Owner dismissed setup request" : "Owner setup requested for " + kind);
        }
        return Status();
    }
    object Capabilities() => new
    {
        db.MailboxId,
        scopes = caller?.Scopes ?? Scopes,
        canSync = Reader != "none" && (Reader != "gmail" || Gmail.Connected),
        canDraft = Can("save_draft"),
        canSubmit = Can("submit_draft") && !Paused && (!Live || (Sender != "none" && (Sender != "gmail" || Gmail.CanSend))),
        canConfigure = Can("update_instructions"),
        canDelegate = Can("assign_task") && Running,
        runner = Running ? "available" : "disconnected or paused",
        live = Live,
        sameThreadOnly = caller != null
    };
    object CreateGrant(JsonElement input)
    {
        var name = Required(input, "name", 100);
        var scopes = Strings(input, "scopes", Scopes.Length);
        if (scopes.Contains("send") && Live != Flag(input, "live")) throw new DomainError("Delivery mode changed. Review this grant.", 409);
        if (!scopes.Contains("read") || scopes.Except(Scopes).Any() ||
            (scopes.Intersect(["send", "delegate"]).Any() && !scopes.Contains("draft")))
            throw new DomainError("Read is required. Sending and delegation also require draft access.");
        var id = Id();
        var token = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        db.Run("INSERT INTO grants VALUES($0,$1,$2,$3,$4,0)", id, name, Hash(token), JsonSerializer.Serialize(scopes), Live);
        db.Log(actor, "grant", "Created " + id + " · " + string.Join(", ", scopes));
        var command = Environment.ProcessPath!;
        string[] args = Path.GetFileNameWithoutExtension(command).Equals("dotnet", StringComparison.OrdinalIgnoreCase)
            ? [Path.GetFullPath(Environment.GetCommandLineArgs()[0]), "--mcp"] : ["--mcp"];
        return new
        {
            id,
            token,
            configuration = new
            {
                mcpServers = new
                {
                    dispatch = new { command, args, env = new Dictionary<string, string> { ["DISPATCH_URL"] = address, ["DISPATCH_AGENT_TOKEN"] = token } }
                }
            }
        };
    }
    object Revoke(JsonElement input)
    {
        var id = Required(input, "id");
        if (db.Run("UPDATE grants SET revoked=1 WHERE id=$0", id) == 0) throw new DomainError("Grant not found.", 404);
        db.Log(actor, "revoke", "Revoked " + id);
        return new { revoked = true };
    }
    object Grants(JsonElement input) =>
        db.Rows("SELECT id FROM grants ORDER BY rowid DESC LIMIT 25 OFFSET $0", Offset(input)).Select(r => FindGrant((string)r["id"]!)).ToArray();
}
