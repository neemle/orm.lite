using System.Data.Common;
using System.Globalization;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.Decimals;

internal static class SqliteDecimalSql
{
    internal static async Task<(OrmContext Db, SqliteFiles Files)> OpenDatabaseAsync()
    {
        SqliteProviderFactory.Register();
        var files = new SqliteFiles();
        var db = await OrmLite.OpenAsync(new OrmLiteOptions { Provider = "sqlite", Path = files.Path("agg.db") });
        return (db, files);
    }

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
