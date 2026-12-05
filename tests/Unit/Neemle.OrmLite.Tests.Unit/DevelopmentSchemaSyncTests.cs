using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Fakes;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit;

public sealed class DevelopmentSchemaSyncTests
{
    private const string Token = "unit_sync";

    private static EntityDescriptor Items(bool added, bool extra = false)
    {
        var items = EntityDescriptor.Of("Item", "items", true)
            .Property("Id", "id", ColumnType.Text, false, true)
            .Property("Original", "original", ColumnType.Text, true, false);
        if (added) items.Property("Added", "added", ColumnType.Text, true, false);
        if (extra) items.Property("Extra", "extra", ColumnType.Text, true, false);
        return items;
    }

    private static EntityDescriptor Fresh() => EntityDescriptor.Of("Fresh", "fresh_items", true)
        .Property("Id", "id", ColumnType.Text, false, true);

    private static EntityDescriptor ReadOnlyView() => EntityDescriptor.Of("Seen", "seen_items", false).View()
        .Property("Id", "id", ColumnType.Text, false, false);

    private static EntityDescriptor Counters() => EntityDescriptor.Of("Counter", "counters", true)
        .Property("Id", "id", ColumnType.Int32, false, true)
        .Property("Label", "label", ColumnType.Text, true, false);

    private static OrmSchema Model(params EntityDescriptor[] entities) => OrmSchema.Of(Token, entities);

    // The scripted database follows what the apply runs against it (see ScriptedSchemaProvider), so a test reads the
    // outcome of the public ApplyAsync from the database and from the statements the data source recorded.
    private static (OrmContext Db, ScriptedSchemaProvider Database, RecordingDataSource Source) Open(OrmSchema model,
        params EntityDescriptor[] tables)
    {
        var database = new ScriptedSchemaProvider();
        database.Tables.AddRange(tables);
        database.Model.AddRange(model.Entities);
        // A database the model created holds every receipt of its own migrations (ORML-355: a retry completes
        // missing ones).
        database.Applied.AddRange(DevelopmentSyncBaseline.ManagedScope(model).Contributions().Select(c => c.Version));
        var source = database.Source();
        return (new OrmContext(source, database), database, source);
    }

    private static IEnumerable<string> Syncs(ScriptedSchemaProvider database) =>
        database.Applied.Where(v => v.StartsWith(DevelopmentSchemaSync.VersionPrefix, StringComparison.Ordinal));

    [Fact(DisplayName = "preview of a database that matches the model is NoOp, and apply then runs nothing")]
    public async Task A_matching_database_is_noop()
    {
        var model = Model(Items(added: true), ReadOnlyView());
        var (db, _, source) = Open(model, Items(added: true));

        var preview = await DevelopmentSchemaSync.PreviewAsync(db, model);
        var applied = await DevelopmentSchemaSync.ApplyAsync(db, model);

        Assert.Equal(SchemaDiffStatus.NoOp, preview.Status);
        Assert.Equal(SchemaDiffStatus.NoOp, applied.Status);
        Assert.Empty(source.Executed);
    }

    [Fact(DisplayName = "preview lists a missing nullable column and a missing table as additive changes")]
    public async Task Preview_lists_additive_changes()
    {
        var model = Model(Items(added: true), Fresh());
        var (db, _, source) = Open(model, Items(added: false));

        var report = await DevelopmentSchemaSync.PreviewAsync(db, model);

        Assert.Equal(SchemaDiffStatus.Changes, report.Status);
        Assert.Equal(
            [
                (SchemaDiffChangeKind.CreateTable, "fresh_items", (string?)null),
                (SchemaDiffChangeKind.AddNullableColumn, "items", "added")
            ],
            report.Changes.Select(c => (c.Kind, c.Object.Table, c.Object.Column)));
        Assert.All(report.Changes, c => Assert.Equal(SchemaDiffImpact.Additive, c.Impact));
        Assert.Empty(source.Executed);
    }

    [Fact(DisplayName =
        "apply runs the additive change as one recorded development sync, after which the database matches")]
    public async Task Apply_runs_the_additive_change_as_a_sync()
    {
        var model = Model(Items(added: true));
        var (db, database, source) = Open(model, Items(added: false));

        var report = await DevelopmentSchemaSync.ApplyAsync(db, model);

        Assert.Equal(SchemaDiffStatus.Changes, report.Status);
        Assert.Equal(
            [
                "ALTER TABLE \"items\" ADD COLUMN \"added\" text",
                "INSERT INTO \"schema_migrations\" (\"version\") VALUES (@v)"
            ],
            source.Executed);
        Assert.Equal(["rollback", "commit"], source.Finished);
        Assert.StartsWith(DevelopmentSchemaSync.VersionPrefix + "000001_", Assert.Single(Syncs(database)),
            StringComparison.Ordinal);
        Assert.Equal(SchemaDiffStatus.NoOp, (await DevelopmentSchemaSync.PreviewAsync(db, model)).Status);
    }

