#if !DISPATCH_HEADLESS
using Dispatch.Application;
using Frame;

namespace Dispatch.Desktop;

// The API owns both dependencies. Only this adapter translates the selected
// mailbox into presentation data. The renderer project stays independent of EF.
internal sealed class DesktopIntegration(
    WebApplication app, DesktopSession session, Func<string> issueWindow, string origin, Action<string> mark)
    : IDisposable
{
    private readonly DesktopHost desktop = new(session, issueWindow, origin, app.Lifetime.StopApplication);
    private Mailbox? mailbox;

    public bool TryInitialize(bool hasLocalUi)
    {
        if (!hasLocalUi)
            throw new InvalidOperationException("Desktop mode requires the embedded UI served by this process.");
        app.MapGet("/frame.js", () => Results.Text(FrameScript.Source, "application/javascript"));

        // Windows can show a startup flyout during recovery. Other platforms
        // keep their normal tray launch once the listener is available.
        if (!OperatingSystem.IsWindows()) return true;
        if (!TryStartTray()) return false;
        mark("tray");
        return true;
    }

    public void Attach(Mailbox owner)
    {
        mailbox = owner;
        owner.ReviewReady += desktop.Review;
        if (OperatingSystem.IsWindows()) owner.TrayStatusChanged += session.RefreshFlyout;
    }

    public void Ready()
    {
        if (!OperatingSystem.IsWindows() && !TryStartTray()) return;
        desktop.Ready(ReadStatus);
        mark("desktop");
    }

    private DesktopHost.Counts? ReadStatus() => mailbox?.TrayStatus is { } status
        ? new(status.ReviewCount, status.Pending, status.Sync, status.LastSync)
        : null;

    private bool TryStartTray()
    {
        try
        {
            desktop.StartTray();
            return true;
        }
        catch (PlatformNotSupportedException)
        {
            app.Logger.LogError("Tray unavailable. Use --no-browser for a headless worker.");
            Environment.ExitCode = 1;
            app.Lifetime.StopApplication();
            return false;
        }
    }

    public void Dispose()
    {
        if (mailbox == null) return;
        mailbox.ReviewReady -= desktop.Review;
        if (OperatingSystem.IsWindows()) mailbox.TrayStatusChanged -= session.RefreshFlyout;
        mailbox = null;
    }
}
#endif
