using System.Text.Json;
using Dispatch.Application;
using Dispatch.Mail;
using Dispatch.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

static class TrayStatusTests
{
    sealed class SlowReader : IMailReader
    {
        public readonly TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource<MailPage> Result = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<string> Identify(CancellationToken ct) => Task.FromResult("owner@example.invalid");
        public Task<Letter?> Fetch(string external, CancellationToken ct) => Task.FromResult<Letter?>(null);
        public Task<MailPage> Poll(string? checkpoint, CancellationToken ct)
        {
            Entered.SetResult();
            return Result.Task.WaitAsync(ct);
        }
    }

    static void Check(bool valid, string reason)
    {
        if (!valid) throw new InvalidOperationException(reason);
    }

    public static async Task Run()
    {
        var directory = Directory.CreateTempSubdirectory();
        var settings = DatabaseSettings.Local(directory.FullName);
        var reader = new SlowReader();
        Mailbox Open() => new(directory.FullName, new EphemeralDataProtectionProvider(), "http://127.0.0.1:5288",
            providers => providers.Reader("slow", "Slow fixture", "local", _ => reader), settings);
        try
        {
            // A configuration error after taking the lease must allow an immediate
            // retry in this process, without waiting for a file handle finalizer.
            try
            {
                using var invalid = new Mailbox(directory.FullName, new EphemeralDataProtectionProvider(),
                    "http://127.0.0.1:5288", database: settings with { Provider = "invalid" });
                throw new Exception("Invalid database provider accepted.");
            }
            catch (InvalidOperationException ex) when (ex.Message.Contains("Database:Provider")) { }

            using (var box = Open())
            {
                var id = "";
                async Task<JsonElement> Call(string operation, object? input = null)
                {
                    var request = JsonSerializer.SerializeToElement(new { operation, input = input ?? new { }, mailboxId = id });
                    return JsonSerializer.SerializeToElement(await box.Execute(request, null, default), JsonSerializerOptions.Web);
                }

                id = (await Call("get_status")).GetProperty("mailboxId").GetString()!;
                var first = id;
                Check(box.TrayStatus is null, "A headless mailbox populated tray state.");
                var updates = new List<MailboxTrayStatus?>();
                box.TrayStatusChanged += () => updates.Add(box.TrayStatus);
                await box.Tick(default);
                Check(box.TrayStatus == new MailboxTrayStatus(0, 0, "Not synced", 0), "Initial snapshot missing.");
                await Call("save_draft", new { to = "peer@example.invalid", subject = "Private", body = "Private" });
                Check(box.TrayStatus?.ReviewCount == 1, "Draft missing from snapshot.");
                updates.Clear();
                id = (await Call("create_mailbox", new { email = "owner@example.invalid" })).GetProperty("mailboxId").GetString()!;
                Check(updates is [null, { ReviewCount: 0 }], "Counts carried over between accounts.");
                var second = id;
                updates.Clear();
                id = (await Call("select_mailbox", new { mailboxId = first })).GetProperty("mailboxId").GetString()!;
                Check(id == first && updates is [null, { ReviewCount: 1 }], "Switching back did not restore the active account.");
                id = (await Call("select_mailbox", new { mailboxId = second })).GetProperty("mailboxId").GetString()!;
                Check(id == second && box.TrayStatus?.ReviewCount == 0, "Stale review count after switching accounts.");
                await Call("configure_mail", new { reader = "slow", sender = "none" });
                var cached = box.TrayStatus;
                var poll = Call("sync_mail");
                try
                {
                    await reader.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    var visible = await Task.Run(() => box.TrayStatus).WaitAsync(TimeSpan.FromSeconds(2));
                    Check(ReferenceEquals(visible, cached), "Reading a snapshot waited for the provider.");
                }
                finally { reader.Result.TrySetResult(new([], "checkpoint", true, true)); }
                await poll;
                Check(box.TrayStatus is { Sync: "Up to date", LastSync: > 0 }, "Sync result missing.");
                await Call("save_draft", new { to = "peer@example.invalid", subject = "Private", body = "Private" });
            }

            // Simulate an interrupted delivery on both the active and inactive accounts.
            using (var db = settings.CreateDbContext())
                Check(db.Messages.IgnoreQueryFilters().ExecuteUpdate(u => u.SetProperty(m => m.State, "Submitting")) == 2,
                    "Incorrect recovery fixture.");
            using (var restarted = Open())
            using (var db = settings.CreateDbContext())
                Check(db.Messages.IgnoreQueryFilters().Count(m => m.State == "Unknown") == 2,
                    "Startup skipped recovery for an inactive account.");
            Console.WriteLine("PASS tray isolation, nonblocking reads and multi-account recovery");
        }
        finally { directory.Delete(true); }
    }
}
