using System.Diagnostics;
using System.Text.Json;
using Dispatch.Application;
using Dispatch.Domain;
using Dispatch.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore.Diagnostics;

// One observation per process. Seeding in a different process avoids warming EF
// and the managed model before measuring a restart. All databases are disposable.
static class StartupBenchmark
{
    public static async Task Run(string[] args)
    {
        var accounts = 0;
        if (args.Length is < 2 or > 3 ||
            (args[1] != "fresh" && (!int.TryParse(args[1], out accounts) || accounts is < 1 or > 100)) ||
            (args.Length == 3 && args[2] is not ("--sql" or "--seed")) ||
            (args[^1] == "--seed" && (accounts == 0 || !Console.IsOutputRedirected)))
            throw new ArgumentException("Use --benchmark-startup fresh|<1-100> [--sql].");
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "dispatch.sqlite");
            if (args[^1] == "--seed")
            {
                for (int i = 0; i < accounts; i++)
                {
                    using var store = new DispatchStore(directory.FullName, Rules.Id(), $"test{i}@example.invalid");
                }
                using var source = File.OpenRead(path);
                source.CopyTo(Console.OpenStandardOutput());
                return;
            }
            if (accounts > 0)
            {
                var info = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, RedirectStandardOutput = true };
                if (Path.GetFileNameWithoutExtension(info.FileName).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
                    info.ArgumentList.Add(typeof(StartupBenchmark).Assembly.Location);
                info.ArgumentList.Add("--benchmark-startup");
                info.ArgumentList.Add(accounts.ToString());
                info.ArgumentList.Add("--seed");
                using var seed = Process.Start(info)!;
                using var destination = File.Create(path);
                seed.StandardOutput.BaseStream.CopyTo(destination);
                seed.WaitForExit();
                if (seed.ExitCode != 0) throw new InvalidOperationException("Could not create SQLite fixture.");
            }

            using var events = args[^1] == "--sql" ? new SqlCounts() : null;
            var start = GC.GetTotalAllocatedBytes(true);
            var watch = Stopwatch.StartNew();
            using var mailbox = new Mailbox(directory.FullName, new EphemeralDataProtectionProvider(), "http://127.0.0.1:5288");
            var openMs = watch.Elapsed.TotalMilliseconds;
            var openQueries = events?.Commands;
            await mailbox.Execute(JsonSerializer.SerializeToElement(new { operation = "get_status" }), null, default);
            var statusMs = watch.Elapsed.TotalMilliseconds;
            var statusQueries = events?.Commands;
            await mailbox.Tick(default);
            var tickMs = watch.Elapsed.TotalMilliseconds;
            var allocated = GC.GetTotalAllocatedBytes(true) - start;
            Console.WriteLine(JsonSerializer.Serialize(new {
                existingAccounts = accounts, openMs, statusMs, tickMs, allocatedBytes = allocated,
                migrations = events?.Migrations, openQueries, statusQueries = statusQueries - openQueries,
                tickQueries = events?.Commands - statusQueries
            }));
        }
        finally { directory.Delete(true); }
    }

    // Aggregate events only. Never emit query text, parameters or connection strings.
    sealed class SqlCounts : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>, IDisposable
    {
        readonly IDisposable subscription;
        IDisposable? listener;
        public int Commands, Migrations;
        public SqlCounts() => subscription = DiagnosticListener.AllListeners.Subscribe(this);
        public void OnNext(DiagnosticListener value)
        {
            if (value.Name == "Microsoft.EntityFrameworkCore") listener = value.Subscribe(this);
        }
        public void OnNext(KeyValuePair<string, object?> value)
        {
            if (value.Key == RelationalEventId.CommandExecuted.Name) Commands++;
            if (value.Key == RelationalEventId.MigrateUsingConnection.Name) Migrations++;
        }
        public void OnError(Exception error) { }
        public void OnCompleted() { }
        public void Dispose() { subscription.Dispose(); listener?.Dispose(); }
    }
}
