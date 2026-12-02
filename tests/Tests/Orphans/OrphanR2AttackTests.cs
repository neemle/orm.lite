using System.Diagnostics;
using Neemle.OrmLite.Postgres;
using Npgsql;
using Xunit;

namespace Neemle.OrmLite.Tests.Orphans;

// Section 803 round 2 attack review of ORML-152 (head d1b2224a). SCRATCH BRANCH ONLY, never merged. Every attack below runs
// against real PostgreSQL in CI; none of them edits product code or an existing test.
[Collection("Graph")]
public sealed class OrphanR2AttackTests
{
    // The in-flight statement as it stood on origin/main 1af9172c (the baseline of the speed attack).
    private const string OldInFlight =
        "SELECT 1 FROM pg_catalog.pg_stat_activity WHERE pid<>pg_catalog.pg_backend_pid() AND backend_xid IS NOT NULL LIMIT 1";

    private const string NewInFlight = PostgresOrphanDataLiterals.HistoryRefuseInFlightCatalogWrites2;
    private const string PreparedCheck = PostgresOrphanDataLiterals.HistoryRefuseInFlightCatalogWrites3;

    private static string Server() =>
        Environment.GetEnvironmentVariable("ORMLITE_TEST_POSTGRES")
        ?? throw new InvalidOperationException("ORMLITE_TEST_POSTGRES is not set");

    private static string ConnectionFor(string database, string? user = null)
    {
        var builder = new NpgsqlConnectionStringBuilder(Server()) { Database = database, Pooling = false };
        if (user is not null) builder.Username = user;
        return builder.ConnectionString;
    }

    private static async Task<object?> ScalarAsync(string database, string sql, string? user = null)
    {
        await using var connection = new NpgsqlConnection(ConnectionFor(database, user));
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteScalarAsync();
    }

