using System.Diagnostics;
using Frame;

namespace Dispatch.Desktop;

// The host owns the mailbox and tray. Each child owns a single FRAME application
// and releases its WebView by exiting. Only the private stdin pipe carries pairing data.
public sealed class DesktopHost(Func<string> issue, string origin, Action quit) : IDisposable
{
    private readonly HashSet<Process> windows = [];
    private volatile FrameTray? tray;
    private bool disposed;

    public void Start(bool openWindow = true)
    {
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var local) || !IsLocal(local) ||
            local.GetLeftPart(UriPartial.Authority) != origin)
            throw new InvalidOperationException("Expected a local Dispatch origin.");

        try
        {
            tray = FrameTray.Create("Dispatch", [
                new TrayMenuItem("Open Dispatch", () => Open(false)),
                new TrayMenuItem("Review next", () => Open(true)),
                new TrayMenuItem("Quit Dispatch", quit)
            ], windowsIcon: OperatingSystem.IsWindows() ? Icon() : null,
               notificationItem: 1, linuxIcon: "mail-unread", macLabel: "✉");
        }
        catch (PlatformNotSupportedException) when (openWindow)
        {
            Console.Error.WriteLine("Tray unavailable. Stop the background host explicitly after closing the window.");
        }
        if (openWindow) Open(false);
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
        if (tray?.TryNotify("A conversation needs review.") != true)
            Console.Error.WriteLine("Dispatch tray notifications unavailable.");
    }

    private void Open(bool focus)
    {
        var info = new ProcessStartInfo(Environment.ProcessPath!)
        {
            UseShellExecute = false, RedirectStandardInput = true, CreateNoWindow = true
        };
        if (Path.GetFileNameWithoutExtension(info.FileName).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            info.ArgumentList.Add(Path.GetFullPath(Environment.GetCommandLineArgs()[0]));
        info.ArgumentList.Add("--window");
        lock (windows)
        {
            if (disposed) return;
            Process? child = null;
            try
            {
                var url = origin + (focus ? "/focus/review" : "/") + "#pair=" + issue();
                child = Process.Start(info) ?? throw new InvalidOperationException();
                child.StandardInput.WriteLine(url);
                child.StandardInput.Flush();
                windows.Add(child);
                child.Exited += WindowExited;
                child.EnableRaisingEvents = true;
            }
            catch (Exception error)
            {
                if (child != null)
                {
                    windows.Remove(child);
                    CloseWriter(child);
                    child.Dispose();
                }
                Console.Error.WriteLine($"Cannot open Dispatch window ({error.GetType().Name}).");
            }
        }
    }

    private void WindowExited(object? sender, EventArgs args)
    {
        lock (windows)
        {
            if (sender is not Process child || !windows.Remove(child)) return;
            CloseWriter(child);
            child.Dispose();
        }
    }

    private static void CloseWriter(Process child)
    {
        try { child.StandardInput.Close(); }
        catch (IOException) { } // A renderer may have already closed its read end.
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
            var app = new FrameApp(new SystemWebView("Dispatch"));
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
                // A host exit (including a crash) closes the writer. Never accept a
                // second URL or a command from the pipe.
                _ = Task.Run(() =>
                {
                    try { Console.ReadLine(); }
                    catch (IOException) { }
                    ui.Post(() => { if (!window.IsClosed) window.Close(); });
                });
            });
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"Dispatch window failed ({error.GetType().Name}).");
            Environment.ExitCode = 1;
        }
    }

    public void Dispose()
    {
        Process[] remaining;
        lock (windows)
        {
            if (disposed) return;
            disposed = true;
            remaining = [.. windows];
            windows.Clear();
        }
        tray?.Dispose();
        foreach (var child in remaining) CloseWriter(child);
        foreach (var child in remaining)
        {
            try
            {
                if (!child.WaitForExit(3000)) child.Kill();
            }
            catch (InvalidOperationException) { } // Already exited.
            finally { child.Dispose(); }
        }
    }
}