    [Fact(DisplayName =
        "the version counts the development syncs already applied, ignoring their coverage rows and other migrations")]
    public async Task The_version_counts_earlier_syncs()
    {
        var model = Model(Items(added: true));
        var (db, database, _) = Open(model, Items(added: false));
        database.Applied.Add("0300_user_migration");
        database.Applied.Add(DevelopmentSchemaSync.VersionPrefix + "000001_abc");
        database.Applied.Add(DevelopmentSchemaSync.VersionPrefix + "000001_abc__schema_diff_coverage_def");

        await DevelopmentSchemaSync.ApplyAsync(db, model);

        Assert.Single(Syncs(database),
            v => v.StartsWith(DevelopmentSchemaSync.VersionPrefix + "000002_", StringComparison.Ordinal));
    }

    [Fact(DisplayName =
        "a development sync that only left its coverage row still counts: the next one takes the following number")]
    public async Task A_coverage_row_counts_as_a_sync()
    {
        var model = Model(Items(added: true));
        var (db, database, _) = Open(model, Items(added: false));
        database.Applied.Add(DevelopmentSchemaSync.VersionPrefix + "000003_abc__schema_diff_coverage_def");

        await DevelopmentSchemaSync.ApplyAsync(db, model);

        Assert.Single(Syncs(database),
            v => v.StartsWith(DevelopmentSchemaSync.VersionPrefix + "000004_", StringComparison.Ordinal));
    }

    [Fact(DisplayName =
        "a model whose baseline is not in the history is created by its own migrations, whatever " +
        "else the history holds")]
    public async Task A_new_model_is_created_by_its_migrations()
    {
        var model = Model(Items(added: true), Fresh());
        var (db, database, source) = Open(model);
        database.Applied.Clear();
        database.Applied.Add("0000_baseline_other");
        database.Applied.Add(DevelopmentSchemaSync.VersionPrefix + "000001_abc");

        var report = await DevelopmentSchemaSync.ApplyAsync(db, model);

        Assert.Equal([SchemaDiffChangeKind.CreateTable, SchemaDiffChangeKind.CreateTable],
            report.Changes.Select(c => c.Kind));
        // ORML-354: the route creates strictly, so the create carries no IF NOT EXISTS (the assertion named it before).
        Assert.Contains(source.Executed,
            sql => sql.StartsWith("CREATE TABLE \"fresh_items\"", StringComparison.Ordinal));
        Assert.Contains(source.Executed,
            sql => sql.StartsWith("CREATE TABLE \"items\"", StringComparison.Ordinal));
        Assert.Subset(database.Applied.ToHashSet(), model.Contributions().Select(c => c.Version).ToHashSet());
        Assert.Single(Syncs(database));
        Assert.Equal(SchemaDiffStatus.NoOp, (await DevelopmentSchemaSync.PreviewAsync(db, model)).Status);
    }

    [Fact(DisplayName =
        "a model whose baseline is in the history but whose tables are gone gets them back as one development sync")]
    public async Task A_migrated_model_without_tables_is_upgraded()
    {
        var model = Model(Counters());
        var (db, database, source) = Open(model);

        var report = await DevelopmentSchemaSync.ApplyAsync(db, model);

        Assert.Equal([SchemaDiffChangeKind.CreateTable], report.Changes.Select(c => c.Kind));
        Assert.StartsWith("CREATE TABLE \"counters\"", source.Executed[0], StringComparison.Ordinal);
        Assert.StartsWith(DevelopmentSchemaSync.VersionPrefix + "000001_", Assert.Single(Syncs(database)),
            StringComparison.Ordinal);
        Assert.Equal(SchemaDiffStatus.NoOp, (await DevelopmentSchemaSync.PreviewAsync(db, model)).Status);
    }

    private static EntityDescriptor Flags(bool flag)
    {
        var flags = EntityDescriptor.Of("Flags", "flags", true)
            .Property("Id", "id", ColumnType.Text, false, true)
            .Property("Active", "active", ColumnType.Bool, false, false)
            .Property("Rank", "rank", ColumnType.Int32, false, false);
        if (flag) flags.Property("Flag", "flag", ColumnType.Bool, true, false);
        return flags;
    }

