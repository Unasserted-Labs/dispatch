using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Dispatch.Application;
using Dispatch.Persistence;
using Dispatch.Domain;
using Dispatch.Security;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.StaticFiles;

#if !DISPATCH_HEADLESS
if (args.Contains("--window"))
{
    if(OperatingSystem.IsWindows())
    {
        var renderer = new Thread(Dispatch.Desktop.DesktopHost.Render);
        renderer.SetApartmentState(ApartmentState.STA);
        renderer.Start();
        renderer.Join();
    }
    else Dispatch.Desktop.DesktopHost.Render();
    return;
}
#endif
if (args.Contains("--mcp")) { await Dispatch.Integrations.DispatchMcp.Run(args); return; }
#if !DISPATCH_HEADLESS
var gui = OperatingSystem.IsWindows() &&
    string.Equals(Path.GetFileName(Environment.ProcessPath), "DispatchDesktop.exe", StringComparison.OrdinalIgnoreCase);
if (gui)
{
    try { await RunHost(args); }
    catch (Exception)
    {
        Frame.DesktopLog.Write(Dispatch.Desktop.DesktopHost.AppId, Frame.DesktopEvent.StartupFailed);
        Environment.ExitCode = 1;
    }
    return;
}
#endif
await RunHost(args);

static async Task RunHost(string[] args)
{
    var startup = Environment.GetEnvironmentVariable("DISPATCH_TRACE_STARTUP") == "1" ? Stopwatch.StartNew() : null;
    void Mark(string phase)
    {
        if (startup != null)
            Console.Error.WriteLine(FormattableString.Invariant($"DISPATCH startup {phase} {startup.Elapsed.TotalMilliseconds:F2} ms"));
    }
    var noBrowser = args.Contains("--no-browser");
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions
    {
        Args = args.Where(a => a is not ("--no-browser" or "--desktop" or "--browser" or "--background")).ToArray(),
#if !DISPATCH_HEADLESS
        ContentRootPath = Assembly.GetExecutingAssembly().GetName().Name == "Dispatch" ? AppContext.BaseDirectory : null
#endif
    });
    noBrowser |= builder.Configuration.GetValue<bool>("Dispatch:NoBrowser");

    builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning); // OAuth query strings and message bodies must not enter request logs.
    var port = builder.Configuration.GetValue("Dispatch:Port", 5288);
    if (port is < 1024 or > 65535) throw new InvalidOperationException("Choose a local port between 1024 and 65535.");
    var address = $"http://127.0.0.1:{port}";
    var uiOrigin = builder.Configuration["Dispatch:UiOrigin"] ?? address;
    if (!Uri.TryCreate(uiOrigin, UriKind.Absolute, out var ui) || ui.Host != "127.0.0.1" || ui.Scheme != "http" ||
        ui.UserInfo.Length > 0 || uiOrigin != ui.GetLeftPart(UriPartial.Authority))
        throw new InvalidOperationException("Use a loopback HTTP UI origin on 127.0.0.1.");
    var remote = RemoteOwner.Read(builder.Configuration,port);
    if(remote!=null) noBrowser=true;
    var assembly = Assembly.GetExecutingAssembly();
#if !DISPATCH_HEADLESS
    var background = args.Contains("--background");
    var desktopMode = !noBrowser && !args.Contains("--browser") &&
        (background || args.Contains("--desktop") || assembly.GetName().Name == "Dispatch");
    using var session = desktopMode ? Frame.DesktopSession.Acquire(Dispatch.Desktop.DesktopHost.AppId, background) : null;
    if (desktopMode && session == null) return;
    if (desktopMode)
    {
        builder.Logging.ClearProviders();
        // The renderer blocks on its private pipe. No bearer token or navigation
        // is available until the mailbox has recovered and Kestrel is listening.
        session!.PrepareMain();
        Mark("session");
    }
