namespace Dispatch.Application;

// An immutable, account-local projection. Do not put addresses, subjects, provider
// errors or any other free-form data on the notification area surface.
public sealed record MailboxTrayStatus(int ReviewCount, int Pending, string Sync, long LastSync);

public sealed partial class Mailbox
{
    readonly Mailbox? parent;
    volatile MailboxTrayStatus? snapshot;
    volatile bool workerStarted;
    event Action? trayChanged;

    /// <summary>Reading a snapshot never enters the mailbox gate or opens a database.</summary>
    public MailboxTrayStatus? TrayStatus => trayChanged == null ? null : selected?.snapshot;

    /// <summary>Handlers should post a refresh to the UI thread and return immediately.</summary>
    public event Action? TrayStatusChanged
    {
        add
        {
            var initial = trayChanged == null;
            trayChanged += value;
            if (initial && selected is { } active)
            {
                active.snapshot = null;
                // The first tick supplies a snapshot before sync. Only wake a worker
                // that's already running, so subscribing at startup adds no extra tick.
                if (active.workerStarted) active.Wake();
            }
        }
        remove { trayChanged -= value; }
    }

    void SelectAccount(Mailbox target)
    {
        if (selected == target) return;
        // Clear before publishing the new selection. A previous worker can only
        // write its own snapshot, even when a provider returns after a switch.
        target.snapshot = null;
        selected = target;
        NotifyTray();
        // The switch can be cancelled while waiting for the previous account's
        // gate. Do not depend on that request returning status for the new one.
        if (trayChanged != null && target.workerStarted) target.Wake();
    }

    void NotifyTray()
    {
        try { trayChanged?.Invoke(); }
        catch (Exception) { /* A failed view refresh cannot change the mailbox outcome. */ }
    }

    MailboxTrayStatus ReadSummary()
    {
        var count = db.Use(c => c.Messages.Where(m => m.State == "Draft" || m.State == "Unknown" || m.State == "Failed" ||
            c.Jobs.Any(j => j.Thread == m.Thread && j.Status == "Decision")).Select(m => m.Thread).Distinct().Count());
        return new(count, Pending.Length, db.Get("sync", "Not synced"), db.Get("lastSync", 0L));
    }

    // Called under this account's gate only, never by a tray callback. Headless
    // owners and unselected account workers do no additional database work.
    void RefreshTray(MailboxTrayStatus? summary = null)
    {
        var owner = parent ?? this;
        if (owner.trayChanged == null || owner.selected != this) return;
        try { summary ??= ReadSummary(); }
        catch (Exception) { summary = null; } // Clear stale counts on a transient read failure.
        if (summary != null && summary.Sync is not ("Catching up" or "Up to date" or "Inbox only" or "Sync failed" or "Not synced"))
            summary = summary with { Sync = "Not synced" };
        if (summary == snapshot) return;
        snapshot = summary;
        if (owner.selected == this) owner.NotifyTray();
    }
}
