using System.Data.Common;
using Neemle.OrmLite;
using Neemle.OrmLite.Nodes;

namespace OrmLiteDemo;

// Chapter 17k: a migration creates an index that covers only some rows, with typed conditions on its builder and no
// SQL text. The index below is unique on a slug among the notes that are not archived: a second live note with the same
// slug is refused by the database, while a second archived note with it is accepted. The same migration reverses by
// dropping the index, after which the second live note goes in. Both providers enforce the filter the same way.
internal static class PartialIndexDemo
{
    internal static async Task<bool> RunAsync(OrmContext db)
    {
        var token = Guid.NewGuid().ToString("N")[..8];
        var tableVersion = "9002_partial_table_" + token;
        var indexVersion = "9003_partial_index_" + token;
        var table = "partial_notes_" + token;
        var index = "uq_partial_live_" + token;

        var created = new MigrationBuilder(db.Provider).CreateTable(table, t => t
            .Column("id", ColumnType.Int64, false, true)
            .Column("slug", ColumnType.Text, false)
            .Column("archived_at", ColumnType.Text));
        var indexed = new MigrationBuilder(db.Provider)
            .CreateUniqueIndex(index, table, new[] { "slug" }, IndexCondition.Null("archived_at"));
        var tableMigration = MigrationContribution.Of(tableVersion, Reversibility.Reversible, created.Nodes);
        var indexMigration = MigrationContribution.Of(indexVersion, Reversibility.Reversible, indexed.Nodes);
        await db.MigrateAsync([tableMigration, indexMigration]);

        var first = await TryInsertAsync(db, table, 1, "welcome", null);
        var duplicateLive = await TryInsertAsync(db, table, 2, "welcome", null);
        var duplicateArchived = await TryInsertAsync(db, table, 3, "welcome", "2026-01-01");

        // The derived inverse is DropIndex: with the index gone the same duplicate is accepted.
        await MigrationRunner.RevertAsync(db.DataSource, db.Provider, indexMigration);
        var afterRevert = await TryInsertAsync(db, table, 4, "welcome", null);
        await MigrationRunner.RevertAsync(db.DataSource, db.Provider, tableMigration);
        var reverted = await RecordedAsync(db, indexVersion) == 0 && await RecordedAsync(db, tableVersion) == 0;

        var ok = first && !duplicateLive && duplicateArchived && afterRevert && reverted;
        Console.WriteLine(
            $"17k. partial index: a live note {first}, a second live note with its slug refused {!duplicateLive}, "
            + $"an archived note with its slug accepted {duplicateArchived}, accepted once the index is reverted {afterRevert}, "
            + $"reverted {reverted}: {(ok ? "ok" : "FAILED")}");
        return ok;
    }

    private static async Task<bool> TryInsertAsync(OrmContext db, string table, long id, string slug, string? archivedAt)
    {
        try
        {
            await ExecuteAsync(db, $"INSERT INTO {table} (id, slug, archived_at) VALUES ({id}, '{slug}', "
                + (archivedAt is null ? "NULL" : $"'{archivedAt}'") + ")");
            return true;
        }
        catch (DbException)
        {
            return false;
        }
    }

    private static async Task ExecuteAsync(OrmContext db, string sql)
    {
        await using var connection = await db.DataSource.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<long> RecordedAsync(OrmContext db, string version)
    {
        await using var connection = await db.DataSource.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT count(*) FROM schema_migrations WHERE version = '" + version + "'";
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }
}
