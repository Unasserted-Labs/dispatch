using Dispatch.Domain;
using System.Text.Json;
using static Dispatch.Domain.Rules;

namespace Dispatch.Application;

public sealed partial class Mailbox
{
    object Contacts(JsonElement input) => db.Rows("""
        SELECT email, name, tags, notes, EXISTS(SELECT 1 FROM blocked b WHERE b.email=c.email) AS blocked
        FROM contacts c WHERE instr(lower(name||' '||email||' '||tags||' '||notes),lower($0))>0
        ORDER BY name,email LIMIT 25 OFFSET $1
        """, Text(input, "query", 200), Offset(input)).Select(row => new
    {
        email = row["email"],
        name = row["name"],
        notes = row["notes"],
        tags = JsonSerializer.Deserialize<string[]>((string)row["tags"]!),
        blocked = (long)row["blocked"]! != 0
    }).ToArray();

    object SaveContact(JsonElement input)
    {
        var email = Email(Required(input, "email"));
        db.Atomic(() =>
        {
            db.Run("INSERT OR REPLACE INTO contacts VALUES($0,$1,$2,$3)", email, Text(input, "name", 120),
                JsonSerializer.Serialize(Strings(input, "tags")), Text(input, "notes", 4000));
            db.Log(actor, "contact", "Saved address book entry");
        });
        return new { email, blocked = Blocked(email) };
    }

    bool Blocked(string email) => db.Scalar("SELECT 1 FROM blocked WHERE email=$0", email) != null;
    void SetBlock(string email, bool blocked)
    {
        if (blocked) db.Run("INSERT OR IGNORE INTO blocked VALUES($0)", email);
        else db.Run("DELETE FROM blocked WHERE email=$0", email);
        db.Log(actor, "restriction", blocked ? "Recipient blocked" : "Owner removed restriction");
    }
    object Block(JsonElement input)
    {
        SetBlock(Email(Required(input, "email")), Flag(input, "blocked", true));
        return new { updated = true };
    }

    object Activity(JsonElement input) => db.Rows("""
        SELECT * FROM activity WHERE instr(lower(actor||' '||action||' '||detail),lower($0))>0
        ORDER BY id DESC LIMIT 25 OFFSET $1
        """, Text(input, "query", 200), Offset(input));
}
