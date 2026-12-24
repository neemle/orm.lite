using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.Sequences;

public sealed class SqliteSequenceTableTests
{
    private const string Table = "orm_sequences";

    private static EntityDescriptor Entity(string table) =>
        EntityDescriptor.Of("E" + table, table, true).Property("A", "a", ColumnType.Int64, false, true);

    private static OrmSchema Model(string table) => OrmSchema.Of("it_sequences", Entity(table));

    [Fact(DisplayName = "SQLite: the sequence table is no drift and no extra table to schema-diff, and a model that names it is refused")]
    public async Task The_table_is_invisible_to_schema_diff()
    {
        await using var scratch = await Scratch.OpenAsync("sqlite");
        await scratch.Db.MigrateAsync(Model("seq_present").Contributions());
        await scratch.ExecuteAsync("CREATE TABLE orm_sequences (name TEXT PRIMARY KEY)");

        var report = await DevelopmentSchemaSync.PreviewAsync(scratch.Db, Model("seq_present"));
        var refusal = await Assert.ThrowsAsync<SchemaDiffException>(
            () => DevelopmentSchemaSync.PreviewAsync(scratch.Db, Model(Table)));

        Assert.Equal(SchemaDiffStatus.NoOp, report.Status);
        Assert.Equal(SchemaDiffError.Ownership, refusal.Error);
    }

    [Fact(DisplayName = "SQLite: a migration that would create a user table of that name is refused by name and nothing is made")]
    public async Task A_user_table_of_that_name_is_refused()
    {
        await using var scratch = await Scratch.OpenAsync("sqlite");
        var migration = MigrationContribution.Of("0100_own", Reversibility.Reversible,
            [new CreateTable(Table, [new ColumnDef("a", new TypeRef(ColumnType.Int64))])]);

        var refusal = await Assert.ThrowsAsync<LibraryOwnedObjectException>(
            () => MigrationRunner.RunAsync(scratch.Db.DataSource, scratch.Db.Provider, [migration]));

        Assert.Equal(("sqlite", Table), (refusal.Provider, refusal.Name));
        Assert.Equal("0", await scratch.ScalarAsync("SELECT count(*) FROM sqlite_master WHERE name = 'orm_sequences'"));
    }
}
