using Frame;

namespace Dispatch.Desktop;

/// <summary>The disposable --window process. Never starts a mailbox or an HTTP listener.</summary>
public static class DesktopRenderer
{
    public static void Run()
    {
        if (!OperatingSystem.IsWindows())
        {
            Render();
            return;
        }

        var renderer = new Thread(Render);
        renderer.SetApartmentState(ApartmentState.STA);
        renderer.Start();
        renderer.Join();
    }

    private static Uri ReadWindow()
    {
        var url = Console.IsInputRedirected ? Console.ReadLine() : null;
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && DesktopHost.IsLocal(uri) && uri.AbsoluteUri == url &&
            uri.AbsolutePath is "/" or "/focus/review" or "/overview" && uri.Query.Length == 0 &&
            uri.Fragment.StartsWith("#pair=", StringComparison.Ordinal) &&
            uri.Fragment.Length == 70 && uri.Fragment[6..].All(char.IsAsciiHexDigit))
            return uri;
        throw new InvalidOperationException("Expected a private local Dispatch launch.");
    }

    // OAuth state belongs to the initiating browser. Never hand off a sign-in URL.
    private static bool ApprovedLink(Uri link) =>
        link.AbsoluteUri == "https://chatgpt.com/settings/usage";

    private static readonly (int Width, int Height) Inbox = (1250, 820);
    private static readonly (int Width, int Height) Review = (550, 710);
    private static readonly (int Width, int Height) Overview = (400, 560);

    private static WindowOptions OptionsFor(Uri uri)
    {
        var size = uri.AbsolutePath switch
        {
            "/overview" => Overview,
            "/focus/review" => Review,
            _ => Inbox
        };
        var title = uri.AbsolutePath == "/focus/review" ? "Dispatch · Review" : "Dispatch";
        return new WindowOptions(title, uri, size.Width, size.Height)
        {
            MinWidth = 360,
            MinHeight = 440,
            Position = uri.AbsolutePath == "/overview" ? TrayPlacement.NearPointer(size.Width, size.Height) : null,
            // React replaces the focused route with / after expanding.
            AdditionalPaths = uri.AbsolutePath == "/" ? [] : ["/"],
            ExternalLink = link => SystemBrowser.TryOpen(link, ApprovedLink)
        };
    }

    private static void BindCommands(FrameApp ui, FrameWindow window)
    {
        void BindSize(string command, (int Width, int Height) size) =>
            window.Bind(command, () =>
            {
                window.Resize(size.Width, size.Height);
                return "ok";
            });

        window.Bind("mounted", () => "ok");
        BindSize("focusTask", Review);
        BindSize("compact", Overview);
        BindSize("expand", Inbox);
        window.Bind("close", () =>
        {
            ui.Post(() => { if (!window.IsClosed) window.Close(); });
            return "ok";
        });
    }

    private static void Render()
    {
        try
        {
            var options = OptionsFor(ReadWindow());
            var app = FrameDesktop.Create("Dispatch");
            Environment.ExitCode = app.Run(ui =>
            {
                var window = ui.Open("dispatch", options, w => BindCommands(ui, w));
                DesktopSession.WatchOwner(ui, window);
            });
        }
        catch (Exception)
        {
            DesktopLog.Write(DesktopHost.AppId, DesktopEvent.RendererFailed);
            Environment.ExitCode = 1;
        }
    }
}
