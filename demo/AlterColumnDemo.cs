using System.Data.Common;
using System.Globalization;
using Neemle.OrmLite;
using Neemle.OrmLite.Nodes;

namespace OrmLiteDemo;

// Chapter 17r: a migration changes a column of a table that already holds rows, with the typed builder and no SQL text.
// The quantity column is widened and given a default and a not-null rule; the rows keep their values, and a row inserted
// without the column takes the default. A not-null rule over a column that holds a NULL is refused by the database and
// leaves the table as it was, and a type change that the two providers would not store alike is refused by name before
// any statement runs. PostgreSQL does the change with one statement; SQLite rebuilds the table, and both end the same.
internal static class AlterColumnDemo
{
    internal static async Task<bool> RunAsync(OrmContext db)
    {
        var token = Guid.NewGuid().ToString("N")[..8];
        var table = "stock_" + token;
        var create = MigrationContribution.Of(
            "9004_stock_table_" + token, Reversibility.Irreversible,
            new MigrationBuilder(db.Provider)
                .CreateTable(table, t => t
                    .Column("id", ColumnType.Int64, false, true)
                    .Column("qty", ColumnType.Int32)
                    .Column("note", ColumnType.Text))
                .InsertData(table, ["id", "qty", "note"], [1L, 3, "kept"], [2L, null, "unset"])
                .Nodes);

        await db.MigrateAsync([create]);
        var widen = MigrationContribution.Of(
            "9005_stock_widen_" + token, Reversibility.Irreversible,
            new MigrationBuilder(db.Provider)
                .AlterColumn(table, "qty", c => c.ChangeType(ColumnType.Int32, ColumnType.Int64).SetDefault(0))
                .Nodes);
        await db.MigrateAsync([widen]);
        await ExecuteAsync(db, $"INSERT INTO {table} (id, note) VALUES (3, 'default')");
        var kept = await ReadAsync(db, $"SELECT qty FROM {table} WHERE id = 1") == 3;
        var defaulted = await ReadAsync(db, $"SELECT qty FROM {table} WHERE id = 3") == 0;

        // Row 2 holds a NULL, so the rule is refused by the database and nothing changes.
        var strict = MigrationContribution.Of(
            "9006_stock_not_null_" + token, Reversibility.Irreversible,
            new MigrationBuilder(db.Provider).AlterColumn(table, "qty", c => c.SetNotNull()).Nodes);
        var refusedByDatabase = false;
        try
        {
            await db.MigrateAsync([strict]);
        }
        catch (DbException)
        {
            refusedByDatabase = true;
        }
        var unchanged = await RecordedAsync(db, strict.Version) == 0 && await ReadAsync(db, $"SELECT count(*) FROM {table}") == 3;

        // No standard cast keeps the same value on both providers, so the change is refused by name, before any statement.
        var refusedByName = false;
        try
        {
            await MigrationRunner.ApplyAsync(
                db.DataSource, db.Provider, new MigrationBuilder(db.Provider)
                    .AlterColumn(table, "qty", c => c.ChangeType(ColumnType.Int64, ColumnType.Int32)).Nodes);
        }
        catch (NotSupportedException refusal) when (refusal.Message.Contains("qty", StringComparison.Ordinal))
        {
            refusedByName = true;
        }

        var ok = kept && defaulted && refusedByDatabase && unchanged && refusedByName;
        Console.WriteLine(
            $"17r. alter column: rows kept {kept}, the new default taken {defaulted}, a not-null rule over a NULL refused {refusedByDatabase} "
            + $"and nothing changed {unchanged}, a conversion with no common cast refused by name {refusedByName}: {(ok ? "ok" : "FAILED")}");
        return ok;
    }

    private static async Task ExecuteAsync(OrmContext db, string sql)
    {
        await using var connection = await db.DataSource.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<long> ReadAsync(OrmContext db, string sql)
    {
        await using var connection = await db.DataSource.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(await command.ExecuteScalarAsync(), CultureInfo.InvariantCulture);
    }

    private static Task<long> RecordedAsync(OrmContext db, string version) =>
        ReadAsync(db, "SELECT count(*) FROM schema_migrations WHERE version = '" + version + "'");
}
