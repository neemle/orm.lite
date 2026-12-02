using Neemle.OrmLite.Postgres;
using Npgsql;
using Xunit;

namespace Neemle.OrmLite.Tests.Orphans;

// ORML-152: the in-flight check of history-backed SoftDelete on PostgreSQL looks only at the current database and
// refuses on every unprovable row. This class runs the guard's OWN text (PostgresOrphanDataLiterals) on a real server:
// the predicate fragment over a synthetic row set (the truth table, NULL datid and a NULL current oid included) and the
// whole statement on a quiet database. Server-only: every test skips without ORMLITE_TEST_POSTGRES, and the class is
// listed in tests/skip-witness.txt so an unusable server fails the skip gate. It lives in tests/Tests because only this
// project reaches the internal literals and a server (recorded exception to docs/development.md "add nothing to
// tests/Tests"; the Orphans slice migrates with ORML-161).
[Collection("Graph")]
public sealed class OrphanInFlightPredicateTests
{
    // The oid of a database other than the current one (template1 is on every server and is never the test database).
    private const string Other =
        "(SELECT d.oid FROM pg_catalog.pg_database d WHERE d.datname<>pg_catalog.current_database() ORDER BY d.oid LIMIT 1)";

    private static string Server()
    {
        var server = Environment.GetEnvironmentVariable("ORMLITE_TEST_POSTGRES");
        Skip.If(string.IsNullOrWhiteSpace(server), "ORMLITE_TEST_POSTGRES is not configured.");
        return server!;
    }

    // Six synthetic sessions: another database, this database and no database, each with and without a transaction id.
    private static string Sessions(string fragment) =>
        "SELECT a.name FROM (VALUES "
        + "('other-xid'," + Other + ",'7'::pg_catalog.xid),"
        + "('same-xid'," + PostgresOrphanDataLiterals.HistoryCurrentDatabaseOid + ",'7'::pg_catalog.xid),"
        + "('nodb-xid',NULL::pg_catalog.oid,'7'::pg_catalog.xid),"
        + "('other-idle'," + Other + ",NULL::pg_catalog.xid),"
        + "('same-idle'," + PostgresOrphanDataLiterals.HistoryCurrentDatabaseOid + ",NULL::pg_catalog.xid),"
        + "('nodb-idle',NULL::pg_catalog.oid,NULL::pg_catalog.xid)"
        + ") AS a(name,datid,backend_xid) WHERE " + fragment + " ORDER BY a.name";

    private static async Task<string[]> Names(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();
        var names = new List<string>();
        while (await reader.ReadAsync()) names.Add(reader.GetValue(0).ToString()!);
        return names.ToArray();
    }

    // A database of its own, so no other test's session is in it.
    private static async Task<(NpgsqlConnection Connection, Func<Task> Drop)> Fresh(string server)
    {
        var name = "inflight152_" + Guid.NewGuid().ToString("N");
        await using var admin = NpgsqlDataSource.Create(server);
        await using (var create = admin.CreateCommand("CREATE DATABASE \"" + name + "\""))
            await create.ExecuteNonQueryAsync();
        var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(server)
            { Database = name, Pooling = false }.ConnectionString);
        try { await connection.OpenAsync(); }
        catch { await DropAsync(server, name); throw; }
        return (connection, async () =>
        {
            await connection.DisposeAsync();
            await DropAsync(server, name);
        });
    }

    private static async Task DropAsync(string server, string name)
    {
        await using var admin = NpgsqlDataSource.Create(server);
        await using var drop = admin.CreateCommand("DROP DATABASE \"" + name + "\" WITH (FORCE)");
        await drop.ExecuteNonQueryAsync();
    }

    [SkippableFact]
    public async Task Only_a_session_with_a_transaction_id_that_is_not_provably_in_another_database_refuses()
    {
        var (connection, drop) = await Fresh(Server());
        try
        {
            var refused = await Names(connection, Sessions(PostgresOrphanDataLiterals.HistorySessionWritingHere));
            // other-xid is admitted; same-xid and nodb-xid (NULL datid) refuse; no row without a transaction id refuses.
            Assert.Equal(["nodb-xid", "same-xid"], refused);
        }
        finally { await drop(); }
    }

    [SkippableFact]
    public async Task A_current_database_oid_that_is_NULL_makes_every_session_with_a_transaction_id_refuse()
    {
        var (connection, drop) = await Fresh(Server());
        try
        {
            var fragment = PostgresOrphanDataLiterals.HistorySessionWritingHere.Replace(
                PostgresOrphanDataLiterals.HistoryCurrentDatabaseOid, "NULL::pg_catalog.oid", StringComparison.Ordinal);
            Assert.NotEqual(PostgresOrphanDataLiterals.HistorySessionWritingHere, fragment);
            Assert.Equal(["nodb-xid", "other-xid", "same-xid"], await Names(connection, Sessions(fragment)));
        }
        finally { await drop(); }
    }

    [SkippableFact]
    public async Task The_statement_is_composed_from_that_fragment_and_returns_no_row_on_a_quiet_database()
    {
        var (connection, drop) = await Fresh(Server());
        try
        {
            var statement = PostgresOrphanDataLiterals.HistoryRefuseInFlightCatalogWrites2;
            Assert.Contains(PostgresOrphanDataLiterals.HistorySessionWritingHere, statement, StringComparison.Ordinal);
            Assert.Empty(await Names(connection, statement));
        }
        finally { await drop(); }
    }

    [SkippableFact]
    public async Task The_statement_refuses_when_the_current_database_cannot_be_found_in_pg_database()
    {
        var (connection, drop) = await Fresh(Server());
        try
        {
            var statement = PostgresOrphanDataLiterals.HistoryRefuseInFlightCatalogWrites2.Replace(
                "pg_catalog.current_database()", "'no_such_database'", StringComparison.Ordinal);
            Assert.NotEqual(PostgresOrphanDataLiterals.HistoryRefuseInFlightCatalogWrites2, statement);
            Assert.Single(await Names(connection, statement));
        }
        finally { await drop(); }
    }
}