#endif
    builder.WebHost.ConfigureKestrel(o=>{
        o.Limits.MaxRequestBodySize=1024*1024;
        o.Listen(System.Net.IPAddress.Loopback,port);
        if(remote!=null) o.ListenAnyIP(remote.Origin.Port,endpoint=>endpoint.UseHttps(remote.Certificate));
    });
    var basePath = builder.Configuration["Dispatch:DataDirectory"] ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Unasserted");
    var root = Path.GetFullPath(Path.Combine(basePath, "DispatchMailboxV1"));
    Directory.CreateDirectory(root);
    if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(root, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    var keys = new DirectoryInfo(Path.Combine(root, "keys"));
    keys.Create();
    var protection = builder.Services.AddDataProtection().SetApplicationName("Unasserted.Dispatch.Mailbox").PersistKeysToFileSystem(keys);
    if (OperatingSystem.IsWindows()) protection.ProtectKeysWithDpapi();
    var provider = builder.Configuration["Database:Provider"] ?? "SQLite";
    var connection = builder.Configuration["Database:ConnectionString"] ??
        (provider.Equals("SQLite",StringComparison.OrdinalIgnoreCase) ? DatabaseSettings.Local(root).ConnectionString :
        throw new InvalidOperationException("Database:ConnectionString required."));
    builder.Services.AddSingleton(sp => new Mailbox(root, sp.GetRequiredService<IDataProtectionProvider>(), address,
        database: new DatabaseSettings(provider, connection)));
    builder.Services.AddSingleton<LocalAccess>();
    builder.Services.AddHostedService<MailboxWorker>();
    builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.WithOrigins(uiOrigin).AllowAnyHeader().AllowAnyMethod().AllowCredentials()));
    var app = builder.Build();
    Mark("host");
    var owner = app.Services.GetRequiredService<LocalAccess>();
    var launchUrl = uiOrigin.TrimEnd('/') + "/#pair=" + owner.Bootstrap;
    var launchFile = Path.Combine(root, "owner-launch.txt");
    var browserFile = Path.Combine(root, "owner-launch.html");
    // Standalone builds embed the same UI that Vite serves in development.
    var embedded = assembly.GetManifestResourceNames().Where(n => n.StartsWith("DispatchUi/", StringComparison.Ordinal)).ToDictionary(n => n[11..].Replace('\\', '/'), n => n, StringComparer.Ordinal);
#if !DISPATCH_HEADLESS
    if (desktopMode)
    {
        if (uiOrigin != address || !embedded.ContainsKey("index.html"))
            throw new InvalidOperationException("Desktop mode requires the embedded UI served by this process.");
        app.MapGet("/frame.js", () => Results.Text(Frame.FrameScript.Source, "application/javascript"));
    }
    var desktop = desktopMode ? new Dispatch.Desktop.DesktopHost(session!, owner.IssueWindow, uiOrigin, app.Lifetime.StopApplication) : null;
    if (desktop != null && OperatingSystem.IsWindows())
    {
        try { desktop.StartTray(); }
        catch (PlatformNotSupportedException)
        {
            app.Logger.LogError("Tray unavailable. Use --no-browser for a headless worker.");
            Environment.ExitCode = 1;
            await app.DisposeAsync();
            return;
        }
        Mark("tray");
    }
