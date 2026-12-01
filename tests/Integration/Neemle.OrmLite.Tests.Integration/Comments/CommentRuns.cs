using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.Comments;

// What the comment tests of both engines share: a migration of nodes, a run of migrations against a PostgreSQL database,
// and the comment read back twice, through the library's catalog and through a catalog function of the server itself.
internal static class CommentRuns
{
    internal static MigrationContribution Migration(string version, params Node[] nodes) =>
        MigrationContribution.Of(version, Reversibility.Reversible, nodes);

    internal static MigrationContribution Migration(string version, Action<MigrationBuilder> up)
    {
        var builder = new MigrationBuilder(PostgresProvider.Instance);
        up(builder);
        return Migration(version, [.. builder.Nodes]);
    }

    internal static async Task RunAsync(string database, params MigrationContribution[] all)
    {
        await using var source = NpgsqlDataSource.Create(database);
        await MigrationRunner.RunAsync(source, PostgresProvider.Instance, all);
    }

    internal static async Task RevertAsync(string database, MigrationContribution migration)
    {
        await using var source = NpgsqlDataSource.Create(database);
        await MigrationRunner.RevertAsync(source, PostgresProvider.Instance, migration);
    }

    internal static async Task<string?> TableAsync(string database, string table)
    {
        await using var connection = new NpgsqlConnection(database);
        await connection.OpenAsync();
        return await PostgresProvider.Instance.CreateCatalog(connection).TableCommentAsync(table);
    }

    internal static async Task<string?> ColumnAsync(string database, string table, string column)
    {
        await using var connection = new NpgsqlConnection(database);
        await connection.OpenAsync();
        return await PostgresProvider.Instance.CreateCatalog(connection).ColumnCommentAsync(table, column);
    }

    // The server's own answer, with the table named as a quoted identifier, independent of the library's catalog.
    internal static async Task<string?> ServerTableAsync(string database, string quotedTable)
    {
        await using var connection = new NpgsqlConnection(database);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT obj_description(@t::regclass, 'pg_class')", connection);
        command.Parameters.AddWithValue("t", quotedTable);
        return await command.ExecuteScalarAsync() is string text ? text : null;
    }

    internal static async Task<string?> ServerColumnAsync(string database, string quotedTable, string column)
    {
        await using var connection = new NpgsqlConnection(database);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT col_description(@t::regclass, a.attnum) FROM pg_attribute a WHERE a.attrelid = @t::regclass AND a.attname = @c", connection);
        command.Parameters.AddWithValue("t", quotedTable);
        command.Parameters.AddWithValue("c", column);
        return await command.ExecuteScalarAsync() is string text ? text : null;
    }

    internal static async Task<long> CountAsync(string database, string sql)
    {
        await using var connection = new NpgsqlConnection(database);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return Convert.ToInt64(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
    }

    internal static DbConnection Unused() => throw new InvalidOperationException("no connection is wanted here");
}
