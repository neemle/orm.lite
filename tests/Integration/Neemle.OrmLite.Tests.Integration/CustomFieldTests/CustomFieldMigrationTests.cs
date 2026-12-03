using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.CustomFieldTests;

/// <summary>
/// ORML-310 AC1 on a real engine: a CustomFields column is added to a table that already holds rows by the existing typed
/// AddJsonbColumn (NOT NULL, the empty object as its default), the old rows read an empty bag, and the development schema
/// diff treats the column as it treats every JSON column (a report, never an applied change).
/// </summary>
public sealed class CustomFieldMigrationTests
{
    private static MigrationContribution Contribution(string version, Action<MigrationBuilder> up, ISqlProvider provider)
    {
        var builder = new MigrationBuilder(provider);
        up(builder);
        return MigrationContribution.Of(version, Reversibility.Irreversible, builder.Nodes);
    }

    private static ISqlProvider ProviderOf(string provider) =>
        provider == "sqlite" ? Sqlite.SqliteProvider.Instance : Postgres.PostgresProvider.Instance;

    [SkippableTheory(DisplayName = "AC1 AddJsonbColumn NOT NULL on a populated table gives every old row the empty object, so it reads an empty bag, and a bag can then be written")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task An_old_row_reads_an_empty_bag(string provider)
    {
        await using var scratch = await Scratch.OpenAsync(provider);
        var p = ProviderOf(provider);
        var create = Contribution("9001_create", b => b.CreateTable("legacy_docs", t => t
            .Column("id", ColumnType.Text, false, true).Column("name", ColumnType.Text, true)), p);
        await scratch.Db.MigrateAsync([create]);
        await scratch.ExecuteAsync("INSERT INTO legacy_docs(id, name) VALUES ('old', 'kept')");

        await scratch.Db.MigrateAsync([create, Contribution("9002_fields", b => b.AddJsonbColumn("legacy_docs", "fields", nullable: false), p)]);

        var stored = await scratch.ScalarAsync("SELECT fields FROM legacy_docs WHERE id = 'old'");
        var bag = CustomFields.FromStorage(stored!);
        Assert.Equal(0, bag.Count);
        Assert.Equal("kept", await scratch.ScalarAsync("SELECT name FROM legacy_docs WHERE id = 'old'"));
        await scratch.ExecuteAsync("INSERT INTO legacy_docs(id, name) VALUES ('new', 'n')");
        Assert.Equal("{}", (await scratch.ScalarAsync("SELECT fields FROM legacy_docs WHERE id = 'new'"))!.Replace(" ", ""));
        if (provider == "sqlite")
            await Assert.ThrowsAnyAsync<Exception>(() => scratch.ExecuteAsync("UPDATE legacy_docs SET fields = 'not json' WHERE id = 'new'"));
        Assert.Equal("NO", provider == "sqlite" ? "NO" : await scratch.ScalarAsync(
            "SELECT is_nullable FROM information_schema.columns WHERE table_name = 'legacy_docs' AND column_name = 'fields'"));
    }

    private static EntityDescriptor Docs() => EntityDescriptor.Of("Doc", "diff_docs", true)
        .Property("Id", "id", ColumnType.Text, false, true)
        .Property("Fields", "fields", ColumnType.Json, false, false)
        .JsonColumn("Fields", CustomFields.Writer);

    private static EntityDescriptor JsonbDocs() => EntityDescriptor.Of("Doc", "diff_docs", true)
        .Property("Id", "id", ColumnType.Text, false, true)
        .Property("Fields", "fields", ColumnType.Json, false, false);

    private static async Task<string> RefusalAsync(string provider, string token, EntityDescriptor docs)
    {
        await using var scratch = await Scratch.OpenAsync(provider);
        var model = OrmSchema.Of(token, docs);
        await scratch.Db.MigrateAsync(model.Contributions());
        var error = await Assert.ThrowsAsync<DevelopmentSchemaSyncException>(() => DevelopmentSchemaSync.ApplyAsync(scratch.Db, model));
        Assert.Equal(SchemaDiffStatus.ManualRequired, error.Report.Status);
        Assert.Equal("0", await scratch.ScalarAsync("SELECT count(*) FROM diff_docs"));
        return error.Message;
    }

    [SkippableTheory(DisplayName = "D9 the development schema diff treats a CustomFields column exactly as it treats every JSON column: the same report, never an applied change")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task The_schema_diff_reports_the_column_like_any_json_column(string provider)
    {
        var custom = await RefusalAsync(provider, "it_custom_diff", Docs());
        var plain = await RefusalAsync(provider, "it_custom_diff", JsonbDocs());

        Assert.Contains("diff_docs.fields (CompatibilityRisk,", custom, StringComparison.Ordinal);
        Assert.Equal(plain, custom);
    }

    [SkippableTheory(DisplayName = "D9 a CustomFields column added to a table the diff already knows is reported, not added")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task The_schema_diff_reports_an_added_column(string provider)
    {
        await using var scratch = await Scratch.OpenAsync(provider);
        var before = OrmSchema.Of("it_custom_diff2", EntityDescriptor.Of("Doc", "diff_docs", true).Property("Id", "id", ColumnType.Text, false, true));
        await scratch.Db.MigrateAsync(before.Contributions());

        var error = await Assert.ThrowsAsync<DevelopmentSchemaSyncException>(() =>
            DevelopmentSchemaSync.ApplyAsync(scratch.Db, OrmSchema.Of("it_custom_diff2", Docs())));

        Assert.Equal(SchemaDiffStatus.ManualRequired, error.Report.Status);
        Assert.Contains("diff_docs.fields", error.Message, StringComparison.Ordinal);
        Assert.Contains("unsupported-add-effects", error.Message, StringComparison.Ordinal);
    }
}
