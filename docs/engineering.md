# Following one message through Dispatch

## 1. Boundaries

Start at Dispatch.Api/Program.cs. The HTTP owner endpoint and the MCP stdio bridge both reach Mailbox.Execute. The owner uses a paired browser session. MCP uses a grant tied to one mailbox. Read Dispatch.Application/Grants.cs before adding an operation. The application calls the provider registry, Dispatch.Infrastructure (mail), Dispatch.Agents (model) and Dispatch.Persistence. Domain holds the shared validation rules. These libraries deploy together.

## 2. Storage

The default database is DispatchMailboxV1/dispatch.sqlite under the configured data directory. New installations need no database service. Keep this directory private. Message bodies are stored as plain text. Protect the data protection keys alongside backups. The older per-mailbox SQLite preview files are separate and are not imported automatically. Switching providers selects another store and does not transfer data.

To use PostgreSQL set Database__Provider=PostgreSQL and supply Database__ConnectionString via the host's secret configuration. Use a dedicated database and a role that can migrate its schema. Run one host per database, with a persistent private data directory. Only the selected mailbox runs. Account metadata and the current selection are in Accounts. Global query filters scope every other entity to a mailbox, including credentials and work. Each short operation uses a fresh context. Atomic groups reuse a context until commit. Sequence is the deterministic tie-breaker for messages with identical timestamps.

From src/Dispatch.Persistence with dotnet-ef 10 installed, generate both migration sets on each schema change (Bash).

```sh
export DesignTimeTools=true
dotnet ef migrations add ChangeSqlite --context SqliteContext -o Migrations/Sqlite
dotnet ef migrations add ChangePostgres --context PostgresContext -o Migrations/Postgres
```

Run python tests/verify.py after a Release build. Repeat with DISPATCH_TEST_POSTGRES set to a disposable server connection without Database. Tests create randomly named databases and require create database permission. Use an ephemeral server.