    [Fact(DisplayName =
        "SQLite: a bool column stored as boolean matches the model, so a migrated bool table is NoOp (QA F2)")]
    public async Task A_sqlite_bool_column_matches()
    {
        var model = Model(Flags(flag: true));
        var (db, _, _) = Open(model, Flags(flag: true));

        var report = await DevelopmentSchemaSync.PreviewAsync(db, model);

        Assert.Equal(SchemaDiffStatus.NoOp, report.Status);
        Assert.Empty(report.Changes);
    }

    [Fact(DisplayName =
        "SQLite: a missing nullable bool column is an additive change the apply adds as boolean (QA F2)")]
    public async Task A_missing_sqlite_bool_column_is_additive()
    {
        var model = Model(Flags(flag: true));
        var (db, database, source) = Open(model, Flags(flag: false));

        var report = await DevelopmentSchemaSync.ApplyAsync(db, model);

        Assert.Equal([(SchemaDiffChangeKind.AddNullableColumn, "flag")],
            report.Changes.Select(c => (c.Kind, c.Object.Column)));
        Assert.Equal("ALTER TABLE \"flags\" ADD COLUMN \"flag\" boolean", source.Executed[0]);
        Assert.Single(Syncs(database));
    }

    [Fact(DisplayName = "apply refuses a destructive difference, lists it and runs nothing")]
    public async Task Apply_refuses_a_destructive_change()
    {
        var model = Model(Items(added: true));
        var (db, _, source) = Open(model, Items(added: true, extra: true));

        var error = await Assert.ThrowsAsync<DevelopmentSchemaSyncException>(() =>
            DevelopmentSchemaSync.ApplyAsync(db, model));

        Assert.Equal(SchemaDiffStatus.ManualRequired, error.Report.Status);
        Assert.Contains("nothing was applied (ManualRequired)", error.Message, StringComparison.Ordinal);
        Assert.Contains("DropColumn items.extra (Destructive, absent-from-target)",
            error.Message, StringComparison.Ordinal);
        Assert.Empty(source.Executed);
    }

    [Fact(DisplayName =
        "apply refuses an additive change that comes with a destructive one: nothing of the safe part runs")]
    public async Task Apply_refuses_a_mixed_plan_whole()
    {
        var model = Model(Items(added: true));
        var (db, _, source) = Open(model, Items(added: false, extra: true));

        var error = await Assert.ThrowsAsync<DevelopmentSchemaSyncException>(() =>
            DevelopmentSchemaSync.ApplyAsync(db, model));

        Assert.Contains("AddNullableColumn items.added (Additive", error.Message, StringComparison.Ordinal);
        Assert.Contains("DropColumn items.extra (Destructive", error.Message, StringComparison.Ordinal);
        Assert.Empty(source.Executed);
    }

    [Fact(DisplayName = "apply refuses unknown metadata as incomplete and names the table")]
    public async Task Apply_refuses_unknown_metadata()
    {
        var model = Model(Items(added: true));
        var (db, database, source) = Open(model, Items(added: true));
        database.UnknownTable = "items";

        var error = await Assert.ThrowsAsync<DevelopmentSchemaSyncException>(() =>
            DevelopmentSchemaSync.ApplyAsync(db, model));

        Assert.Equal(SchemaDiffStatus.Incomplete, error.Report.Status);
        Assert.Contains("UnknownMetadata items (Unknown, existence)", error.Message, StringComparison.Ordinal);
        Assert.Empty(source.Executed);
    }

    [Fact(DisplayName = "apply refuses an inconsistent observation even with no change, and says there was none")]
    public async Task Apply_refuses_an_inconsistent_observation()
    {
        var model = Model(Items(added: true));
        var (db, database, source) = Open(model, Items(added: true));
        database.Consistent = false;

        var error = await Assert.ThrowsAsync<DevelopmentSchemaSyncException>(() =>
            DevelopmentSchemaSync.ApplyAsync(db, model));

        Assert.Contains("Changes: [].", error.Message, StringComparison.Ordinal);
        Assert.Contains("inconsistent-observation", error.Message, StringComparison.Ordinal);
        Assert.Empty(source.Executed);
    }

    // A foreign key on the table "items" (its "original" column) to "fresh_items", and a child table that has one.
    private static EntityDescriptor Keyed(EntityDescriptor items) => items.ForeignKey(new ForeignKeyDescriptor(
        "fk_items_fresh", "original", new ForeignKeyTarget("fresh_items", "id"), ReferentialAction.Restrict));

    private static EntityDescriptor Child() => EntityDescriptor.Of("Child", "children", true)
        .Property("Id", "id", ColumnType.Text, false, true)
        .Property("ItemId", "item_id", ColumnType.Text, true, false)
        .ForeignKey(new ForeignKeyDescriptor(
            "fk_child_item", "item_id", new ForeignKeyTarget("items", "id"), ReferentialAction.Restrict));

