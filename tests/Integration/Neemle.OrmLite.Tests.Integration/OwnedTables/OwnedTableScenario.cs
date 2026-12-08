using System.Data.Common;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.OwnedTables;

// ORML-434 (owner decision B2, ADR D6): what a migration that drops, renames or changes the library's own tables
// does on a real engine. The library does not refuse these operations; the docs state what follows, and each
// consequence they state is pinned here. The oracle is the engine: a SELECT, an error the engine raises, a catalogue
// read. It is never the library under test deciding what the library did. The engine classes pass in only what
// differs.
internal abstract class OwnedTableScenario
{
    protected const string Orders = "orders";

    protected OwnedTableScenario(DbDataSource source, ISqlProvider provider)
    {
        Source = source;
        Provider = provider;
    }

    protected DbDataSource Source { get; }

    protected ISqlProvider Provider { get; }

    protected Task ApplyAsync(params Node[] operations) => MigrationRunner.ApplyAsync(Source, Provider, operations);

    protected Task RunAsync(params MigrationContribution[] contributions) =>
        MigrationRunner.RunAsync(Source, Provider, contributions);

    // 0001: a tracked table with row history, and a counter table that gains one row each time 0001 is applied.
    protected static MigrationContribution First() => MigrationContribution.Of(
        "0001_orders", Reversibility.Irreversible,
        [
            new CreateTable(Orders,
            [
                new ColumnDef("id", new TypeRef(ColumnType.Uuid), false, true),
                new ColumnDef("note", new TypeRef(ColumnType.Text)),
                new ColumnDef("deleted_at", new TypeRef(ColumnType.Timestamp)),
            ]),
            RowHistoryDdl.Install([new RowHistoryTable(Orders, "id", "deleted_at", "", [])]),
            new CreateTable("counter", [new ColumnDef("note", new TypeRef(ColumnType.Text))]),
            new InsertData("counter", [new ColumnRef("note")], [new DataRow([new StringLit("x")])]),
        ]);

    protected static MigrationContribution Second() => MigrationContribution.Of(
        "0002_later", Reversibility.Irreversible,
        [new CreateTable("later", [new ColumnDef("id", new TypeRef(ColumnType.Uuid), false, true)])]);

    // 0001 applied, one tracked row written and updated once: one row of row history.
    protected async Task SetupAsync()
    {
        await RunAsync(First());
        await ExecAsync($"INSERT INTO orders (id, note) VALUES ('{Guid.NewGuid()}', 'a')");
        await ExecAsync("UPDATE orders SET note = 'b'");
        Assert.Equal("1", await ScalarAsync("SELECT count(*) FROM row_history"));
        Assert.Equal("1", await ScalarAsync("SELECT count(*) FROM counter"));
    }

    protected async Task ExecAsync(string sql)
    {
        await using var connection = await Source.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    protected async Task<string> ScalarAsync(string sql)
    {
        await using var connection = await Source.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        var value = await command.ExecuteScalarAsync();
        return Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? "";
    }

    protected async Task<DbException> FailsAsync(string sql) =>
        await Assert.ThrowsAnyAsync<DbException>(() => ExecAsync(sql));

    protected Task<string> NoteAsync() => ScalarAsync("SELECT note FROM orders");

    // The typed drop of a history trigger stays refused whatever was done to the library tables (nothing is executed),
    // so a migration cannot clean the triggers up with typed nodes; a raw statement is not checked.
    protected async Task AssertTypedTriggerDropStillRefusedAsync(string trigger)
    {
        var refusal = await Assert.ThrowsAsync<LibraryOwnedObjectException>(() =>
            ApplyAsync(new DropTrigger(Orders, trigger)));
        Assert.Equal(Provider.Id, refusal.Provider);
    }

    // schema_migrations dropped: nothing remembers 0001, so the next run applies it again (its counter row is written
    // twice) and records both versions in a table it creates again.
    public async Task HistoryDroppedMakesEveryMigrationPendingAsync()
    {
        await SetupAsync();

        await ApplyAsync(new DropTable("schema_migrations"));
        await RunAsync(First(), Second());

        Assert.Equal("2", await ScalarAsync("SELECT count(*) FROM counter"));
        Assert.Equal("2", await ScalarAsync("SELECT count(*) FROM schema_migrations"));
        Assert.Equal("0", await ScalarAsync("SELECT count(*) FROM later"));
    }

    // schema_migrations renamed: the renamed table keeps the applied versions and the library no longer reads it.
    public async Task HistoryRenamedLeavesTheVersionsBehindAsync()
    {
        await SetupAsync();

        await ApplyAsync(new RenameTable("schema_migrations", "schema_migrations_old"));
        Assert.Equal("0001_orders", await ScalarAsync("SELECT version FROM schema_migrations_old"));
        await RunAsync(First(), Second());

        Assert.Equal("2", await ScalarAsync("SELECT count(*) FROM counter"));
        Assert.Equal("2", await ScalarAsync("SELECT count(*) FROM schema_migrations"));
        Assert.Equal("1", await ScalarAsync("SELECT count(*) FROM schema_migrations_old"));
    }

    // A change of a column the library neither keys on nor writes by name does nothing the engine notices.
    public async Task AlteredColumnsBreakNothingAsync()
    {
        await SetupAsync();

        await ApplyAsync(new AlterColumn("schema_migrations", "applied_at", Nullable: true));
        await ApplyAsync(new AlterColumn("row_history", "actor_kind", Nullable: true));
        await RunAsync(First(), Second());
        await ExecAsync("UPDATE orders SET note = 'c'");

        Assert.Equal("1", await ScalarAsync("SELECT count(*) FROM counter"));
        Assert.Equal("2", await ScalarAsync("SELECT count(*) FROM row_history"));
        Assert.Equal("2", await ScalarAsync("SELECT count(*) FROM schema_migrations"));
    }

    // row_history dropped: the trigger of a tracked table still runs and cannot write, so the write fails whole.
    public async Task<DbException> HistoryTableDroppedFailsTheNextTrackedWriteAsync()
    {
        await SetupAsync();

        await ApplyAsync(new DropTable("row_history"));
        var failure = await FailsAsync("UPDATE orders SET note = 'c'");

        Assert.Equal("b", await NoteAsync());
        await FailsAsync("SELECT count(*) FROM row_history");
        return failure;
    }

    // A column of row_history that the capture writes by name is dropped: the next tracked write fails whole.
    public async Task<DbException> HistoryColumnDroppedFailsTheNextTrackedWriteAsync()
    {
        await SetupAsync();

        await ApplyAsync(new DropColumn("row_history", "old_values"));
        var failure = await FailsAsync("UPDATE orders SET note = 'c'");

        Assert.Equal("b", await NoteAsync());
        return failure;
    }

    // The history triggers cannot be dropped by a typed node; a raw statement drops them, and history stops capturing.
    public async Task RawSqlIsNotCheckedAsync(string rawDropStatement, string countTriggerSql)
    {
        await SetupAsync();
        Assert.Equal("1", await ScalarAsync(countTriggerSql));

        await AssertTypedTriggerDropStillRefusedAsync(RawTriggerName);
        await ApplyAsync(new RawSql(Provider.Id, rawDropStatement));

        Assert.Equal("0", await ScalarAsync(countTriggerSql));
        await ExecAsync("UPDATE orders SET note = 'c'");
        Assert.Equal("1", await ScalarAsync("SELECT count(*) FROM row_history"));
    }

    protected abstract string RawTriggerName { get; }
}
