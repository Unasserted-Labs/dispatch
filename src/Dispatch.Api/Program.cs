using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Dispatch.Agents;
using Dispatch.Application;
using Dispatch.Domain;
using Dispatch.Integrations;
using Dispatch.Mail;
using Dispatch.Persistence;
using Dispatch.Security;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.StaticFiles;

if (args.Contains("--mcp")) { await DispatchMcp.Run(args); return; }
var noBrowser = args.Contains("--no-browser");
var builder = WebApplication.CreateBuilder(args.Where(a => a != "--no-browser").ToArray());
noBrowser |= builder.Configuration.GetValue<bool>("Dispatch:NoBrowser");
builder.AddServiceDefaults();
builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning); // OAuth query strings and message bodies must not enter request logs.
var port = builder.Configuration.GetValue("Dispatch:Port", 5288);
if (port is < 1024 or > 65535) throw new InvalidOperationException("Choose a local port between 1024 and 65535.");
var address = $"http://127.0.0.1:{port}";
var uiOrigin = builder.Configuration["Dispatch:UiOrigin"] ?? address;
builder.WebHost.UseUrls(address).ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 1024 * 1024);
var dataDirectory = builder.Configuration["Dispatch:DataDirectory"] ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Unasserted", "DispatchV2");
var store = new DispatchStore(dataDirectory); builder.Services.AddSingleton(store);
var keyDirectory = Path.Combine(store.DataDirectory, "protection-keys"); Directory.CreateDirectory(keyDirectory);
if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(keyDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
builder.Services.AddDataProtection().SetApplicationName("Unasserted.Dispatch").PersistKeysToFileSystem(new DirectoryInfo(keyDirectory));
builder.Services.AddHttpClient("openai", client => client.Timeout = TimeSpan.FromMinutes(2)).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.WithOrigins(uiOrigin).AllowAnyHeader().AllowAnyMethod().AllowCredentials()));
builder.Services.AddSingleton<LocalAccess>(); builder.Services.AddSingleton<ConnectionSettings>();
builder.Services.AddTransient(sp => sp.GetRequiredService<ConnectionSettings>().Current.Service); builder.Services.AddSingleton<ChatGptSession>();
builder.Services.AddSingleton<ReplyWriter>();
builder.Services.AddHostedService<DispatchWorker>();
var app = builder.Build();
_ = app.Services.GetRequiredService<ConnectionSettings>();
if (store.List().Count == 0) store.Create("My workspace");
var owner = app.Services.GetRequiredService<LocalAccess>();
var launchUrl = uiOrigin.TrimEnd('/') + "/#pair=" + owner.Bootstrap;
var launchFile = Path.Combine(store.DataDirectory, "owner-launch.txt"); File.WriteAllText(launchFile, launchUrl);
if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(launchFile, UnixFileMode.UserRead | UnixFileMode.UserWrite);

