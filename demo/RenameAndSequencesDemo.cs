using Neemle.OrmLite;
using Neemle.OrmLite.Nodes;

namespace OrmLiteDemo;

// Chapter 17m: a migration renames a table, and another creates a sequence. The rename keeps the rows (read back under the
// new name) and its revert, the derived Down, renames the table back. A sequence is a PostgreSQL object: there it is created
// with a start and a step and read back with the server's own nextval, through this demo's connection (the library has no
// reader for it), and the revert drops it. SQLite has no sequence and refuses the migration by name, before anything runs.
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
            $"17m. rename and sequences: the rows read back under the new name {underNewName == 2}, renamed back {backUnderOldName == 2}; "
            + $"sequence {sequenceOutcome ?? "FAILED"}: {(ok ? "ok" : "FAILED")}");
        return ok;
    }

    // PostgreSQL: the sequence hands out its start and then steps by its increment, and the revert drops it. SQLite: the
    // migration is refused by name and the sequence is never made. Returns what happened, or null when it was not as expected.
    private static async Task<string?> SequenceAsync(OrmContext db, string token, string sequence)
    {
        // The node itself, not MigrationBuilder.CreateSequence: this project names both providers in OrmLiteProviders, and the
        // build refuses a call of that member for SQLite (ORMLITE016). A project that targets PostgreSQL alone calls it.
        var made = MigrationContribution.Of(
            "9006_sequence_" + token, Reversibility.Reversible, [new CreateSequence(sequence, 100, 10)]);
        if (db.Provider.Capabilities.Of(Capability.Sequence) == Support.None)
        {
            var refusal = await RefusalAsync(() => db.MigrateAsync([made]));
            return refusal is { Capability: Capability.Sequence, Node: nameof(CreateSequence) }
                && await RecordedAsync(db, made.Version) == 0
                ? "refused by name"
                : null;
        }
        await db.MigrateAsync([made]);
        var first = await ScalarAsync(db, $"SELECT nextval('{sequence}')");
        var second = await ScalarAsync(db, $"SELECT nextval('{sequence}')");
        await MigrationRunner.RevertAsync(db.DataSource, db.Provider, made);
        var dropped = await ScalarAsync(db, $"SELECT count(*) FROM pg_class WHERE relkind = 'S' AND relname = '{sequence}'") == 0;
        return first == 100 && second == 110 && dropped ? "steps 100, 110 and drops" : null;
    }

    private static async Task<CapabilityNotSupportedException?> RefusalAsync(Func<Task> migrate)
    {
        try
        {
            await migrate();
            return null;
        }
        catch (CapabilityNotSupportedException refusal)
        {
            return refusal;
        }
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

    private static Task<long> RecordedAsync(OrmContext db, string version) =>
        ScalarAsync(db, "SELECT count(*) FROM schema_migrations WHERE version = '" + version + "'");
}
