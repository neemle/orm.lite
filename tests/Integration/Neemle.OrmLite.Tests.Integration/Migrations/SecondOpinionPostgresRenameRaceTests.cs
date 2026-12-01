// Provenance (ORML-287, FULL, round 1): reviewer-authored, placed unchanged except this header and the Skip constant with
// its use. HELD (section 803.8) and allow-listed in tests/integration-allowlist.txt: the PostgreSQL rename guard checks the history triggers without a table lock, so a history install committed while the rename waits is missed (introduced); ORML-387 owes the fix or the decision.
using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Npgsql;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

public sealed class SecondOpinionPostgresRenameRaceTests
{
    private const string Held = "HELD (section 803.8): ORML-387 owes the fix or the decision (ORML-287 FULL round 1).";

    // This source lends exactly the already-open session B to MigrationRunner.
    // MigrationRunner owns disposal of its lease.
    private sealed class OpenSessionSource(NpgsqlConnection connection) : DbDataSource
    {
        public override string ConnectionString => connection.ConnectionString;

        protected override DbConnection CreateDbConnection() =>
            throw new InvalidOperationException("Use the existing open session.");

        protected override ValueTask<DbConnection> OpenDbConnectionAsync(
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult<DbConnection>(connection);
        }
    }

    private static async Task ExecuteAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.CommandTimeout = 10;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<bool> IsBlockedByAsync(
        NpgsqlConnection observer,
        NpgsqlTransaction transaction,
        int waiter,
        int holder,
        CancellationToken ct)
    {
        const string sql = """
            SELECT EXISTS (
                SELECT 1
                FROM pg_catalog.pg_locks
                WHERE pid = @waiter
                  AND locktype = 'relation'
                  AND relation = pg_catalog.to_regclass('public.t')
                  AND NOT granted
            )
            AND @holder = ANY (pg_catalog.pg_blocking_pids(@waiter))
            """;

        await using var command = new NpgsqlCommand(sql, observer, transaction);
        command.CommandTimeout = 5;
        command.Parameters.AddWithValue("waiter", waiter);
        command.Parameters.AddWithValue("holder", holder);
        return (bool)(await command.ExecuteScalarAsync(ct))!;
    }

    // L3: MAJOR, INTRODUCED.
    // src/Postgres/PostgresLowering.cs:227
    // Smallest fix: acquire a conflicting table lock before inspecting history,
    // then inspect the committed catalog while retaining that lock through rename.
    [SkippableFact(Skip = Held)]
    public async Task History_committed_while_rename_waits_is_seen_before_renaming()
    {
        await using var scratch = await Scratch.OpenAsync("postgres");
        await scratch.ExecuteAsync(
            "CREATE TABLE t(id uuid PRIMARY KEY, name text, deleted_at timestamptz)");

        await using var a = new NpgsqlConnection(scratch.PostgresConnection);
        await using var b = new NpgsqlConnection(scratch.PostgresConnection);
        await a.OpenAsync();
        await b.OpenAsync();

        var holder = a.ProcessID;
        var waiter = b.ProcessID;

        await using var transaction = await a.BeginTransactionAsync();

        var install = RowHistoryDdl.Install(
            [new RowHistoryTable("t", "id", "deleted_at", "", [])]);

        // Install actual library history, but retain A's uncommitted DDL locks.
        foreach (var sql in DdlCompiler.Render([install], scratch.Db.Provider))
            await ExecuteAsync(a, transaction, sql);

        await using var source = new OpenSessionSource(b);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));

        var rename = Record.ExceptionAsync(() =>
            MigrationRunner.ApplyAsync(
                source, scratch.Db.Provider, [new RenameTable("t", "u")],
                deadline.Token));

        var committed = false;
        try
        {
            while (!await IsBlockedByAsync(
                a, transaction, waiter, holder, deadline.Token))
            {
                if (rename.IsCompleted)
                {
                    // An implementation may safely refuse before waiting.
                    var earlyRefusal = await rename;
                    Assert.NotNull(earlyRefusal);
                    Assert.Contains(
                        "history", earlyRefusal!.Message,
                        StringComparison.OrdinalIgnoreCase);
                    return;
                }

                // Synchronization is the observed lock dependency, not this delay.
                await Task.Delay(20, deadline.Token);
            }

            // B is demonstrably blocked on t by A. Only now publish the triggers.
            await transaction.CommitAsync(deadline.Token);
            committed = true;

            var refusal = await rename.WaitAsync(deadline.Token);

            // HEAD succeeds: its catalog check happened before the lock wait.
            Assert.NotNull(refusal);
            Assert.Contains(
                "history", refusal!.Message, StringComparison.OrdinalIgnoreCase);

            Assert.Equal("1", await scratch.ScalarAsync(
                "SELECT count(*) FROM pg_catalog.pg_class " +
                "WHERE oid = pg_catalog.to_regclass('public.t')"));
            Assert.Equal("0", await scratch.ScalarAsync(
                "SELECT count(*) FROM pg_catalog.pg_class " +
                "WHERE oid = pg_catalog.to_regclass('public.u')"));
            Assert.Equal("2", await scratch.ScalarAsync(
                "SELECT count(*) FROM pg_catalog.pg_trigger " +
                "WHERE tgrelid = pg_catalog.to_regclass('public.t') " +
                "AND tgname IN ('row_history_u', 'row_history_d')"));
        }
        finally
        {
            // Release A before draining B, including on timeout/assertion failure.
            if (!committed) await transaction.RollbackAsync();
            deadline.Cancel();
            await rename.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }
}
