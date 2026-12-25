using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration;

public sealed class IntegrationDevelopmentSchemaSyncTests
{
    private const string Token = "it_sync";

    private static EntityDescriptor Items(bool original = true, bool added = false)
    {
        var items = EntityDescriptor.Of("Item", "items", true).Property("Id", "id", ColumnType.Text, false, true);
        if (original) items.Property("Original", "original", ColumnType.Text, true, false);
        if (added) items.Property("Added", "added", ColumnType.Text, true, false);
        return items;
    }

    private static EntityDescriptor Plain(string table) => EntityDescriptor.Of(table, table, true)
        .Property("Id", "id", ColumnType.Text, false, true)
        .Property("Value", "value", ColumnType.Text, true, false);

    private static OrmSchema Model(params EntityDescriptor[] entities) => OrmSchema.Of(Token, entities);

    // The database as it was deployed: items(id, original) from the baseline, and one row.
    private static async Task<Scratch> DeployedAsync(string provider)
    {
        var scratch = await Scratch.OpenAsync(provider);
        await scratch.Db.MigrateAsync(Model(Items()).Contributions());
        await scratch.ExecuteAsync("INSERT INTO items(id, original) VALUES ('old', 'kept')");
        return scratch;
    }

    private static Task<string?> HistoryAsync(Scratch scratch) =>
        scratch.ScalarAsync("SELECT count(*) FROM schema_migrations");