#endif
    // Overlap recovery with route setup. Do not announce health or write the
    // launch capability until the mailbox holds its exclusive lease.
    var loading = Task.Run(() => app.Services.GetRequiredService<Mailbox>());

    app.Use(async (ctx, next) =>
    {
        try
        {
            // Aspire can probe its generated endpoint using localhost. Only the public health check accepts that host.
            var localHealthProbe = ctx.Request.Host.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
                && (ctx.Request.Path == "/health" || ctx.Request.Path == "/alive") && (ctx.Request.Method is "GET" or "HEAD");
            if(remote!=null && ctx.Connection.LocalPort==remote.Origin.Port) remote.Validate(ctx);
            else if (ctx.Connection.LocalPort!=port || !System.Net.IPAddress.IsLoopback(ctx.Connection.RemoteIpAddress!) ||
                (ctx.Request.Host.Host != "127.0.0.1" && !localHealthProbe)) { ctx.Response.StatusCode = 400; return; }
            ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
            ctx.Response.Headers["Referrer-Policy"] = "no-referrer";
            ctx.Response.Headers["X-Frame-Options"] = "DENY";
            ctx.Response.Headers["Cache-Control"] = "no-store";
            ctx.Response.Headers["Content-Security-Policy"] = "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; connect-src 'self'; frame-ancestors 'none'; frame-src 'none'; base-uri 'none'; object-src 'none'";
            var origin = ctx.Request.Headers.Origin.ToString();
            if (origin.Length > 0 && (ctx.Request.IsHttps ? origin!=remote?.Origin.GetLeftPart(UriPartial.Authority) : origin != uiOrigin && origin != address)) throw new DomainError("Origin not allowed.", 403);
            if (ctx.Request.Path.StartsWithSegments("/agent") && origin.Length > 0) throw new DomainError("Agent connections are not browser sessions.", 403);
            if (ctx.Request.Method is not ("GET" or "HEAD" or "OPTIONS") && !ctx.Request.Path.StartsWithSegments("/agent") && ctx.Request.Headers["X-Dispatch-UI"] != "1") throw new DomainError("A same-origin UI request is required.", 403);
            await next();
        }
        catch (Dispatch.Agents.ProviderFailure error) { ctx.Response.StatusCode = 502; await ctx.Response.WriteAsJsonAsync(new { error = error.Message }); }
        catch (DomainError error) { ctx.Response.StatusCode = error.Status; await ctx.Response.WriteAsJsonAsync(new { error = error.Message }); }
        catch (BadHttpRequestException error) { ctx.Response.StatusCode = error.StatusCode; await ctx.Response.WriteAsJsonAsync(new { error = "Invalid request." }); }
        catch (JsonException) { ctx.Response.StatusCode = 400; await ctx.Response.WriteAsJsonAsync(new { error = "Invalid JSON request." }); }
        catch (Exception error) when (!ctx.Response.HasStarted)
        {
            app.Logger.LogError("Request failed ({Kind}). Sensitive request content was not logged.", error.GetType().Name);
            ctx.Response.StatusCode = 500; await ctx.Response.WriteAsJsonAsync(new { error = "The operation failed. Check Activity before retrying." });
        }
    });
    app.UseCors();
    app.MapGet("/health", () => new { status = "ok" });
    app.MapGet("/alive", () => Results.Ok());
    app.MapPost("/session", (JsonElement body, HttpContext ctx, LocalAccess access) =>
    {
        if(ctx.Request.IsHttps) {remote!.Login(Rules.Required(body,"token",256),ctx.Response);return Results.Ok(new {paired=true});}
        access.Pair(Rules.Required(body, "token", 256), ctx.Response);
        if (owner.Bootstrap == "")
        {
            File.Delete(launchFile);
            File.Delete(browserFile);
        }
        return Results.Ok(new { paired = true });
    });

    app.MapPost("/session/logout", (HttpContext ctx) => {
        if(!ctx.Request.IsHttps || remote==null) return Results.NotFound();
        remote.Logout(ctx);
        return Results.Ok();
    });
    app.MapPost("/api/action", async (JsonElement body, HttpContext ctx, LocalAccess access, Mailbox mailbox, CancellationToken ct) =>
    {
        if(ctx.Request.IsHttps) remote!.Authorize(ctx.Request,Rules.Required(body,"operation",80));
        else access.Owner(ctx.Request);
        return Results.Json(await mailbox.Execute(body, null, ct, ctx.Response));
    });
    app.MapGet("/auth/callback", async (HttpContext ctx, Mailbox mailbox, CancellationToken ct) =>
    {
        await mailbox.CompleteOAuth(ctx.Request, ct);
        return Results.Redirect(uiOrigin);
    });
    app.MapPost("/agent/action", async (JsonElement body, HttpContext ctx, Mailbox mailbox, CancellationToken ct) =>
        Results.Json(await mailbox.Execute(body, ctx.Request.Headers.Authorization.ToString(), ct)));
    var contentTypes = new FileExtensionContentTypeProvider();
    app.MapFallback("/{**path}", async (HttpContext ctx) =>
    {
        if (ctx.Request.Path.StartsWithSegments("/api") || ctx.Request.Path.StartsWithSegments("/agent") || ctx.Request.Path.StartsWithSegments("/auth")) { ctx.Response.StatusCode = 404; return; }
        var path = ctx.Request.Path.Value?.TrimStart('/') ?? "";
        if (!embedded.TryGetValue(path, out var resource) && Path.HasExtension(path)) { ctx.Response.StatusCode = 404; return; }
        if (resource is null && !embedded.TryGetValue("index.html", out resource))
        {
            ctx.Response.ContentType = "text/plain"; await ctx.Response.WriteAsync("DISPATCH API is running. Start the React UI with npm run dev, or use a standalone build."); return;
        }
        if (!contentTypes.TryGetContentType(resource, out var type)) type = "application/octet-stream";
        ctx.Response.ContentType = type;
        await using var stream = assembly.GetManifestResourceStream(resource)!;
#if !DISPATCH_HEADLESS
        if (desktopMode && resource == embedded["index.html"])
        {
            using var reader = new StreamReader(stream);
            var html = await reader.ReadToEndAsync(ctx.RequestAborted);
            await ctx.Response.WriteAsync(html.Replace("<head>", "<head><script src=\"/frame.js\"></script>"), ctx.RequestAborted);
            return;
        }
#endif
        await stream.CopyToAsync(ctx.Response.Body, ctx.RequestAborted);
    });
    Mark("routes");
    var mailbox = await loading;
    Mark("mailbox");
    if (app.Lifetime.ApplicationStopping.IsCancellationRequested)
    {
        await app.DisposeAsync();
        return;
    }
    File.WriteAllText(launchFile, launchUrl);
    if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(launchFile, UnixFileMode.UserRead | UnixFileMode.UserWrite);
