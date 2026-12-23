using System.Text.Json;
using static Dispatch.Domain.Rules;

namespace Dispatch.Application;

public sealed partial class Mailbox
{
    object Contacts(JsonElement input)
    {
        var query = Text(input, "query", 200).ToLowerInvariant();
        return db.Use(c => c.Contacts.Where(x => (x.Name + " " + x.Email + " " + x.Tags + " " + x.Notes).ToLower().Contains(query))
            .OrderBy(x => x.Name).ThenBy(x => x.Email).Skip(Offset(input)).Take(25)
            .Select(x => new { x.Email, x.Name, x.Notes, x.Tags, blocked = c.Blocked.Any(b => b.Email == x.Email) }).ToArray())
            .Select(x => new { x.Email, x.Name, x.Notes, tags = JsonSerializer.Deserialize<string[]>(x.Tags), x.blocked }).ToArray();
    }
    object SaveContact(JsonElement input)
    {
        var email = Email(Required(input, "email"));
        db.Atomic(() =>
        {
            db.Use(c => c.Contacts.Where(x => x.Email == email).ExecuteDelete());
            db.Insert(new Contact(email, Text(input, "name", 120), JsonSerializer.Serialize(Strings(input, "tags")), Text(input, "notes", 4000)));
            db.Log(actor, "contact", "Saved address book entry");
        });
        return new { email, blocked = Blocked(email) };
    }
    bool Blocked(string email) => db.Use(c => c.Blocked.Any(b => b.Email == email));
    void SetBlock(string email, bool blocked)
    {
        if (blocked) { if (!Blocked(email)) db.Insert(new BlockedAddress(email)); }
        else db.Use(c => c.Blocked.Where(x => x.Email == email).ExecuteDelete());
        db.Log(actor, "restriction", blocked ? "Recipient blocked" : "Owner removed restriction");
    }
    object Block(JsonElement input)
    {
        SetBlock(Email(Required(input, "email")), Flag(input, "blocked", true));
        return new { updated = true };
    }
    object Activity(JsonElement input)
    {
        var query = Text(input, "query", 200).ToLowerInvariant();
        return db.Use(c => c.Activity.Where(x => (x.Actor + " " + x.Action + " " + x.Detail).ToLower().Contains(query))
            .OrderByDescending(x => x.Id).Skip(Offset(input)).Take(25).ToArray());
    }
}