    [SkippableTheory(DisplayName =
        "preview lists the additive changes and writes nothing; apply creates them and keeps the " +
        "rows; a second apply is NoOp")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Preview_apply_repeat(string provider)
    {
        await using var scratch = await DeployedAsync(provider);
        var target = Model(Items(added: true), Plain("fresh_items"),
            EntityDescriptor.Of("Seen", "seen_items", false).View()
                .Property("Id", "id", ColumnType.Text, false, false));
        var history = await HistoryAsync(scratch);

        var preview = await DevelopmentSchemaSync.PreviewAsync(scratch.Db, target);

        Assert.Equal(SchemaDiffStatus.Changes, preview.Status);
        Assert.Equal(["CreateTable fresh_items.", "AddNullableColumn items.added"],
            preview.Changes.Select(c => c.Kind + " " + c.Object.Table + "." + c.Object.Column));
        Assert.Equal(history, await HistoryAsync(scratch));

        var applied = await DevelopmentSchemaSync.ApplyAsync(scratch.Db, target);

        Assert.Equal(SchemaDiffStatus.Changes, applied.Status);
        Assert.Equal("kept", await scratch.ScalarAsync("SELECT original FROM items WHERE id = 'old'"));
        Assert.Equal("1", await scratch.ScalarAsync("SELECT count(*) FROM items WHERE id = 'old' AND added IS NULL"));
        Assert.Equal("0", await scratch.ScalarAsync("SELECT count(*) FROM fresh_items"));
        Assert.Equal("1", await scratch.ScalarAsync(
            "SELECT count(*) FROM schema_migrations WHERE version LIKE '9800_development_sync_000001_%' " +
                "AND version NOT LIKE '%coverage%'"));
        var after = await HistoryAsync(scratch);

        Assert.Equal(SchemaDiffStatus.NoOp, (await DevelopmentSchemaSync.PreviewAsync(scratch.Db, target)).Status);
        Assert.Equal(SchemaDiffStatus.NoOp, (await DevelopmentSchemaSync.ApplyAsync(scratch.Db, target)).Status);
        Assert.Equal(after, await HistoryAsync(scratch));
    }

    [SkippableTheory(DisplayName =
        "an empty database is created from the model, a second apply is NoOp, and a later column is added on top")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task An_empty_database_is_created(string provider)
    {
        await using var scratch = await Scratch.OpenAsync(provider);

        var created = await DevelopmentSchemaSync.ApplyAsync(scratch.Db, Model(Items(), Plain("fresh_items")));

        Assert.Equal(["CreateTable", "CreateTable"], created.Changes.Select(c => c.Kind.ToString()));
        Assert.Equal("1", await scratch.ScalarAsync(
            "SELECT count(*) FROM schema_migrations WHERE version = '0000_baseline_it_sync'"));
        await scratch.ExecuteAsync("INSERT INTO items(id, original) VALUES ('old', 'kept')");
        Assert.Equal(SchemaDiffStatus.NoOp,
            (await DevelopmentSchemaSync.ApplyAsync(scratch.Db, Model(Items(), Plain("fresh_items")))).Status);

        var added = await DevelopmentSchemaSync.ApplyAsync(scratch.Db, Model(Items(added: true), Plain("fresh_items")));

        Assert.Equal(["AddNullableColumn"], added.Changes.Select(c => c.Kind.ToString()));
        Assert.Equal("kept", await scratch.ScalarAsync("SELECT original FROM items WHERE id = 'old'"));
        Assert.Equal("9800_development_sync_000001", await scratch.ScalarAsync(
            "SELECT substr(version, 1, 28) FROM schema_migrations WHERE version LIKE '9800%'"));
    }

    [SkippableTheory(DisplayName =
        "a second model synced into a database that already holds another model is created, " +
        "whatever the history holds (QA R1)")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_second_model_is_created_beside_the_first(string provider)
    {
        await using var scratch = await Scratch.OpenAsync(provider);
        await DevelopmentSchemaSync.ApplyAsync(scratch.Db, OrmSchema.Of("qa_a", Plain("a_items")));
        await scratch.Db.MigrateAsync(OrmSchema.Of("qa_m", Plain("m_items")).Contributions());
        var second = OrmSchema.Of("qa_b", Plain("b_items"));

        var preview = await DevelopmentSchemaSync.PreviewAsync(scratch.Db, second);
        var applied = await DevelopmentSchemaSync.ApplyAsync(scratch.Db, second);

        Assert.Equal(["CreateTable b_items"], preview.Changes.Select(c => c.Kind + " " + c.Object.Table));
        Assert.Equal(preview.Changes, applied.Changes);
        Assert.Equal("0", await scratch.ScalarAsync("SELECT count(*) FROM b_items"));
        Assert.Equal(SchemaDiffStatus.NoOp, (await DevelopmentSchemaSync.ApplyAsync(scratch.Db, second)).Status);
    }

    [SkippableTheory(DisplayName =
        "a table dropped from a migrated model is created again, as the preview shows (QA R2)")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_dropped_table_of_a_migrated_model_is_created_again(string provider)
    {
        await using var scratch = await Scratch.OpenAsync(provider);
        var model = OrmSchema.Of("qa_p3", Plain("small"));
        await scratch.Db.MigrateAsync(model.Contributions());
        await scratch.ExecuteAsync("DROP TABLE small");

        var preview = await DevelopmentSchemaSync.PreviewAsync(scratch.Db, model);
        var applied = await DevelopmentSchemaSync.ApplyAsync(scratch.Db, model);

        Assert.Equal(["CreateTable small"], preview.Changes.Select(c => c.Kind + " " + c.Object.Table));
        Assert.Equal(preview.Changes, applied.Changes);
        Assert.Equal("0", await scratch.ScalarAsync("SELECT count(*) FROM small"));
        Assert.Equal(SchemaDiffStatus.NoOp, (await DevelopmentSchemaSync.ApplyAsync(scratch.Db, model)).Status);
    }

    private static EntityDescriptor Flags(string table, bool flag = true)
    {
        var flags = EntityDescriptor.Of(table, table, true)
            .Property("Id", "id", ColumnType.Text, false, true)
            .Property("Active", "active", ColumnType.Bool, false, false)
            .Property("Rank", "rank", ColumnType.Int32, false, false);
        if (flag) flags.Property("Flag", "flag", ColumnType.Bool, true, false);
        return flags;
    }

    [SkippableTheory(DisplayName =
        "a new model with bool columns is created, then converges: Preview and Apply are NoOp (QA F2)")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_new_bool_model_converges(string provider)
    {
        await using var scratch = await Scratch.OpenAsync(provider);
        var model = OrmSchema.Of("qa_f2_new", Flags("flag_items"));

        await DevelopmentSchemaSync.ApplyAsync(scratch.Db, model);

        Assert.Equal(SchemaDiffStatus.NoOp, (await DevelopmentSchemaSync.PreviewAsync(scratch.Db, model)).Status);
        Assert.Equal(SchemaDiffStatus.NoOp, (await DevelopmentSchemaSync.ApplyAsync(scratch.Db, model)).Status);
    }

    [SkippableTheory(DisplayName =
        "a missing bool table and a missing bool column of a migrated model are applied, then NoOp (QA F2)")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Missing_bool_table_and_column_are_applied(string provider)
    {
        await using var scratch = await Scratch.OpenAsync(provider);
        await scratch.Db.MigrateAsync(OrmSchema.Of("qa_f2_up", Flags("flag_a", flag: false)).Contributions());
        await scratch.ExecuteAsync("INSERT INTO flag_a(id) VALUES ('old')");
        var model = OrmSchema.Of("qa_f2_up", Flags("flag_a"), Flags("flag_b"));

        var applied = await DevelopmentSchemaSync.ApplyAsync(scratch.Db, model);

        Assert.Equal(["AddNullableColumn flag_a.flag", "CreateTable flag_b."],
            applied.Changes.Select(c => c.Kind + " " + c.Object.Table + "." + c.Object.Column));
        Assert.Equal("1", await scratch.ScalarAsync("SELECT count(*) FROM flag_a WHERE id = 'old' AND flag IS NULL"));
        Assert.Equal(SchemaDiffStatus.NoOp, (await DevelopmentSchemaSync.ApplyAsync(scratch.Db, model)).Status);
    }

    [SkippableTheory(DisplayName = "a database migrated from a model with bool columns previews NoOp (QA F2)")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_migrated_bool_model_previews_noop(string provider)
    {
        await using var scratch = await Scratch.OpenAsync(provider);
        var model = OrmSchema.Of("qa_f2_old", Flags("flag_items"));
        await scratch.Db.MigrateAsync(model.Contributions());

        var report = await DevelopmentSchemaSync.PreviewAsync(scratch.Db, model);

        Assert.Equal(SchemaDiffStatus.NoOp, report.Status);
        Assert.Empty(report.Changes);
    }

    [SkippableTheory(DisplayName = "a later sync records the next version after the earlier one")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_later_sync_takes_the_next_version(string provider)
    {
        await using var scratch = await DeployedAsync(provider);
        await DevelopmentSchemaSync.ApplyAsync(scratch.Db, Model(Items(added: true)));

        await DevelopmentSchemaSync.ApplyAsync(scratch.Db, Model(Items(added: true), Plain("second_items")));

        Assert.Equal("1", await scratch.ScalarAsync(
            "SELECT count(*) FROM schema_migrations WHERE version LIKE '9800_development_sync_000002_%' " +
                "AND version NOT LIKE '%coverage%'"));
        Assert.Equal("0", await scratch.ScalarAsync("SELECT count(*) FROM second_items"));
    }

    [SkippableTheory(DisplayName =
        "apply refuses a destructive or unsupported change, lists every change, and applies " +
        "nothing, not even the safe part")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Apply_refuses_unsafe_changes(string provider)
    {
        await using var scratch = await DeployedAsync(provider);
        var indexed = Plain("indexed_items").Index("ix_indexed_value", false, false, "value");
        var history = await HistoryAsync(scratch);

        var error = await Assert.ThrowsAsync<DevelopmentSchemaSyncException>(() =>
            DevelopmentSchemaSync.ApplyAsync(scratch.Db, Model(Items(original: false, added: true), indexed)));

        Assert.Equal(SchemaDiffStatus.ManualRequired, error.Report.Status);
        Assert.Contains("DropColumn items.original (Destructive, absent-from-target)",
            error.Message, StringComparison.Ordinal);
        Assert.Contains("KeyOrConstraintChange indexed_items (CompatibilityRisk, unsupported-declared-effects)",
            error.Message, StringComparison.Ordinal);
        Assert.Contains("AddNullableColumn items.added (Additive", error.Message, StringComparison.Ordinal);
        Assert.Equal(history, await HistoryAsync(scratch));
        Assert.Equal("kept", await scratch.ScalarAsync("SELECT original FROM items WHERE id = 'old'"));
        await Assert.ThrowsAnyAsync<DbException>(() => scratch.ScalarAsync("SELECT added FROM items"));
    }

    [SkippableFact(DisplayName =
        "a provider without schema diff, or without a default namespace, is refused and the database is untouched")]
    public async Task Unsupported_providers_are_refused()
    {
        await using var scratch = await DeployedAsync("sqlite");
        await using var plain = new OrmContext(scratch.Db.DataSource, new WithoutDiff());
        await using var nameless = new OrmContext(scratch.Db.DataSource, new WithoutNamespace());
        var history = await HistoryAsync(scratch);

        foreach (var db in new[] { plain, nameless })
        {
            var error = await Assert.ThrowsAsync<SchemaDiffException>(() =>
                DevelopmentSchemaSync.ApplyAsync(db, Model(Items(added: true))));
            Assert.Equal(SchemaDiffError.UnsupportedProvider, error.Error);
        }
        Assert.Equal(history, await HistoryAsync(scratch));
    }

    // The real SQLite provider seen without its schema-diff side.
    private sealed class WithoutDiff : ISqlProvider
    {
        public string Id => SqliteProvider.Instance.Id;

        public CapabilitySet Capabilities => SqliteProvider.Instance.Capabilities;

        public ISerializer CreateSerializer() => SqliteProvider.Instance.CreateSerializer();
    }

    // The real SQLite provider whose schema-diff side names no default namespace.
    private sealed class WithoutNamespace : ISqlProvider, ISchemaDiffProvider
    {
        public string Id => SqliteProvider.Instance.Id;

        public CapabilitySet Capabilities => SqliteProvider.Instance.Capabilities;

        public ISerializer CreateSerializer() => SqliteProvider.Instance.CreateSerializer();

        public Task<SchemaDiffObservation> InspectAsync(DbConnection connection, SchemaDiffInspection request,
            CancellationToken ct) => SqliteProvider.Instance.InspectAsync(connection, request, ct);

        public Task<ISchemaDiffApplySession> BeginDiffApplyAsync(DbConnection connection, SchemaDiffInspection request,
            CancellationToken ct) => SqliteProvider.Instance.BeginDiffApplyAsync(connection, request, ct);
    }
}
