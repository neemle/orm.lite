using Npgsql;
using Xunit;

namespace Neemle.OrmLite.Tests.Orphans;

// ORML-152: concurrent PostgreSQL sessions for the in-flight check tests, built once for the two-database proof, the
// same-database control and the prepared-transaction pair. A is the usual history-backed attack database; B is a second
// database on the same server. Each carries the harness_writer table a held-open writer updates. The monitoring read
// looks at pg_stat_activity from a third session, and its assertion FAILS (never skips) when the writer shows no
// transaction id or another database, so no test passes on a control that never applied. The role precheck is the one
// the history guard needs (superuser or pg_read_all_stats, and UPDATE/DELETE/TRUNCATE on the seven catalogs); a role
// without it fails the test instead of letting a permissions refusal pass for the defect under test. Disposal ends a
// prepared transaction of either database first, because a database with one cannot be dropped.
internal sealed class OrphanSessionHarness : IAsyncDisposable
{
    private readonly string _server;
    private readonly NpgsqlDataSource _admin;

    private OrphanSessionHarness(string server, OrphanAttackDatabase a, string aName, string bName)
    {
        (_server, A, AName, BName) = (server, a, aName, bName);
        _admin = NpgsqlDataSource.Create(server);
    }

    internal OrphanAttackDatabase A { get; }
    internal string AName { get; }
    internal string BName { get; }
    internal string Server => _server;

    internal static async Task<OrphanSessionHarness> OpenAsync()
    {
        var a = await OrphanAttackDatabase.OpenAsync("postgres");
        var server = Environment.GetEnvironmentVariable("ORMLITE_TEST_POSTGRES")!;
        var harness = new OrphanSessionHarness(server, a,
            Convert.ToString(await a.ScalarAsync("SELECT pg_catalog.current_database()"))!,
            "other152_" + Guid.NewGuid().ToString("N"));
        try
        {
            await harness.ExecuteAsync(harness.AName, WriterTable);
            await harness.ExecuteAsync(null, "CREATE DATABASE \"" + harness.BName + "\"");
            await harness.ExecuteAsync(harness.BName, WriterTable);
            await harness.RequireGuardRoleAsync();
            return harness;
        }
        catch
        {
            await harness.DisposeAsync();
            throw;
        }
    }

    private const string WriterTable =
        "CREATE TABLE " + OrphanHeldWriter.Table + "(id integer PRIMARY KEY,n integer NOT NULL); "
        + "INSERT INTO " + OrphanHeldWriter.Table + " VALUES(1,0)";

    internal Task<OrphanHeldWriter> OpenWriterAsync(string database, bool write = true) =>
        OrphanHeldWriter.OpenAsync(_server, database, write);

