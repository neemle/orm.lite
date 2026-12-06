using System.Data.Common;
using System.Globalization;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.Decimals;

// ORML-527: the SQL the Integration classes of the decimal aggregates send to a real SQLite engine, one statement per
// list
// of texts. The list is a VALUES list of bound parameters, in that order; no value at all is a list with no row. The
// functions are the ones the provider registers on every connection of its data source (SqliteDecimal.Register).
internal static class SqliteDecimalSql
{
    internal static async Task<(OrmContext Db, SqliteFiles Files)> OpenDatabaseAsync()
    {
        SqliteProviderFactory.Register();
        var files = new SqliteFiles();
        var db = await OrmLite.OpenAsync(new OrmLiteOptions { Provider = "sqlite", Path = files.Path("agg.db") });
        return (db, files);
    }

    // The one connection of a SQLite database is taken by the raw connection: a test that also runs statements through
    // the context (migrations, typed reads) opens the database alone with OpenDatabaseAsync.
    internal static async Task<(OrmContext Db, SqliteFiles Files, DbConnection Connection)> OpenAsync()
    {
        var (db, files) = await OpenDatabaseAsync();
        return (db, files, await db.DataSource.OpenConnectionAsync());
    }

    internal static string RowsOf(int count)
    {
        if (count == 0) return "(SELECT NULL AS column1 WHERE 0)";
        return "(VALUES " + string.Join(", ", Enumerable.Range(0, count).Select(i => "(@p" + i + ")")) + ")";
    }

    internal static DbCommand Command(DbConnection connection, string sql, string?[] values)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        for (var i = 0; i < values.Length; i++)
            command.Parameters.Add(new SqliteParameter("@p" + i, values[i] ?? (object)DBNull.Value));
        return command;
    }

    internal static async Task<string?> SumAsync(DbConnection connection, string?[] values)
    {
        await using var command = Command(
            connection, "SELECT orm_decimal_sum(column1) FROM " + RowsOf(values.Length), values);
        return await command.ExecuteScalarAsync() as string;
    }

    internal static async Task<string?> AverageAsync(DbConnection connection, string?[] values, long places)
    {
        var scale = places.ToString(CultureInfo.InvariantCulture);
        await using var command = Command(
            connection, $"SELECT orm_decimal_average(column1, {scale}) FROM " + RowsOf(values.Length), values);
        return await command.ExecuteScalarAsync() as string;
    }
}