app.Use(async (ctx, next) => {
    try
    {
        // Aspire can probe its generated endpoint using localhost. Only the public health check accepts that host.
        var localHealthProbe = ctx.Request.Host.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            && (ctx.Request.Path == "/health" || ctx.Request.Path == "/alive") && (ctx.Request.Method is "GET" or "HEAD");
        if (ctx.Request.Host.Host != "127.0.0.1" && !localHealthProbe) { ctx.Response.StatusCode = 400; return; }
        ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
        ctx.Response.Headers["Referrer-Policy"] = "no-referrer";
        ctx.Response.Headers["X-Frame-Options"] = "DENY";
        ctx.Response.Headers["Cache-Control"] = "no-store";
        ctx.Response.Headers["Content-Security-Policy"] = "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'; object-src 'none'";
        var origin = ctx.Request.Headers.Origin.ToString();
        if (origin.Length > 0 && origin != uiOrigin && origin != address) throw new DomainError("Origin not allowed.", 403);
        if (ctx.Request.Path.StartsWithSegments("/agent") && origin.Length > 0) throw new DomainError("Agent connections are not browser sessions.", 403);
        if (ctx.Request.Method is not ("GET" or "HEAD" or "OPTIONS") && !ctx.Request.Path.StartsWithSegments("/agent") && ctx.Request.Headers["X-Dispatch-UI"] != "1") throw new DomainError("A same-origin UI request is required.", 403);
        await next();
    }
    catch (DomainError error) { ctx.Response.StatusCode = error.Status; await ctx.Response.WriteAsJsonAsync(new { error = error.Message }); }
    catch (JsonException) { ctx.Response.StatusCode = 400; await ctx.Response.WriteAsJsonAsync(new { error = "Invalid JSON request." }); }
    catch (Exception error) when (!ctx.Response.HasStarted) {
        app.Logger.LogError("Request failed ({Kind}). Sensitive request content was not logged.", error.GetType().Name);
        ctx.Response.StatusCode = 500; await ctx.Response.WriteAsJsonAsync(new { error = "The operation failed. No partial workspace mutation was committed." });
    }
});
app.UseCors();
app.MapDefaultEndpoints();
app.MapPost("/session", (JsonElement body, HttpContext ctx, LocalAccess access) => {
    access.Pair(Rules.Required(body, "token", 256), ctx.Response); File.Delete(launchFile); return Results.Ok(new { paired = true });
});
app.MapGet("/api/workspaces", (HttpContext ctx, LocalAccess access) => { access.Owner(ctx.Request); return Results.Json(store.List(), DispatchStore.Json); });
app.MapPost("/api/workspaces", (JsonElement body, HttpContext ctx, LocalAccess access) => { access.Owner(ctx.Request); return Results.Json(store.Create(Rules.Required(body, "name", 120)), DispatchStore.Json); });
app.MapPost("/api/action", (JsonElement body, HttpContext ctx, LocalAccess access, DispatchService service) => {
    var actor = access.Owner(ctx.Request); var input = body.TryGetProperty("input", out var value) ? value : JsonSerializer.SerializeToElement(new { });
    return Results.Json(service.Execute(Rules.Required(body, "workspaceId"), Rules.Required(body, "operation"), input, actor), DispatchStore.Json);
});
app.MapPost("/api/mail/test", async (HttpContext ctx, LocalAccess access, ConnectionSettings connections, CancellationToken ct) => {
    access.Owner(ctx.Request);
    JsonElement? input = ctx.Request.HasJsonContentType() ? await ctx.Request.ReadFromJsonAsync<JsonElement>(ct) : null;
    return Results.Json(await connections.Test(input, ct));
});
app.MapGet("/api/settings", (HttpContext ctx, LocalAccess access, ConnectionSettings connections, ChatGptSession session) => {
    access.Owner(ctx.Request);
    var profile = connections.Current;
    var mail = profile.Mail;
    return Results.Json(new { profile.Revision, profile.LocalMail, profile.LocalKey, mailbox = mail,
        passwordConfigured = mail.Password.Length > 0, app = store.Get("app", new AppSettings()), mail = mail.PublicStatus, chatGpt = session.Status,
        aiPaused = store.Get("ai-paused", ""), mailStatus = store.Get("mail-status", "Inbox monitoring is off until explicitly configured."), grants = access.ListGrants(),
        apiKeyConfigured = profile.ApiKey != null }, DispatchStore.Json);
});
app.MapPut("/api/settings", async (JsonElement body, HttpContext ctx, LocalAccess access, ConnectionSettings connections, CancellationToken ct) => {
    access.Owner(ctx.Request);
    var provider = Rules.Text(body, "aiProvider", 20, "Demo"); if (provider is not ("Demo" or "ChatGPT" or "OpenAI")) throw new DomainError("Unknown AI provider.");
    var mailbox = Rules.Text(body, "mailboxWorkspace"); if (mailbox.Length > 0) store.Read(mailbox);
    var settings = new AppSettings(provider, Rules.Text(body, "model", 160), mailbox);
    await connections.Save(body, settings, ct);
    return Results.Json(new { settings.AiProvider, settings.Model, settings.MailboxWorkspace, connections.Current.Revision }, DispatchStore.Json);
});
app.MapPost("/api/connections", (JsonElement body, HttpContext ctx, LocalAccess access) => {
    access.Owner(ctx.Request);
    var grant = access.CreateGrant(Rules.Required(body, "workspaceId"), Rules.Required(body, "name", 120), Rules.Flag(body, "canWrite"));
    var command = Environment.ProcessPath;
    var usesDotnetHost = string.Equals(Path.GetFileNameWithoutExtension(command), "dotnet", StringComparison.OrdinalIgnoreCase);
    var entryAssembly = usesDotnetHost ? Path.GetFullPath(Environment.GetCommandLineArgs()[0]) : null;
    var canLaunch = !string.IsNullOrEmpty(command) && File.Exists(command)
        && (!usesDotnetHost || !string.IsNullOrEmpty(entryAssembly) && File.Exists(entryAssembly));
    object? configuration = canLaunch ? new {
        mcpServers = new {
            dispatch = new {
                command,
                args = usesDotnetHost ? new[] { entryAssembly!, "--mcp" } : new[] { "--mcp" },
                env = new Dictionary<string, string> { ["DISPATCH_URL"] = address, ["DISPATCH_AGENT_TOKEN"] = grant.Token }
            }
        }
    } : null;
    return Results.Json(new { grant.Id, grant.Name, grant.WorkspaceId, grant.CanWrite, grant.Token, grant.Warning, configuration }, DispatchStore.Json);
});
app.MapDelete("/api/connections/{id}", (string id, HttpContext ctx, LocalAccess access) => { access.Owner(ctx.Request); access.Revoke(id); return Results.NoContent(); });
app.MapPost("/auth/start", (JsonElement body, HttpContext ctx, LocalAccess access, ChatGptSession session) => {
    access.Owner(ctx.Request); return Results.Json(session.Begin(ctx.Response, Rules.Flag(body, "switchAccount")), DispatchStore.Json);
});
app.MapGet("/auth/callback", async (HttpContext ctx, ChatGptSession session, CancellationToken ct) => {
    await session.Complete(ctx.Request, ct); ctx.Response.Cookies.Delete("dispatch-auth-state", new CookieOptions { Path = "/auth" }); return Results.Redirect(session.UiUrl);
});
app.MapPost("/auth/disconnect", async (HttpContext ctx, LocalAccess access, ChatGptSession session, CancellationToken ct) => {
    access.Owner(ctx.Request); return Results.Json(await session.Disconnect(ct), DispatchStore.Json);
});
app.MapGet("/api/models", async (HttpContext ctx, LocalAccess access, ChatGptSession session, CancellationToken ct) => { access.Owner(ctx.Request); return Results.Json(await session.Models(ct), DispatchStore.Json); });
app.MapGet("/agent/catalog", (HttpContext ctx, LocalAccess access) => {
    var grant = access.Agent(ctx.Request); var workspace = store.Read(grant.WorkspaceId!);
    return Results.Json(new { workspace = new { workspace.Id, workspace.Name, workspace.Revision }, grant.CanWrite, grant.GrantId,
        server = DispatchMcp.Capabilities(),
        delegatedCampaignIds = workspace.Campaigns.Where(c => grant.CanWrite && grant.GrantId != null &&
            c.SelectionGrantId == grant.GrantId && !Rules.MembershipLocked(workspace,c)).Select(c => c.Id),
        allowed = DispatchService.Available(grant),
        guidance = "Compare tools/list with bridge and server tools. Restart the MCP process and refresh the client after upgrades. 401 means reconnect, 403 means insufficient scope, 409 means refresh records before retrying. Selection requires campaign delegation. Owner reviews setup, contact permission, keys and sending.",
        catalog = DispatchService.Catalog, examples = ActionExamples.All }, DispatchStore.Json);
});
app.MapPost("/agent/action", (JsonElement body, HttpContext ctx, LocalAccess access, DispatchService service) => {
    var grant = access.Agent(ctx.Request); var input = body.TryGetProperty("input", out var value) ? value : JsonSerializer.SerializeToElement(new { });
    if (body.TryGetProperty("workspaceId", out var requested) && requested.GetString() != grant.WorkspaceId) throw new DomainError("This token is scoped to another workspace.", 403);
    return Results.Json(service.Execute(grant.WorkspaceId!, Rules.Required(body, "operation"), input, grant), DispatchStore.Json);
});

