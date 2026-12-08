using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.OwnedTables;

// ORML-434 (owner decision B2, ADR D6) on real SQLite: what the schema diff, the baseline run and RevertAsync do after
// a migration changed the model of the migration table schema_migrations, as docs/migrations.md "Changing the library's
// own tables" states. The paths that read the history of rows (the orphan paths) are not measured and not stated.
public sealed class OwnedTablePathsSqliteTests
{
    private static EntityDescriptor Items(bool added)
    {
        var items = EntityDescriptor.Of("Item", "items", true).Property("Id", "id", ColumnType.Text, false, true)
            .Property("Original", "original", ColumnType.Text, true, false);
        if (added) items.Property("Added", "added", ColumnType.Text, true, false);
        return items;
    }

    private static OrmSchema Model(bool added = false) => OrmSchema.Of("it_paths", Items(added));

    private static MigrationContribution Reversible() => MigrationContribution.Of(
        "0500_rev", Reversibility.Reversible,
        [new CreateTable("rev_t", [new ColumnDef("id", new TypeRef(ColumnType.Uuid), false, true)])]);

    // The model deployed (baseline), one reversible migration applied and one row written; then the change under test.
    private static async Task<Scratch> ChangedAsync(string change)
    {
        var scratch = await Scratch.OpenAsync("sqlite");
        await scratch.Db.MigrateAsync(Model().Contributions());
        await scratch.Db.MigrateAsync([Reversible()]);
        await scratch.ExecuteAsync("INSERT INTO items(id, original) VALUES ('a', 'kept')");
        Node operation = change switch
        {
            "drop" => new DropTable("schema_migrations"),
            "rename" => new RenameTable("schema_migrations", "schema_migrations_old"),
            _ => new AlterColumn("schema_migrations", "applied_at", Nullable: true),
        };
        await MigrationRunner.ApplyAsync(scratch.Db.DataSource, scratch.Db.Provider, [operation]);
        return scratch;
    }

    [Theory(DisplayName = "after schema_migrations is dropped or renamed the schema diff of a changed model is "
        + "ManualRequired and apply refuses with nothing applied, while an unchanged model is NoOp, on SQLite")]
    [InlineData("drop")]
    [InlineData("rename")]
    public async Task The_schema_diff_needs_a_manual_step_after_the_history_table_is_gone(string change)
    {
        await using var scratch = await ChangedAsync(change);

        var preview = await DevelopmentSchemaSync.PreviewAsync(scratch.Db, Model(added: true));
        var unchanged = await DevelopmentSchemaSync.PreviewAsync(scratch.Db, Model());
        await Assert.ThrowsAsync<DevelopmentSchemaSyncException>(() =>
            DevelopmentSchemaSync.ApplyAsync(scratch.Db, Model(added: true)));

        Assert.Equal(SchemaDiffStatus.ManualRequired, preview.Status);
        Assert.Equal(SchemaDiffStatus.NoOp, unchanged.Status);
        Assert.Equal(
            "0", await scratch.ScalarAsync("SELECT count(*) FROM pragma_table_info('items') WHERE name = 'added'"));
    }

    [Fact(DisplayName = "after AlterColumn of schema_migrations the schema diff reports the table as unknown "
        + "metadata and is ManualRequired even for an unchanged model, on SQLite")]
    public async Task An_altered_history_table_is_unknown_metadata_to_the_schema_diff()
    {
        await using var scratch = await ChangedAsync("alter");

        var unchanged = await DevelopmentSchemaSync.PreviewAsync(scratch.Db, Model());

        Assert.Equal(SchemaDiffStatus.ManualRequired, unchanged.Status);
        Assert.Contains(unchanged.Changes, c =>
            c.Kind.ToString() == "UnknownMetadata" && c.Object.Table == "schema_migrations");
    }

    [Theory(DisplayName = "after any change of schema_migrations the baseline run goes on: it leaves the rows "
        + "and tables as they are and records the baseline versions again, but not a migration it was not given, "
        + "on SQLite")]
    [InlineData("drop")]
    [InlineData("rename")]
    [InlineData("alter")]
    public async Task The_baseline_run_goes_on(string change)
    {
        await using var scratch = await ChangedAsync(change);

        await scratch.Db.MigrateAsync(Model().Contributions());

        Assert.Equal("1", await scratch.ScalarAsync("SELECT count(*) FROM items"));
        Assert.Equal("1", await scratch.ScalarAsync(
            "SELECT count(*) FROM schema_migrations WHERE version LIKE '0000_baseline_%'"));
        Assert.Equal(
            change == "alter" ? "1" : "0",
            await scratch.ScalarAsync("SELECT count(*) FROM schema_migrations WHERE version = '0500_rev'"));
    }

    [Theory(DisplayName = "after schema_migrations is dropped or renamed RevertAsync fails on the missing table and "
        + "reverts nothing, and once a run has created the table again it refuses the migration as not applied; "
        + "after AlterColumn it reverts, on SQLite")]
    [InlineData("drop")]
    [InlineData("rename")]
    [InlineData("alter")]
    public async Task The_revert_reads_the_history_table(string change)
    {
        await using var scratch = await ChangedAsync(change);

        if (change == "alter")
        {
            await MigrationRunner.RevertAsync(scratch.Db.DataSource, scratch.Db.Provider, Reversible());
            Assert.Equal("0", await scratch.ScalarAsync("SELECT count(*) FROM sqlite_schema WHERE name = 'rev_t'"));
            return;
        }

        var missing = await Assert.ThrowsAsync<SqliteException>(() =>
            MigrationRunner.RevertAsync(scratch.Db.DataSource, scratch.Db.Provider, Reversible()));

        Assert.Contains("no such table: schema_migrations", missing.Message, StringComparison.Ordinal);
        Assert.Equal("1", await scratch.ScalarAsync("SELECT count(*) FROM sqlite_schema WHERE name = 'rev_t'"));

        await scratch.Db.MigrateAsync(Model().Contributions());
        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            MigrationRunner.RevertAsync(scratch.Db.DataSource, scratch.Db.Provider, Reversible()));

        Assert.Contains("is not applied", refusal.Message, StringComparison.Ordinal);
        Assert.Equal("1", await scratch.ScalarAsync("SELECT count(*) FROM sqlite_schema WHERE name = 'rev_t'"));
    }
}