    // What pg_stat_activity shows for the session: its transaction id and its database, or null when it is not there.
    internal async Task<(string? Xid, string? Database)?> ObserveAsync(OrphanHeldWriter writer)
    {
        await using var command = _admin.CreateCommand(
            "SELECT backend_xid::pg_catalog.text,datname FROM pg_catalog.pg_stat_activity WHERE pid=$1");
        command.Parameters.AddWithValue(writer.Pid);
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync()) return null;
        return (reader.IsDBNull(0) ? null : reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1));
    }

    // The precondition of every consumer: the writer is in the named database and holds a transaction id.
    internal async Task AssertHoldingAsync(OrphanHeldWriter writer, string database)
    {
        var seen = await ObserveAsync(writer);
        Assert.True(seen is not null, "The writer session is not in pg_stat_activity.");
        Assert.False(string.IsNullOrEmpty(seen!.Value.Xid),
            "The writer holds no transaction id (backend_xid is NULL): the control never applied.");
        Assert.Equal(database, seen.Value.Database);
    }

    internal async Task<long> CountAsync(string sql)
    {
        await using var command = _admin.CreateCommand(sql);
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    // PREPARE TRANSACTION is off at max_prepared_transactions=0, the PostgreSQL default; tests/compose.yaml turns it on.
    // A server without it fails the prepared-transaction test (it never skips), or that test would prove nothing.
    internal async Task RequirePreparedTransactionsAsync() =>
        Assert.True(await CountAsync("SELECT pg_catalog.current_setting('max_prepared_transactions')::pg_catalog.int8") > 0,
            "max_prepared_transactions is 0 on this server, so PREPARE TRANSACTION cannot run. tests/compose.yaml must "
            + "start the CI server with max_prepared_transactions=8 (ORML-152, the compose step of the test job).");

    // Prepared transactions of the two harness databases that are still there.
    internal Task<long> PreparedCountAsync() => CountAsync(
        "SELECT count(*) FROM pg_catalog.pg_prepared_xacts WHERE database IN ('" + AName + "','" + BName + "')");

    // The rows a statement returns when it runs in a session of its own in the named database: the check a guard
    // statement makes, shown apart from the refusal code, which many refusal sites share.
    internal async Task<int> RowsAsync(string database, string sql)
    {
        await using var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(_server)
            { Database = database, Pooling = false }.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();
        var rows = 0;
        while (await reader.ReadAsync()) rows++;
        return rows;
    }

    private async Task RequireGuardRoleAsync()
    {
        var permitted = Convert.ToBoolean(await A.ScalarAsync("""
            SELECT pg_catalog.bool_and(
                pg_catalog.has_table_privilege(c,'UPDATE,DELETE,TRUNCATE'))
                AND (
                    pg_catalog.current_setting('is_superuser')='on'
                    OR pg_catalog.pg_has_role(
                        current_user,'pg_read_all_stats','USAGE')
                )
            FROM pg_catalog.unnest(ARRAY[
                'pg_catalog.pg_proc',
                'pg_catalog.pg_language',
                'pg_catalog.pg_namespace',
                'pg_catalog.pg_class',
                'pg_catalog.pg_type',
                'pg_catalog.pg_operator',
                'pg_catalog.pg_cast'
            ]) c
            """));
        Assert.True(permitted, "The configured role cannot pass the history guard (superuser or pg_read_all_stats, "
            + "and UPDATE/DELETE/TRUNCATE on the seven catalogs); fix the test server instead of skipping.");
    }

    // A statement in the named database (null: the server's default database, for CREATE/DROP DATABASE).
    private async Task ExecuteAsync(string? database, string sql)
    {
        var text = database is null ? _server
            : new NpgsqlConnectionStringBuilder(_server) { Database = database, Pooling = false }.ConnectionString;
        await using var connection = new NpgsqlConnection(text);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    // ROLLBACK PREPARED has to run in the database of the transaction.
    internal async Task RollbackPreparedAsync(string database)
    {
        if (await CountAsync("SELECT count(*) FROM pg_catalog.pg_database WHERE datname='" + database + "'") == 0) return;
        var ids = new List<string>();
        var connectionString = new NpgsqlConnectionStringBuilder(_server) { Database = database, Pooling = false }
            .ConnectionString;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using (var list = new NpgsqlCommand(
            "SELECT gid FROM pg_catalog.pg_prepared_xacts WHERE database=pg_catalog.current_database()", connection))
        await using (var reader = await list.ExecuteReaderAsync())
            while (await reader.ReadAsync()) ids.Add(reader.GetString(0));
        foreach (var id in ids)
        {
            await using var end = new NpgsqlCommand("ROLLBACK PREPARED '" + id.Replace("'", "''") + "'", connection);
            await end.ExecuteNonQueryAsync();
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await RollbackPreparedAsync(AName);
            await RollbackPreparedAsync(BName);
        }
        finally
        {
            try
            {
                await ExecuteAsync(null, "DROP DATABASE IF EXISTS \"" + BName + "\" WITH (FORCE)");
            }
            finally
            {
                try { await A.DisposeAsync(); }
                finally { await _admin.DisposeAsync(); }
            }
        }
    }
}
