using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-441 on a real PostgreSQL: two tripwires that name a fact the library's documented guarantees rest on. When
// one of them stops failing the way it asserts, the matching documentation (docs/migrations.md) and the capability
// row (TypedJsonKeyIndex) have to be revisited; the test says what to do.
public sealed class PostgresLiteralTripwireTests
{
    private static async Task<PostgresException> RefusedAsync(string connectionString, string sql)
    {
        var error = await Record.ExceptionAsync(() => PostgresServer.ExecAsync(connectionString, sql));
        return Assert.IsType<PostgresException>(error);
    }

    // The typed JSON-key read the query layer writes is not an immutable expression, so the server refuses it as an
    // index expression. That is why a Number or Boolean JsonKeyOf index is refused by name
    // (Capability.TypedJsonKeyIndex).
    // When PostgreSQL makes pg_input_is_valid immutable this fails: raise the capability and rewrite the documentation.
    [SkippableFact(DisplayName =
        "ORML-441 AC1 the typed JSON-key read, written as an index expression, is refused as not immutable (42P17)")]
    public async Task The_typed_read_is_not_an_immutable_index_expression()
    {
        await using var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        await PostgresServer.ExecAsync(database, "CREATE TABLE docs (id bigint PRIMARY KEY, doc jsonb)");
        var key = new JsonKeyText(new ColumnRef("doc"), new StringLit("size"));

        foreach (var order in new[] { JsonValueOrder.Number, JsonValueOrder.Boolean })
        {
            var read = PostgresProvider.Instance.CreateSerializer().Fragment(new Comparable(key, order));

            var error = await RefusedAsync(database, "CREATE INDEX ix_typed ON docs ((" + read + "))");

            Assert.Equal("42P17", error.SqlState);
        }
    }

    // PostgreSQL 19 refuses standard_conforming_strings = off on every route, so on the CI engine the off behaviour of
    // the server lexer cannot be run and the guarantee is carried by the rendering pins
    // (PostgresBackslashLiteralRenderingTests). PostgreSQL 16 to 18, which docs/installation.md supports, still accept
    // the setting: there the test asserts that, so it holds on every supported server and no skip is needed. The real
    // on/off case runs on the PostgreSQL 18 server of tests/compose.yaml (postgres-18), in
    // PostgresStandardConformingStringsTests; this test stays on the main server and takes the branch its version has.
    [SkippableFact(DisplayName =
        "ORML-441 AC2 standard_conforming_strings off is refused with 0A000 on PostgreSQL 19 and accepted before it")]
    public async Task The_server_refuses_standard_conforming_strings_off_from_19()
    {
        await using var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();

        if (await ServerVersionAsync(database) >= 190000)
        {
            var set = await RefusedAsync(database, "SET standard_conforming_strings TO off");
            var local = await RefusedAsync(database, "BEGIN; SET LOCAL standard_conforming_strings TO off; COMMIT");

            Assert.Equal("0A000", set.SqlState);
            Assert.Equal("0A000", local.SqlState);
        }
        else
        {
            await using var connection = new NpgsqlConnection(database);
            await connection.OpenAsync();
            await using (var off = new NpgsqlCommand("SET standard_conforming_strings TO off", connection))
                await off.ExecuteNonQueryAsync();

            foreach (var text in new[] { "a\\b", "a\\b'c\\", "\\", "\\'" })
            {
                var literal = PostgresProvider.Instance.CreateSerializer().Fragment(new StringLit(text));
                await using var read = new NpgsqlCommand("SELECT length(" + literal + ")", connection);

                Assert.Equal(text.Length, (int)(await read.ExecuteScalarAsync())!);
            }
        }
    }

    private static async Task<int> ServerVersionAsync(string connectionString)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("SHOW server_version_num", connection);
        var text = (string)(await command.ExecuteScalarAsync())!;
        return int.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
    }
}