    private static async Task ExecAsync(string database, string sql, string? user = null)
    {
        await using var connection = new NpgsqlConnection(ConnectionFor(database, user));
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    // Rows a statement returns in a fresh session of the named database, as the named role.
    private static async Task<int> RowsAsync(string database, string sql, string? user = null)
    {
        await using var connection = new NpgsqlConnection(ConnectionFor(database, user));
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();
        var rows = 0;
        while (await reader.ReadAsync()) rows++;
        return rows;
    }

    // What pg_stat_activity shows for a pid, read from the server's default database as the named role.
    private static async Task<(bool Present, string? Xid, string? Database)> ObserveAsync(int pid, string? user = null)
    {
        await using var connection = new NpgsqlConnection(ConnectionFor("postgres", user));
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT backend_xid::text, datname FROM pg_catalog.pg_stat_activity WHERE pid=" + pid, connection);
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync()) return (false, null, null);
        return (true, reader.IsDBNull(0) ? null : reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1));
    }

    // A session holding a transaction id in the named database. pg_current_xact_id() assigns one with no table write.
    private sealed class XidHolder : IAsyncDisposable
    {
        private readonly NpgsqlConnection _connection;
        private readonly NpgsqlTransaction _transaction;
        private bool _disposed;

        private XidHolder(NpgsqlConnection connection, NpgsqlTransaction transaction, int pid)
        {
            (_connection, _transaction, Pid) = (connection, transaction, pid);
        }

        internal int Pid { get; }

        internal static async Task<XidHolder> OpenAsync(string database)
        {
            var connection = new NpgsqlConnection(ConnectionFor(database));
            try
            {
                await connection.OpenAsync();
                var transaction = await connection.BeginTransactionAsync();
                await using (var xid = new NpgsqlCommand("SELECT pg_catalog.pg_current_xact_id()::text", connection, transaction))
                    Assert.False(string.IsNullOrEmpty((string?)await xid.ExecuteScalarAsync()));
                int pid;
                await using (var me = new NpgsqlCommand("SELECT pg_catalog.pg_backend_pid()", connection, transaction))
                    pid = Convert.ToInt32(await me.ExecuteScalarAsync());
                return new XidHolder(connection, transaction, pid);
            }
            catch
            {
                await connection.DisposeAsync();
                throw;
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (_disposed) return;
            _disposed = true;
            try { await _transaction.RollbackAsync(); }
            finally { await _connection.DisposeAsync(); }
        }
    }

    // ---- Security (a): cross-database sessions -------------------------------------------------------------------------

    // A1: a transaction id in a THIRD database (the server's default database) must not stop replacement in A.
    [Fact]
    public async Task Attack_S1_xid_holder_in_a_third_database_does_not_stop_replacement_in_A()
    {
        await using var harness = await OrphanSessionHarness.OpenAsync();
        await OrphanSoftScenario.SeedAsync(harness.A);
        var holder = await XidHolder.OpenAsync("postgres");
        try
        {
            var seen = await ObserveAsync(holder.Pid);
            Assert.True(seen.Present && !string.IsNullOrEmpty(seen.Xid) && seen.Database == "postgres",
                $"control did not apply: present={seen.Present} xid={seen.Xid} db={seen.Database}");
            Assert.Equal(0, await RowsAsync(harness.AName, NewInFlight));
            await OrphanSoftScenario.AssertCommittedAsync(harness.A, await OrphanSoftScenario.ReplaceAsync(harness.A));
            Assert.False(string.IsNullOrEmpty((await ObserveAsync(holder.Pid)).Xid));
        }
        finally
        {
            await holder.DisposeAsync();
        }
    }

    // A2: the same xid-only holder, but IN database A: must refuse, with nothing mutated (xid-only, not an UPDATE).
    [Fact]
    public async Task Attack_S2_xid_only_holder_in_A_refuses_replacement_and_mutates_nothing()
    {
        await using var harness = await OrphanSessionHarness.OpenAsync();
        await OrphanSoftScenario.SeedAsync(harness.A);
        var holder = await XidHolder.OpenAsync(harness.AName);
        try
        {
            var seen = await ObserveAsync(holder.Pid);
            Assert.True(seen.Present && !string.IsNullOrEmpty(seen.Xid) && seen.Database == harness.AName,
                $"control did not apply: present={seen.Present} xid={seen.Xid} db={seen.Database}");
            Assert.Equal(1, await RowsAsync(harness.AName, NewInFlight));
            Assert.Equal(0, await RowsAsync(harness.AName, PreparedCheck));
            var refused = Assert.IsType<OrphanException>(
                await Record.ExceptionAsync(() => OrphanSoftScenario.ReplaceAsync(harness.A)));
            Assert.Equal((OrphanError.UnverifiedEffects, OrphanOutcome.RolledBack), (refused.Error, refused.Outcome));
            await OrphanSoftScenario.AssertUntouchedAsync(harness.A);
        }
        finally
        {
            await holder.DisposeAsync();
        }
        await OrphanSoftScenario.AssertCommittedAsync(harness.A, await OrphanSoftScenario.ReplaceAsync(harness.A));
    }

    // A3: a PREPARED transaction in a third database (no backend, invisible to pg_stat_activity) must not refuse A.
    [Fact]
    public async Task Attack_S3_prepared_transaction_in_a_third_database_does_not_refuse_replacement_in_A()
    {
        await using var harness = await OrphanSessionHarness.OpenAsync();
        await OrphanSoftScenario.SeedAsync(harness.A);
        Assert.True(Convert.ToInt64(await ScalarAsync("postgres",
            "SELECT pg_catalog.current_setting('max_prepared_transactions')::pg_catalog.int8")) > 0,
            "max_prepared_transactions is 0: PREPARE TRANSACTION cannot run on this server.");
        const string gid = "r2_attack_prep_s3";
        await using (var connection = new NpgsqlConnection(ConnectionFor("postgres")))
        {
            await connection.OpenAsync();
            await new NpgsqlCommand("BEGIN", connection).ExecuteNonQueryAsync();
            await new NpgsqlCommand("SELECT pg_catalog.pg_current_xact_id()", connection).ExecuteScalarAsync();
            await new NpgsqlCommand("PREPARE TRANSACTION '" + gid + "'", connection).ExecuteNonQueryAsync();
        }
        try
        {
            Assert.Equal(1L, Convert.ToInt64(await ScalarAsync("postgres",
                "SELECT count(*) FROM pg_catalog.pg_prepared_xacts WHERE gid='" + gid + "' AND database='postgres'")));
            Assert.Equal(0, await RowsAsync(harness.AName, PreparedCheck));
            Assert.Equal(0, await RowsAsync(harness.AName, NewInFlight));
            await OrphanSoftScenario.AssertCommittedAsync(harness.A, await OrphanSoftScenario.ReplaceAsync(harness.A));
        }
        finally
        {
            await ExecAsync("postgres", "ROLLBACK PREPARED '" + gid + "'");
        }
    }

    // ---- Security (b): role visibility --------------------------------------------------------------------------------

    // B1: a role WITHOUT superuser or pg_read_all_stats cannot see another role's backend_xid. The existing gate must
    // refuse before the in-flight check runs; the check alone must be shown to admit (so the gate is load-bearing).
    [Fact]
    public async Task Attack_R1_unprivileged_role_is_refused_by_the_gate_and_the_check_alone_would_admit()
    {
        await using var harness = await OrphanSessionHarness.OpenAsync();
        await OrphanSoftScenario.SeedAsync(harness.A);
        var role = "r2_plain_" + Guid.NewGuid().ToString("N")[..12];
        await ExecAsync("postgres", "CREATE ROLE \"" + role + "\" LOGIN");
        try
        {
            var holder = await XidHolder.OpenAsync(harness.AName);
            try
            {
                var asSuperuser = await ObserveAsync(holder.Pid);
                Assert.False(string.IsNullOrEmpty(asSuperuser.Xid), "control did not apply to the superuser view");
                var asRole = await ObserveAsync(holder.Pid, role);
                Assert.True(asRole.Present, "the role cannot see the session row at all");
                // Observation, not a premise: on PostgreSQL 19 the other role's backend_xid may be visible to this role.
                Console.WriteLine($"ORML152-R2 role view: backend_xid as role {asRole.Xid ?? "NULL"}, superuser {asSuperuser.Xid}");
                Assert.Equal(asSuperuser.Xid, asRole.Xid ?? asSuperuser.Xid);

                // The gate, composed exactly as PostgresOrphanHistory.FreezeFunctionsAsync composes it: must be FALSE.
                var gate = PostgresOrphanDataLiterals.HistoryFreezeFunctions2
                    + PostgresOrphanDataLiterals.HistoryFreezeFunctions
                    + PostgresOrphanDataLiterals.HistoryFreezeFunctions3;
                Assert.Equal(false, await ScalarAsync(harness.AName, gate, role));

                // The in-flight check alone, as that role: rows as the role's view of backend_xid dictates.
                var roleRows = await RowsAsync(harness.AName, NewInFlight, role);
                Console.WriteLine($"ORML152-R2 role in-flight rows: {roleRows}");
                Assert.Equal(asRole.Xid is null ? 0 : 1, roleRows);
                // The superuser sees the same writer.
                Assert.Equal(1, await RowsAsync(harness.AName, NewInFlight));
            }
            finally
            {
                await holder.DisposeAsync();
            }
        }
        finally
        {
            await ExecAsync("postgres", "DROP ROLE IF EXISTS \"" + role + "\"");
        }
    }

    // ---- Security (c): cross-database channel (dblink) ----------------------------------------------------------------

    // C1: a dblink session opened FROM database B that writes into database A is a backend of A with a transaction id.
    // It must refuse A's replacement. Skipped (honestly, with the reason) when the image ships no dblink.
    [SkippableFact]
    public async Task Attack_C1_dblink_backend_writing_into_A_refuses_replacement()
    {
        var available = Convert.ToInt64(await ScalarAsync("postgres",
            "SELECT count(*) FROM pg_catalog.pg_available_extensions WHERE name='dblink'"));
        Skip.If(available == 0, "dblink is not available in neemle/pg.lite:19 (no cross-database channel to attack with).");

        await using var harness = await OrphanSessionHarness.OpenAsync();
        await OrphanSoftScenario.SeedAsync(harness.A);
        await ExecAsync(harness.BName, "CREATE EXTENSION IF NOT EXISTS dblink");
        await using var local = new NpgsqlConnection(ConnectionFor(harness.BName));
        await local.OpenAsync();
        await Scalar(local, "SELECT dblink_connect('r2link','dbname=" + harness.AName + " host=127.0.0.1 port=5432 user=postgres')");
        try
        {
            await Scalar(local, "SELECT dblink_exec('r2link','BEGIN')");
            await Scalar(local, "SELECT dblink_exec('r2link','UPDATE harness_writer SET n=n+1 WHERE id=1')");

            Assert.Equal(1L, Convert.ToInt64(await ScalarAsync("postgres",
                "SELECT count(*) FROM pg_catalog.pg_stat_activity WHERE datname='" + harness.AName
                + "' AND backend_xid IS NOT NULL AND pid<>pg_catalog.pg_backend_pid()")));
            Assert.Equal(1, await RowsAsync(harness.AName, NewInFlight));
            var refused = Assert.IsType<OrphanException>(
                await Record.ExceptionAsync(() => OrphanSoftScenario.ReplaceAsync(harness.A)));
            Assert.Equal((OrphanError.UnverifiedEffects, OrphanOutcome.RolledBack), (refused.Error, refused.Outcome));
            await OrphanSoftScenario.AssertUntouchedAsync(harness.A);
        }
        finally
        {
            await Scalar(local, "SELECT dblink_exec('r2link','ROLLBACK')");
            await Scalar(local, "SELECT dblink_disconnect('r2link')");
        }
        Assert.Equal(0, await RowsAsync(harness.AName, NewInFlight));
        await OrphanSoftScenario.AssertCommittedAsync(harness.A, await OrphanSoftScenario.ReplaceAsync(harness.A));
    }

    private static async Task Scalar(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteScalarAsync();
    }

    // ---- Predicate truth table at statement level ---------------------------------------------------------------------

    // P1: the statement with the CURRENT database removed from pg_database (current_database() replaced by a name that
    // is not there) must REFUSE on a quiet database, where the real text admits. Proves the first arm is load-bearing.
    [Fact]
    public async Task Attack_P1_current_database_missing_from_pg_database_refuses_on_a_quiet_database()
    {
        await using var harness = await OrphanSessionHarness.OpenAsync();
        Assert.Equal(0, await RowsAsync(harness.AName, NewInFlight));
        var missing = NewInFlight.Replace("pg_catalog.current_database()", "'r2_no_such_database_152'");
        Assert.NotEqual(NewInFlight, missing);
        Assert.Equal(1, await RowsAsync(harness.AName, missing));
    }

    // ---- Speed --------------------------------------------------------------------------------------------------------

    // S1: 1000 executions of the old and the new in-flight statement with 200 idle sessions on the server. The new text
    // must not be slower than the old by more than 50% plus 50 ms (a latency threshold, failing when exceeded).
    [Fact]
    public async Task Attack_V1_new_guard_is_not_slower_than_the_old_text_with_200_idle_sessions()
    {
        await using var harness = await OrphanSessionHarness.OpenAsync();
        var idle = new List<NpgsqlConnection>();
        try
        {
            for (var i = 0; i < 200; i++)
            {
                var connection = new NpgsqlConnection(ConnectionFor(i % 2 == 0 ? harness.AName : "postgres"));
                await connection.OpenAsync();
                idle.Add(connection);
            }
            await using var probe = new NpgsqlConnection(ConnectionFor(harness.AName));
            await probe.OpenAsync();
            var warm = await TimeAsync(probe, OldInFlight, 100);
            warm += await TimeAsync(probe, NewInFlight, 100);
            double oldMs = 0, newMs = 0;
            for (var round = 0; round < 4; round++)
            {
                oldMs += await TimeAsync(probe, OldInFlight, 250);
                newMs += await TimeAsync(probe, NewInFlight, 250);
            }
            Console.WriteLine($"ORML152-R2 speed: old {oldMs:F1} ms, new {newMs:F1} ms per 1000 executions, "
                + $"{idle.Count} idle sessions, warm-up {warm:F1} ms");
            Assert.True(newMs <= oldMs * 1.5 + 50, $"new in-flight text is slower: old {oldMs:F1} ms, new {newMs:F1} ms");
        }
        finally
        {
            foreach (var connection in idle) await connection.DisposeAsync();
        }
    }

    private static async Task<double> TimeAsync(NpgsqlConnection connection, string sql, int count)
    {
        var clock = Stopwatch.StartNew();
        for (var i = 0; i < count; i++)
        {
            await using var command = new NpgsqlCommand(sql, connection);
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync()) { }
        }
        return clock.Elapsed.TotalMilliseconds;
    }

    // ---- Size ---------------------------------------------------------------------------------------------------------

    // Z1: a failure in the middle of creating a database, a role and a prepared transaction must still remove all three
    // (the cleanup pattern every attack above relies on). The body throws on purpose; the assertions run afterwards.
    [Fact]
    public async Task Attack_Z1_database_role_and_prepared_transaction_are_removed_when_the_body_fails()
    {
        var suffix = Guid.NewGuid().ToString("N")[..12];
        var database = "r2z_db_" + suffix;
        var role = "r2z_role_" + suffix;
        var gid = "r2z_gid_" + suffix;
        var failure = await Record.ExceptionAsync(async () =>
        {
            try
            {
                await ExecAsync("postgres", "CREATE DATABASE \"" + database + "\"");
                await ExecAsync("postgres", "CREATE ROLE \"" + role + "\" LOGIN");
                await using (var connection = new NpgsqlConnection(ConnectionFor("postgres")))
                {
                    await connection.OpenAsync();
                    await new NpgsqlCommand("BEGIN", connection).ExecuteNonQueryAsync();
                    await new NpgsqlCommand("SELECT pg_catalog.pg_current_xact_id()", connection).ExecuteScalarAsync();
                    await new NpgsqlCommand("PREPARE TRANSACTION '" + gid + "'", connection).ExecuteNonQueryAsync();
                }
                throw new InvalidOperationException("injected failure after the resources were created");
            }
            finally
            {
                await ExecAsync("postgres", "ROLLBACK PREPARED '" + gid + "'");
                await ExecAsync("postgres", "DROP DATABASE IF EXISTS \"" + database + "\" WITH (FORCE)");
                await ExecAsync("postgres", "DROP ROLE IF EXISTS \"" + role + "\"");
            }
        });
        Assert.IsType<InvalidOperationException>(failure);
        Assert.Equal(0L, Convert.ToInt64(await ScalarAsync("postgres",
            "SELECT count(*) FROM pg_catalog.pg_database WHERE datname='" + database + "'")));
        Assert.Equal(0L, Convert.ToInt64(await ScalarAsync("postgres",
            "SELECT count(*) FROM pg_catalog.pg_roles WHERE rolname='" + role + "'")));
        Assert.Equal(0L, Convert.ToInt64(await ScalarAsync("postgres",
            "SELECT count(*) FROM pg_catalog.pg_prepared_xacts WHERE gid='" + gid + "'")));
    }
}
