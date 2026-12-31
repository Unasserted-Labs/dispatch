using Frame;

namespace Dispatch.Desktop;

// The host owns the mailbox and tray. Each child owns a single FRAME application
// and releases its WebView by exiting. Only the private stdin pipe carries pairing data.
public sealed class DesktopHost(DesktopSession session, Func<string> issue, string origin, Action quit)
{
    public const string AppId = "UnassertedLabs.Dispatch.Desktop";

    public sealed record Counts(int Review, int Pending, string Sync, long LastSync);
    private volatile Func<Counts?>? readStatus;

    public void StartTray()
    {
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var local) || !IsLocal(local) ||
            local.GetLeftPart(UriPartial.Authority) != origin)
            throw new InvalidOperationException("Expected a local Dispatch origin.");

        if (OperatingSystem.IsWindows()) session.Flyout = Flyout;
        else session.CompactLaunch = () => origin + "/overview#pair=" + issue();
        session.StartTray("Dispatch", MainLaunch, quit,
            [new("Review next", OpenReview)],
            windowsIcon: OperatingSystem.IsWindows() ? Icon() : null, notificationItem: 1,
            linuxIcon: "mail-unread", macLabel: "✉",
            windowsLauncher: Path.Combine(AppContext.BaseDirectory, "DispatchDesktop.exe"));
    }

    private string MainLaunch() => origin + "/#pair=" + issue();
    private void OpenInbox() => session.Open("main", MainLaunch);
    private void OpenReview() => session.Open("review", () => origin + "/focus/review#pair=" + issue());

    public void Ready(Func<Counts?> snapshot)
    {
        readStatus = snapshot;
        session.Ready();
    }

    // Never wait for the mailbox worker, a provider or an HTTP request from a shell callback.
    private TrayFlyout Flyout()
    {
        var read = readStatus;
        var inbox = new TrayMenuItem("Open inbox", OpenInbox);
        if (read == null)
            return new("Starting Dispatch", "Inbox will open when ready.", inbox);
        var status = read();
        if (status == null)
            return new("Dispatch is running", "Updating mailbox status…", inbox);
        var heading = status.Review switch
        {
            0 when status.Pending > 0 => "Pending actions",
            0 => "Nothing to review",
            1 => "1 conversation to review",
            _ => $"{status.Review} conversations to review"
        };
        var sync = status.Sync;
        if (status.LastSync is > 0 and <= 253402300799999L)
            sync += $" · {DateTimeOffset.FromUnixTimeMilliseconds(status.LastSync).ToLocalTime():MMM d, HH:mm}";
        return new(heading, $"{status.Pending} pending · {sync}", inbox, new("Review next", OpenReview));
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

    internal static bool IsLocal(Uri uri) =>
        uri is { Scheme: "http", Host: "127.0.0.1", UserInfo.Length: 0, Port: > 0 };
}
