using Neemle.OrmLite;
using Neemle.OrmLite.Nodes;

namespace OrmLiteDemo;

// Chapter 17l: a migration renames a table, and another creates a sequence. The rename keeps the rows (read back under the
// new name) and its revert, the derived Down, renames the table back.
internal static class RenameAndSequencesDemo
{
    internal static async Task<bool> RunAsync(OrmContext db)
    {
        var token = Guid.NewGuid().ToString("N")[..8];
        var table = "rename_notes_" + token;
        var renamed = "renamed_notes_" + token;
        var sequence = "rename_seq_" + token;

        var created = new MigrationBuilder(db.Provider).CreateTable(table, t => t
            .Column("id", ColumnType.Int64, false, true)
            .Column("body", ColumnType.Text, false));
        var tableMigration = MigrationContribution.Of("9004_rename_table_" + token, Reversibility.Reversible, created.Nodes);
        await db.MigrateAsync([tableMigration]);
        await ExecuteAsync(db, $"INSERT INTO {table} (id, body) VALUES (1, 'first'), (2, 'second')");

        // The rename is one reversible operation: its Down is the rename the other way.
        var rename = MigrationContribution.Of(
            "9005_rename_" + token, Reversibility.Reversible, new MigrationBuilder(db.Provider).RenameTable(table, renamed).Nodes);
        await db.MigrateAsync([rename]);
        var underNewName = await ScalarAsync(db, $"SELECT count(*) FROM {renamed}");
        var oldNameGone = await TableCountAsync(db, table) == 0;
        await MigrationRunner.RevertAsync(db.DataSource, db.Provider, rename);
        var backUnderOldName = await ScalarAsync(db, $"SELECT count(*) FROM {table}");
        var renameOk = underNewName == 2 && oldNameGone && backUnderOldName == 2 && await TableCountAsync(db, renamed) == 0;
        await MigrationRunner.RevertAsync(db.DataSource, db.Provider, tableMigration);

        var sequenceOutcome = await SequenceAsync(db, token, sequence);
        var ok = renameOk && sequenceOutcome is not null;
        Console.WriteLine(
            $"17l. rename and sequences: the rows read back under the new name {underNewName == 2}, renamed back {backUnderOldName == 2}; "
            + $"sequence {sequenceOutcome ?? "FAILED"}: {(ok ? "ok" : "FAILED")}");
        return ok;
    }

    private static async Task<string?> SequenceAsync(OrmContext db, string token, string sequence)
    {
        var made = MigrationContribution.Of(
            "9006_sequence_" + token, Reversibility.Reversible,
            new MigrationBuilder(db.Provider).CreateSequence(sequence, 100, 10).Nodes);
        await db.MigrateAsync([made]);
        var first = await db.NextValueAsync(sequence);
        var batch = await db.NextValuesAsync(sequence, 2);
        await MigrationRunner.RevertAsync(db.DataSource, db.Provider, made);
        var dropped = await ScalarAsync(db, db.Provider.Id == "sqlite"
            ? $"SELECT count(*) FROM orm_sequences WHERE name = '{sequence}'"
            : $"SELECT count(*) FROM pg_class WHERE relkind = 'S' AND relname = '{sequence}'") == 0;
        return first == 100 && batch.SequenceEqual([110L, 120L]) && dropped ? "hands out 100, then 110 and 120, and drops" : null;
    }

    private static async Task<long> TableCountAsync(OrmContext db, string name) => await ScalarAsync(db, db.Provider.Id == "sqlite"
        ? $"SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name = '{name}'"
        : $"SELECT count(*) FROM pg_class WHERE relkind = 'r' AND relname = '{name}'");

    private static async Task ExecuteAsync(OrmContext db, string sql)
    {
        await using var connection = await db.DataSource.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<long> ScalarAsync(OrmContext db, string sql)
    {
        await using var connection = await db.DataSource.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }
}
