using Dispatch.Agents;
using Dispatch.Domain;
using Dispatch.Mail;
using System.Text.Json;
using static Dispatch.Domain.Rules;

namespace Dispatch.Application;

public sealed partial class Mailbox
{
    readonly ProviderCatalog providers = new();
    readonly HttpClient http = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
    { Timeout = TimeSpan.FromSeconds(40), MaxResponseContentBufferSize = 4 * 1024 * 1024 };
    GmailSession? gmail;
    ChatGptSession? chat;
    GmailSession Gmail => gmail ??= new(db, protection, http, address);
    ChatGptSession Chat => chat ??= new(db, protection, http, address);

    object ProviderStatus() => new
    {
        providers = providers.Available.ToArray(),
        Config.Ai,
        Config.Model,
        gmail = new { Gmail.Connected, Gmail.CanSend },
        chatGpt = Chat.Status
    };
    object BeginGmail(HttpResponse response, JsonElement input)
    {
        if (db.Address == "local@example.invalid" || !Flag(input, "consent"))
            throw new DomainError("Choose a mailbox and confirm Gmail access first.", 403);
        return Gmail.Begin(response, Text(input, "clientId", 512), Text(input, "clientSecret", 2048), Flag(input, "send"));
    }
    public async Task CompleteOAuth(HttpRequest request, bool google, CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            if (google)
            {
                await Gmail.Complete(request, ct);
                db.Atomic(() =>
                {
                    ClearMailSettings();
                    ApplyMail("gmail", Gmail.CanSend ? "gmail" : "none");
                });
            }
            else
            {
                await Chat.Complete(request, ct);
                if (Config.Ai == "chatgpt") ConfigureAI(JsonSerializer.SerializeToElement(new { ai = "off" }));
                db.Log("owner", "sign-in", "ChatGPT identity connected. Select a model before use.");
            }
        }
        finally { gate.Release(); Wake(); }
    }
    async Task<object> DisconnectChat(CancellationToken ct)
    {
        if (Config.Ai == "chatgpt") ConfigureAI(JsonSerializer.SerializeToElement(new { ai = "off" }));
        return await Chat.Disconnect(ct);
    }

    object ConfigureAI(JsonElement input)
    {
        var ai = Required(input, "ai");
        string model = "";
        string? key = null;
        if (ai != "off")
        {
            var spec = providers.Get("ai", ai);
            if (spec.Remote)
            {
                if (!Flag(input, "consent")) throw new DomainError("Confirm sharing the selected context with this AI provider.", 403);
                model = Header(Required(input, "model", 160));
            }
            if (spec.Setup == "key") key = Required(input, "apiKey", 4096);
            if (spec.Setup == "chatgpt" && !Chat.PlanEnabled) throw new DomainError("Connect eligible ChatGPT plan access first.", 409);
        }
        db.Atomic(() =>
        {
            db.Use(c => c.Settings.Where(x => x.Key == "model-key").ExecuteDelete());
            if (key != null) Secret("model-key", key);
            SaveConfig("configure_ai", Config with { Ai = ai, Enabled = false, AutoSend = false, Model = model });
        });
        return Config;
    }
    async Task<IAIProvider> Model(CancellationToken ct)
    {
        var config = Config;
        var spec = providers.Get("ai", config.Ai);
        var token = spec.Setup switch
        {
            "key" => Load<string>("model-key"),
            "chatgpt" => await Chat.AccessToken(ct),
            _ => null
        };
        return providers.Models[spec.Id](new(http, config.Model, token));
    }
    async Task<object> TestAI(CancellationToken ct)
    {
        var model = await Model(ct);
        if (!Budget()) throw new DomainError("Hourly inference limit reached.", 429);
        await Propose(model, new("Draft a brief acknowledgement.", "", "Connection test", "Is this working?"), ct);
        db.Log(actor, "test_ai", "Connection responded");
        return new { ok = true };
    }
}
