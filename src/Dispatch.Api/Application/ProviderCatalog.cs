using Dispatch.Agents;
using Dispatch.Domain;
using Dispatch.Mail;

namespace Dispatch.Application;

public sealed record Provider(string Id, string Label, string Kind, string Setup, bool Remote);
public sealed record MailConnection(string Email, MailServer? Server);
public sealed record ModelConnection(HttpClient Http, string Model, string? Credential)
{
    public override string ToString() => "Model connection (redacted)";
}

// Compiled-in registrations. Factories receive just their own connection, never the store or a tool executor.
public sealed class ProviderCatalog
{
    readonly Dictionary<(string, string), Provider> entries = [];
    internal readonly Dictionary<string, Func<MailConnection, IMailReader>> Readers = [];
    internal readonly Dictionary<string, Func<MailConnection, IMailSender>> Senders = [];
    internal readonly Dictionary<string, Func<ModelConnection, IAIProvider>> Models = [];
    public IEnumerable<Provider> Available => entries.Values;
    public Provider Get(string kind, string id) => entries.TryGetValue((kind, id), out var value) ? value :
        throw new DomainError($"Unsupported {kind} provider.", 409);

    public void Reader(string id, string label, string setup, Func<MailConnection, IMailReader> create)
    {
        entries.Add(("reader", id), new(id, label, "reader", setup, setup != "local"));
        Readers.Add(id, create);
    }
    public void Sender(string id, string label, string setup, Func<MailConnection, IMailSender> create)
    {
        entries.Add(("sender", id), new(id, label, "sender", setup, setup != "local"));
        Senders.Add(id, create);
    }
    public void AI(string id, string label, string setup, Func<ModelConnection, IAIProvider> create)
    {
        entries.Add(("ai", id), new(id, label, "ai", setup, setup != "local"));
        Models.Add(id, create);
    }

    internal void RegisterBuiltins(Func<GmailSession> gmail)
    {
        Reader("imap", "IMAP", "server", c => new ImapReader(c.Server!, c.Email));
        Sender("smtp", "SMTP", "server", c => new SmtpSender(c.Server!, c.Email));
        Reader("gmail", "Gmail", "gmail", _ => gmail());
        Sender("gmail", "Gmail", "gmail", _ => gmail());
        AI("scripted", "Scripted AI", "local", _ => new Scripted());
        AI("openai", "OpenAI API", "key", c => new OpenAIProvider(c.Http, c.Model, c.Credential!, false));
        AI("chatgpt", "ChatGPT plan", "chatgpt", c => new OpenAIProvider(c.Http, c.Model, c.Credential!, true));
    }
}