// The standalone executable embeds the same React app. Development uses Vite; no second backend exists.
var assembly = Assembly.GetExecutingAssembly();
var embedded = assembly.GetManifestResourceNames().Where(n => n.StartsWith("DispatchUi/", StringComparison.Ordinal)).ToDictionary(n => n[11..].Replace('\\','/'), n => n, StringComparer.Ordinal);
var contentTypes = new FileExtensionContentTypeProvider();
app.MapFallback("/{**path}", async (HttpContext ctx) => {
    if (ctx.Request.Path.StartsWithSegments("/api") || ctx.Request.Path.StartsWithSegments("/agent") || ctx.Request.Path.StartsWithSegments("/auth")) { ctx.Response.StatusCode = 404; return; }
    var path = ctx.Request.Path.Value?.TrimStart('/') ?? "";
    if (!embedded.TryGetValue(path, out var resource) && Path.HasExtension(path)) { ctx.Response.StatusCode = 404; return; }
    if (resource is null && !embedded.TryGetValue("index.html", out resource)) {
        ctx.Response.ContentType = "text/plain"; await ctx.Response.WriteAsync("DISPATCH API is running. Start the React UI with npm run dev, or use a standalone build."); return;
    }
    if (!contentTypes.TryGetContentType(resource, out var type)) type = "application/octet-stream";
    ctx.Response.ContentType = type;
    await using var stream = assembly.GetManifestResourceStream(resource)!; await stream.CopyToAsync(ctx.Response.Body, ctx.RequestAborted);
});
app.Lifetime.ApplicationStarted.Register(() => {
    Console.WriteLine("DISPATCH_READY=" + address);
    Console.WriteLine("Private browser launch link: " + launchFile);
    if (!noBrowser) try { Process.Start(new ProcessStartInfo(launchUrl) { UseShellExecute = true }); } catch { app.Logger.LogWarning("Open the private owner-launch.txt link manually to pair the browser."); }
});
await app.RunAsync();
