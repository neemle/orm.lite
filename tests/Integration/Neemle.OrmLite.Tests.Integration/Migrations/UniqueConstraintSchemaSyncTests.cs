using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-286 against the entity and schema-diff work of ORML-297, on both engines: a table the builder makes with PrimaryKey(a, b)
// shows no difference against an entity whose key parts are declared in that order, and what the schema diff, the index
// reconciliation and the development sync do over a table that carries a unique constraint is pinned as observed (a defect
// found there is routed to its own item, not fixed here).
public sealed class UniqueConstraintSchemaSyncTests
{
    private const string Token = "it_unique";

    private static OrmSchema Model(params EntityDescriptor[] entities) => OrmSchema.Of(Token, entities);

    private static EntityDescriptor Pairs() => EntityDescriptor.Of("Pair", "uq_pairs", true)
        .Property("Tenant", "tenant", ColumnType.Int64, false, true)
        .Property("Id", "id", ColumnType.Int64, false, true)
        .Property("Note", "note", ColumnType.Text, true, false)
        .CompositeKey("Tenant", "Id");

    private static async Task BuildAsync(Scratch scratch, Action<MigrationBuilder> up)
    {
        var builder = new MigrationBuilder(scratch.Db.Provider);
        up(builder);
        await MigrationRunner.RunAsync(scratch.Db.DataSource, scratch.Db.Provider, [MigrationContribution.Of("7000_unique", Reversibility.Reversible, builder.Nodes)]);
    }

    // The composite-key behaviour of the schema diff is the diff's own (SchemaCompareColumns compares a column's key as 0 or 1 against
    // the key position the catalogue reads, so the second part of a composite key reads as a key change). A table the builder makes
    // is the same table the entity baseline makes (the same CREATE TABLE text, Unit tier), so the diff reports the same for both.
    // PINNED AS OBSERVED, NOT AS A GOAL: a composite key that the model declares is reported as ManualRequired / KeyOrConstraintChange
    // even over the entity's own baseline table; ROUTED to the orchestrator as a finding on ORML-297's area, not fixed here.
    [SkippableTheory(DisplayName = "a table made by PrimaryKey(tenant, id) is read by the schema diff exactly as the entity's own baseline table is (pinned as observed: a composite key is reported as KeyOrConstraintChange, routed)")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Builder_key_diffs_as_the_entity_baseline_does(string provider)
    {
        await using var viaEntity = await Scratch.OpenAsync(provider);
        await viaEntity.Db.MigrateAsync(Model(Pairs()).Contributions());
        await using var viaBuilder = await Scratch.OpenAsync(provider);
        await BuildAsync(viaBuilder, b => b.CreateTable("uq_pairs", t => t
            .Column("tenant", ColumnType.Int64, nullable: false)
            .Column("id", ColumnType.Int64, nullable: false)
            .Column("note", ColumnType.Text)
            .PrimaryKey("tenant", "id")));

        var expected = await DevelopmentSchemaSync.PreviewAsync(viaEntity.Db, Model(Pairs()));
        var built = await DevelopmentSchemaSync.PreviewAsync(viaBuilder.Db, Model(Pairs()));

        Assert.Equal(Describe(expected), Describe(built));
        Assert.Equal(SchemaDiffStatus.ManualRequired, built.Status);
        Assert.Equal(SchemaDiffChangeKind.KeyOrConstraintChange, Assert.Single(built.Changes).Kind);
    }

    private static EntityDescriptor Notes(string table, string? index = null)
    {
        var notes = EntityDescriptor.Of("Note", table, true);
        if (index is not null) notes.Index(index, true, false, "a", "b");
        return notes
            .Property("Id", "id", ColumnType.Int64, false, true)
            .Property("A", "a", ColumnType.Int64, true, false)
            .Property("B", "b", ColumnType.Int64, true, false);
    }

    private static string Describe(SchemaDiffReport report) =>
        report.Status + " [" + string.Join(";", report.Changes.Select(c => c.Kind + " " + c.Object.Table + "." + c.Object.Column + " " + c.Category)) + "]";

    // Characterisation (ORML-286 AC10 d): a unique constraint is invisible to the schema diff (the entity declares none, the diff
    // reports NoOp), the development sync leaves it and the rows alone, and an index the entity declares over the same columns is
    // created next to it by the migration the model contributes (two objects, both enforcing), which the catalogue lists as an index
    // beside the constraint. PINNED AS OBSERVED.
    [SkippableTheory(DisplayName = "a table with a unique constraint: the schema diff reports no change, the development sync keeps the constraint and rows, and an index the model declares over the same columns is added beside it")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Unique_constraint_is_invisible_to_the_diff(string provider)
    {
        await using var scratch = await Scratch.OpenAsync(provider);
        await BuildAsync(scratch, b => b.CreateTable("uq_notes", t => t
            .Column("id", ColumnType.Int64, nullable: false, primaryKey: true)
            .Column("a", ColumnType.Int64)
            .Column("b", ColumnType.Int64)
            .Unique("uq_notes_ab", "a", "b")));
        await scratch.ExecuteAsync("INSERT INTO uq_notes (id, a, b) VALUES (1, 1, 1)");

        var preview = await DevelopmentSchemaSync.PreviewAsync(scratch.Db, Model(Notes("uq_notes")));
        var applied = await DevelopmentSchemaSync.ApplyAsync(scratch.Db, Model(Notes("uq_notes")));

        Assert.Equal(SchemaDiffStatus.NoOp, preview.Status);
        Assert.Equal(SchemaDiffStatus.NoOp, applied.Status);
        Assert.Equal("1", await scratch.ScalarAsync("SELECT count(*) FROM uq_notes"));
        await using (var connection = Open(scratch))
        {
            await connection.OpenAsync();
            Assert.Equal(CatalogConstraintKind.Unique, (await scratch.Db.Provider.CreateCatalog(connection).ConstraintAsync("uq_notes", "uq_notes_ab"))?.Kind);
        }

        await scratch.Db.MigrateAsync(Model(Notes("uq_notes", "ix_notes_ab")).Contributions());

        await using var after = Open(scratch);
        await after.OpenAsync();
        var catalog = scratch.Db.Provider.CreateCatalog(after);
        Assert.Equal(CatalogConstraintKind.Unique, (await catalog.ConstraintAsync("uq_notes", "uq_notes_ab"))?.Kind);
        Assert.Contains(await catalog.IndexesAsync("uq_notes"), i => i.Name == "ix_notes_ab" && i.Unique);
    }

    private static System.Data.Common.DbConnection Open(Scratch scratch) => scratch.Provider == "sqlite"
        ? new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + scratch.SqlitePath + ";Pooling=False")
        : new Npgsql.NpgsqlConnection(scratch.PostgresConnection);
}
