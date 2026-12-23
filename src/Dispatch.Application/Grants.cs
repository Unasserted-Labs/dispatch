using Dispatch.Domain;
using System.Text.Json;
using static Dispatch.Domain.Rules;

namespace Dispatch.Application;

public sealed partial class Mailbox
{
    static readonly string[] Scopes = ["read", "draft", "contacts", "delegate", "configure", "send", "initiate"];
    sealed record Grant(string Id, string Name, string[] Scopes, bool Live, bool Revoked);
    Grant? caller;
    Grant? FindGrant(string id)
    {
        var row = db.Use(c => c.Grants.SingleOrDefault(g => g.Id == id));
        return row == null ? null : new(id, row.Name, JsonSerializer.Deserialize<string[]>(row.Scopes)!, row.Live, row.Revoked);
    }
    Grant Authenticate(string bearer)
    {
        if (bearer.Length == 71 && bearer.StartsWith("Bearer ", StringComparison.Ordinal) &&
            db.Use(c => c.Grants.Where(g => g.Hash == Hash(bearer.Substring(7)) && !g.Revoked).Select(g => g.Id).SingleOrDefault()) is string id &&
            FindGrant(id) is { } grant) return grant;
        throw new DomainError("Invalid, revoked or inactive mailbox connection.", 401);
    }
    static string? Scope(string op) => op switch
    {
        "get_status" or "list_capabilities" or "get_activity" or "search_threads" or "get_thread" or "search_contacts"
            or "get_task" or "list_tasks" or "setup_status" => "read",
        "save_contact" => "contacts",
        "save_draft" => "draft",
        "list_scheduled" => "read",
        "submit_draft" or "schedule_draft" or "reschedule_email" or "cancel_scheduled" => "send",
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
        canSync = Reader != "none",
        canDraft = Can("save_draft"),
        canSubmit = Can("submit_draft") && !Paused && (!Live || Sender != "none"),
        canConfigure = Can("update_instructions"),
        canDelegate = Can("assign_task") && Running,
        runner = Running ? "available" : "disconnected or paused",
        live = Live,
        sameThreadOnly = caller != null && !caller.Scopes.Contains("initiate")
    };
    object CreateGrant(JsonElement input)
    {
        var name = Required(input, "name", 100);
        var scopes = Strings(input, "scopes", Scopes.Length);
        if (scopes.Contains("send") && Live != Flag(input, "live")) throw new DomainError("Delivery mode changed. Review this grant.", 409);
        if (scopes.Contains("initiate") && !scopes.Contains("send")) throw new DomainError("Initiating conversations requires send.");
        if (!scopes.Contains("read") || scopes.Except(Scopes).Any() ||
            (scopes.Intersect(["send", "delegate"]).Any() && !scopes.Contains("draft")))
            throw new DomainError("Read is required. Sending and delegation also require draft access.");
        var id = Id();
        var token = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        db.Insert(new AccessGrant(id, name, Hash(token), JsonSerializer.Serialize(scopes), Live, false));
        db.Log(actor, "grant", "Created " + id + " · " + string.Join(", ", scopes));
        var command = Environment.ProcessPath!;
        if (OperatingSystem.IsWindows() && Path.GetFileName(command).Equals("DispatchDesktop.exe", StringComparison.OrdinalIgnoreCase))
            command = Path.Combine(Path.GetDirectoryName(command)!, "Dispatch.exe");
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
        if (db.Use(c => c.Grants.Where(g => g.Id == id).ExecuteUpdate(u => u.SetProperty(x => x.Revoked, true))) == 0) throw new DomainError("Grant not found.", 404);
        db.Log(actor, "revoke", "Revoked " + id);
        return new { revoked = true };
    }
    object Grants(JsonElement input) =>
        db.Use(c => c.Grants.OrderByDescending(x => EF.Property<long>(x, "Sequence")).Skip(Offset(input)).Take(25).Select(g => g.Id).ToArray()).Select(FindGrant).ToArray();
}