    [Fact(DisplayName = "a database that matches a model with a foreign key is NoOp, and apply runs nothing")]
    public async Task A_matching_database_with_a_foreign_key_is_noop()
    {
        var model = Model(Keyed(Items(added: true)), Fresh());
        var (db, database, source) = Open(model, Items(added: true), Fresh());
        // The database holds the declared key (ORML-359 compares it; before, the scripted database held none).
        database.Keys["items"] = [new("fk_items_fresh", ["original"], new(null, "fresh_items", ["id"]),
            new(SchemaForeignKeyAction.Restrict, SchemaForeignKeyAction.NoAction, true))];

        var preview = await DevelopmentSchemaSync.PreviewAsync(db, model);
        var applied = await DevelopmentSchemaSync.ApplyAsync(db, model);

        Assert.Equal(SchemaDiffStatus.NoOp, preview.Status);
        Assert.Equal(SchemaDiffStatus.NoOp, applied.Status);
        Assert.Empty(source.Executed);
    }

    [Fact(DisplayName =
        "a new column on a table that declares a foreign key, or a new table with one, is refused and nothing runs")]
    public async Task A_foreign_key_table_is_not_created_or_given_a_column()
    {
        var added = Model(Keyed(Items(added: true)), Fresh());
        var created = Model(Items(added: true), Child());

        foreach (var (model, tables) in new[]
            { (added, new[] { Items(added: false), Fresh() }), (created, new[] { Items(added: true) }) })
        {
            var (db, _, source) = Open(model, tables);

            var preview = await DevelopmentSchemaSync.PreviewAsync(db, model);
            var refusal = await Assert.ThrowsAsync<DevelopmentSchemaSyncException>(() =>
                DevelopmentSchemaSync.ApplyAsync(db, model));

            Assert.Equal(SchemaDiffStatus.ManualRequired, preview.Status);
            Assert.Equal(SchemaDiffStatus.ManualRequired, refusal.Report.Status);
            Assert.Empty(source.Executed);
        }
    }

    [Theory(DisplayName = "a history row under the sync prefix without exactly six digits is a classified failure")]
    [InlineData("000001\n")]
    [InlineData("00001")]
    [InlineData("0000010")]
    [InlineData("+00001_abc")]
    [InlineData("0000011_abc__schema_diff_coverage_def")]
    public async Task A_history_row_needs_exactly_six_digits(string suffix)
    {
        var model = Model(Items(added: true));
        var (db, database, source) = Open(model, Items(added: false));
        database.Applied.Add(DevelopmentSchemaSync.VersionPrefix + suffix);

        var failure = await Assert.ThrowsAsync<SchemaDiffException>(() => DevelopmentSchemaSync.ApplyAsync(db, model));

        Assert.Equal(SchemaDiffError.HistoryMismatch, failure.Error);
        Assert.Empty(source.Executed);
    }

    [Fact(DisplayName =
        "a provider without schema diff, or without a default namespace, is refused before any connection")]
    public async Task Unsupported_providers_are_refused()
    {
        var source = new RecordingDataSource();
        await using var plain = new OrmContext(source, new NoDiffProvider());
        await using var nameless = new OrmContext(source, new NoNamespaceProvider());
        var model = Model(Items(added: true));

        foreach (var db in new[] { plain, nameless })
        {
            var preview = await Assert.ThrowsAsync<SchemaDiffException>(() =>
                DevelopmentSchemaSync.PreviewAsync(db, model));
            var apply = await Assert.ThrowsAsync<SchemaDiffException>(() =>
                DevelopmentSchemaSync.ApplyAsync(db, model));
            Assert.Equal(SchemaDiffError.UnsupportedProvider, preview.Error);
            Assert.Equal(SchemaDiffError.UnsupportedProvider, apply.Error);
        }
        Assert.Equal(0, source.Opened);
    }

    [Fact(DisplayName = "a null context or model is an argument error")]
    public async Task Null_arguments_are_refused()
    {
        var (db, _, _) = Open(Model(Items(true)));

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            DevelopmentSchemaSync.PreviewAsync(null!, Model(Items(true))));
        await Assert.ThrowsAsync<ArgumentNullException>(() => DevelopmentSchemaSync.PreviewAsync(db, null!));
    }

    [Fact(DisplayName = "PostgreSQL inspects public and SQLite main by default")]
    public void The_shipped_providers_name_their_default_namespace()
    {
        Assert.Equal("public", PostgresProvider.Instance.DefaultNamespace);
        Assert.Equal("main", SqliteProvider.Instance.DefaultNamespace);
    }
}