#if !DISPATCH_HEADLESS
    if (desktop != null)
    {
        mailbox.ReviewReady += desktop.Review;
        if (OperatingSystem.IsWindows()) mailbox.TrayStatusChanged += session!.RefreshFlyout;
    }
#endif
    app.Lifetime.ApplicationStarted.Register(() =>
    {
        Mark("listening");
        Console.WriteLine("DISPATCH_READY=" + address);
        Console.WriteLine("Private browser launch link: " + launchFile);
#if !DISPATCH_HEADLESS
        if (desktop != null)
        {
            try
            {
                if (!OperatingSystem.IsWindows()) desktop.StartTray();
                desktop.Ready(() => mailbox.TrayStatus is { } current
                    ? new(current.ReviewCount, current.Pending, current.Sync, current.LastSync) : null);
                Mark("desktop");
            }
            catch (PlatformNotSupportedException)
            {
                app.Logger.LogError("Tray unavailable. Use --no-browser for a headless worker.");
                Environment.ExitCode = 1;
                app.Lifetime.StopApplication();
            }
        }
        else if (!noBrowser)
        {
            // Opening the URL directly can expose the fragment in shell or browser arguments.
            // Give the OS only a local filename. The private directory also holds owner-launch.txt.
            try
            {
                var escaped = System.Net.WebUtility.HtmlEncode(launchUrl);
                File.WriteAllText(browserFile, $"""
                    <!doctype html><meta name="referrer" content="no-referrer">
                    <meta http-equiv="refresh" content="0;url={escaped}">
                    <title>Opening Dispatch</title>
                    """);
                if (!OperatingSystem.IsWindows())
                    File.SetUnixFileMode(browserFile, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                Process.Start(new ProcessStartInfo(browserFile) { UseShellExecute = true });
            }
            catch { app.Logger.LogWarning("Open the private owner-launch.txt link manually to pair the browser."); }
        }
#endif
    });
    await app.RunAsync();
}
