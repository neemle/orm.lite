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

    // What the development sync's preview does over a table, as one comparable text: the report (status and changes) or the exception
    // the diff raised. The composite-key and unique-constraint behaviour of the diff is the diff's own, PINNED AS OBSERVED (ORML-297's area;
    // a defect is routed as a finding, not fixed here): SchemaCompareColumns compares a column's key as 0 or 1 against the key position the
    // catalogue reads, so the second part of a composite key reads as a key change on SQLite, and the PostgreSQL inspection of the table's
    // intrinsic objects (PostgresSchemaRoles.Normalize) finds more than one role row for the index of a composite key or of a multi-column
    // constraint and the diff ends as SchemaDiffError.ProviderFailure.
    private static async Task<string> OutcomeAsync(Scratch scratch, OrmSchema model)
    {
        try
        {
            return Describe(await DevelopmentSchemaSync.PreviewAsync(scratch.Db, model));
        }
        catch (SchemaDiffException failure)
        {
            return "SchemaDiffException " + failure.Error;
        }
    }

    [SkippableTheory(DisplayName = "a table made by PrimaryKey(tenant, id) is read by the schema diff exactly as the entity's own baseline table is (pinned as observed: SQLite reports a key change, PostgreSQL ends in ProviderFailure; routed)")]
    [InlineData("sqlite", "ManualRequired [KeyOrConstraintChange uq_pairs.]")]
    [InlineData("postgres", "SchemaDiffException ProviderFailure")]
    public async Task Builder_key_diffs_as_the_entity_baseline_does(string provider, string observed)
    {
        await using var viaEntity = await Scratch.OpenAsync(provider);
        await viaEntity.Db.MigrateAsync(Model(Pairs()).Contributions());
        await using var viaBuilder = await Scratch.OpenAsync(provider);
        await BuildAsync(viaBuilder, b => b.CreateTable("uq_pairs", t => t
            .Column("tenant", ColumnType.Int64, nullable: false)
            .Column("id", ColumnType.Int64, nullable: false)
            .Column("note", ColumnType.Text)
            .PrimaryKey("tenant", "id")));

        var expected = await OutcomeAsync(viaEntity, Model(Pairs()));
        var built = await OutcomeAsync(viaBuilder, Model(Pairs()));

        Assert.Equal(expected, built);
        Assert.Equal(observed, built);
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
        report.Status + " [" + string.Join(";", report.Changes.Select(c => c.Kind + " " + c.Object.Table + "." + c.Object.Column)) + "]";

    // Characterisation (ORML-286 AC10 d): on SQLite a unique constraint is invisible to the schema diff (the entity declares none and the
    // diff reports NoOp); on PostgreSQL the diff over a table that owns a multi-column constraint index ends in ProviderFailure (see above).
    // On both, the migration the model contributes adds an index the entity declares over the same columns next to the constraint (two
    // objects, both enforcing), the constraint and the rows stay, and the catalogue lists the index. PINNED AS OBSERVED.
    [SkippableTheory(DisplayName = "a table with a multi-column unique constraint: the diff outcome is pinned as observed, the constraint and rows stay, and an index the model declares over the same columns is added beside it")]
    [InlineData("sqlite", "NoOp []")]
    [InlineData("postgres", "SchemaDiffException ProviderFailure")]
    public async Task Unique_constraint_and_the_diff(string provider, string observed)
    {
        await using var scratch = await Scratch.OpenAsync(provider);
        await BuildAsync(scratch, b => b.CreateTable("uq_notes", t => t
            .Column("id", ColumnType.Int64, nullable: false, primaryKey: true)
            .Column("a", ColumnType.Int64)
            .Column("b", ColumnType.Int64)
            .Unique("uq_notes_ab", "a", "b")));
        await scratch.ExecuteAsync("INSERT INTO uq_notes (id, a, b) VALUES (1, 1, 1)");

        Assert.Equal(observed, await OutcomeAsync(scratch, Model(Notes("uq_notes"))));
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
