using Frame;

namespace Dispatch.Desktop;

// The host owns the mailbox and tray. Each child owns a single FRAME application
// and releases its WebView by exiting. Only the private stdin pipe carries pairing data.
public sealed class DesktopHost(DesktopSession session, Func<string> issue, string origin, Action quit)
{
    public const string AppId = "UnassertedLabs.Dispatch.Desktop";

    public void Start()
    {
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var local) || !IsLocal(local) ||
            local.GetLeftPart(UriPartial.Authority) != origin)
            throw new InvalidOperationException("Expected a local Dispatch origin.");

        session.Start("Dispatch", () => origin + "/#pair=" + issue(), quit,
            [new("Review next", () => session.Open("review", () => origin + "/focus/review#pair=" + issue()))],
            windowsIcon: OperatingSystem.IsWindows() ? Icon() : null, notificationItem: 1,
            linuxIcon: "mail-unread", macLabel: "✉",
            windowsLauncher: Path.Combine(AppContext.BaseDirectory, "DispatchDesktop.exe"));
    }

    private static byte[] Icon()
    {
        using var source = typeof(DesktopHost).Assembly.GetManifestResourceStream("Dispatch.Desktop.dispatch.ico")!;
        using var result = new MemoryStream();
        source.CopyTo(result);
        return result.ToArray();
    }

    public void Review()
    {
        if (!session.TryNotify("A conversation needs review."))
            DesktopLog.Write(AppId, DesktopEvent.NotificationFailed);
    }

    private static bool IsLocal(Uri uri) =>
        uri is { Scheme: "http", Host: "127.0.0.1", UserInfo.Length: 0, Port: > 0 };

    private static Uri ReadWindow()
    {
        var url = Console.IsInputRedirected ? Console.ReadLine() : null;
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && IsLocal(uri) && uri.AbsoluteUri == url &&
            uri.AbsolutePath is "/" or "/focus/review" && uri.Query.Length == 0 &&
            uri.Fragment.StartsWith("#pair=", StringComparison.Ordinal) &&
            uri.Fragment.Length == 70 && uri.Fragment[6..].All(char.IsAsciiHexDigit))
            return uri;
        throw new InvalidOperationException("Expected a private local Dispatch launch.");
    }

    // OAuth state belongs to the initiating browser. Never hand off a sign-in URL.
    private static bool ApprovedLink(Uri link) =>
        link.AbsoluteUri == "https://chatgpt.com/settings/usage";

    public static void Render()
    {
        try
        {
            var uri = ReadWindow();
            var focus = uri.AbsolutePath == "/focus/review";
            var options = new WindowOptions(focus ? "Dispatch · Review" : "Dispatch", uri,
                focus ? 550 : 1250, focus ? 710 : 820)
            {
                MinWidth = 360, MinHeight = 440,
                // React replaces the focused route with / after expanding.
                AdditionalPaths = focus ? ["/"] : [],
                ExternalLink = link => SystemBrowser.TryOpen(link, ApprovedLink)
            };
            var app = FrameDesktop.Create("Dispatch");
            Environment.ExitCode = app.Run(ui =>
            {
                var window = ui.Open("dispatch", options, w =>
                {
                    w.Bind("mounted", () => "ok");
                    w.Bind("expand", () => { w.Resize(1250, 820); return "ok"; });
                    w.Bind("close", () =>
                    {
                        ui.Post(() => { if (!w.IsClosed) w.Close(); });
                        return "ok";
                    });
                });
                DesktopSession.WatchOwner(ui, window);
            });
        }
        catch (Exception)
        {
            DesktopLog.Write(AppId, DesktopEvent.RendererFailed);
            Environment.ExitCode = 1;
        }
    }
}
