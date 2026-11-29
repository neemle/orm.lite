using System.Data.Common;
using System.Reflection;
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

    private static OrmSchema Model(params EntityDescriptor[] entities) => OrmSchema.Of(Token, entities);

    private static (OrmContext Db, ScriptedSchemaProvider Database) Open(params EntityDescriptor[] tables)
    {
        var database = new ScriptedSchemaProvider();
        database.Tables.AddRange(tables);
        database.Applied.Add(OrmSchema.BaselinePrefix + Token);
        return (new OrmContext(new RecordingDataSource(), database), database);
    }

    // DevelopmentSchemaSync hands the reviewed artifact to SchemaDiffFixtureRunner, or a new model's contributions to
    // MigrationRunner, through an internal overload that takes both. The Runtime grants its internals to the library test
    // assembly only (a roster test pins that), so the unit tier reaches the overload by reflection and passes recorders.
    private static Task<SchemaDiffReport> ApplyWith(OrmContext db, OrmSchema model, Runner runner)
    {
        var method = typeof(DevelopmentSchemaSync).GetMethods(BindingFlags.NonPublic | BindingFlags.Static)
            .Single(m => m.Name == nameof(DevelopmentSchemaSync.ApplyAsync));
        var upgrade = new Func<OrmContext, SchemaDiffFixtureRequest, CancellationToken, Task<SchemaDiffApplyResult>>(runner.RunAsync);
        var create = new Func<DbDataSource, ISqlProvider, IEnumerable<MigrationContribution>, CancellationToken, Task>(runner.CreateAsync);
        return (Task<SchemaDiffReport>)method.Invoke(null, [db, model, upgrade, create, CancellationToken.None])!;
    }

    private sealed class Runner
    {
        public List<SchemaDiffFixtureRequest> Requests { get; } = [];

        public List<string> Created { get; } = [];

        public Task<SchemaDiffApplyResult> RunAsync(OrmContext context, SchemaDiffFixtureRequest request, CancellationToken ct)
        {
            Requests.Add(request);
            return Task.FromResult<SchemaDiffApplyResult>(null!);
        }

        public Task CreateAsync(DbDataSource source, ISqlProvider provider, IEnumerable<MigrationContribution> contributions,
            CancellationToken ct)
        {
            Created.AddRange(contributions.Select(c => c.Version));
            return Task.CompletedTask;
        }
    }

    [Fact(DisplayName = "preview of a database that matches the model is NoOp, and apply then runs nothing")]
    public async Task A_matching_database_is_noop()
    {
        var (db, _) = Open(Items(added: true));
        var model = Model(Items(added: true), ReadOnlyView());
        var runner = new Runner();

        var preview = await DevelopmentSchemaSync.PreviewAsync(db, model);
        var applied = await ApplyWith(db, model, runner);
        var viaPublic = await DevelopmentSchemaSync.ApplyAsync(db, model);

        Assert.Equal(SchemaDiffStatus.NoOp, preview.Status);
        Assert.Equal(SchemaDiffStatus.NoOp, applied.Status);
        Assert.Equal(SchemaDiffStatus.NoOp, viaPublic.Status);
        Assert.Empty(runner.Requests);
    }

    [Fact(DisplayName = "preview lists a missing nullable column and a missing table as additive changes")]
    public async Task Preview_lists_additive_changes()
    {
        var (db, _) = Open(Items(added: false));

        var report = await DevelopmentSchemaSync.PreviewAsync(db, Model(Items(added: true), Fresh()));

        Assert.Equal(SchemaDiffStatus.Changes, report.Status);
        Assert.Equal(
            [(SchemaDiffChangeKind.CreateTable, "fresh_items", (string?)null), (SchemaDiffChangeKind.AddNullableColumn, "items", "added")],
            report.Changes.Select(c => (c.Kind, c.Object.Table, c.Object.Column)));
        Assert.All(report.Changes, c => Assert.Equal(SchemaDiffImpact.Additive, c.Impact));
    }

    [Fact(DisplayName = "apply hands the reviewed artifact of the additive changes to the fixture runner as an observed upgrade")]
    public async Task Apply_runs_the_reviewed_artifact()
    {
        var (db, _) = Open(Items(added: false));
        var model = Model(Items(added: true));
        var runner = new Runner();

        var report = await ApplyWith(db, model, runner);

        Assert.Equal(SchemaDiffStatus.Changes, report.Status);
        var request = Assert.Single(runner.Requests);
        Assert.Equal(SchemaDiffFixtureMode.UpgradeObserved, request.Mode);
        Assert.Equal(request.Artifact.ReviewDigest, request.Review.ExpectedReviewDigest);
        Assert.Equal("development", request.Review.FixtureScopeId);
        Assert.Same(model, request.Lineage.CurrentSchema);
        Assert.Empty(request.Lineage.RequiredAppliedManualVersions);
        Assert.StartsWith(DevelopmentSchemaSync.VersionPrefix + "000001_", request.Artifact.Version, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the version counts the development syncs already applied, ignoring their coverage rows and other migrations")]
    public async Task The_version_counts_earlier_syncs()
    {
        var (db, database) = Open(Items(added: false));
        database.Applied.Add("0300_user_migration");
        database.Applied.Add(DevelopmentSchemaSync.VersionPrefix + "000001_abc");
        database.Applied.Add(DevelopmentSchemaSync.VersionPrefix + "000001_abc__schema_diff_coverage_def");
        var runner = new Runner();

        await ApplyWith(db, Model(Items(added: true)), runner);

        Assert.StartsWith(DevelopmentSchemaSync.VersionPrefix + "000002_", Assert.Single(runner.Requests).Artifact.Version,
            StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a development sync that only left its coverage row still counts: the next one takes the following number")]
    public async Task A_coverage_row_counts_as_a_sync()
    {
        var (db, database) = Open(Items(added: false));
        database.Applied.Add(DevelopmentSchemaSync.VersionPrefix + "000003_abc__schema_diff_coverage_def");
        var runner = new Runner();

        await ApplyWith(db, Model(Items(added: true)), runner);

        Assert.StartsWith(DevelopmentSchemaSync.VersionPrefix + "000004_", Assert.Single(runner.Requests).Artifact.Version,
            StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a model whose baseline is not in the history is created by its own migrations, whatever else the history holds")]
    public async Task A_new_model_is_created_by_its_migrations()
    {
        var (db, database) = Open();
        database.Applied.Clear();
        database.Applied.Add("0000_baseline_other");
        database.Applied.Add(DevelopmentSchemaSync.VersionPrefix + "000001_abc");
        var runner = new Runner();
        var model = Model(Items(added: true), Fresh());

        var report = await ApplyWith(db, model, runner);

        Assert.Equal([SchemaDiffChangeKind.CreateTable, SchemaDiffChangeKind.CreateTable], report.Changes.Select(c => c.Kind));
        Assert.Equal(model.Contributions().Select(c => c.Version), runner.Created);
        Assert.Empty(runner.Requests);
    }

    [Fact(DisplayName = "a model whose baseline is in the history but whose tables are gone gets them back as an observed upgrade")]
    public async Task A_migrated_model_without_tables_is_upgraded()
    {
        var (db, _) = Open();
        var runner = new Runner();

        var report = await ApplyWith(db, Model(Items(added: true)), runner);

        Assert.Equal([SchemaDiffChangeKind.CreateTable], report.Changes.Select(c => c.Kind));
        Assert.Equal(SchemaDiffFixtureMode.UpgradeObserved, Assert.Single(runner.Requests).Mode);
        Assert.Empty(runner.Created);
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

    [Fact(DisplayName = "SQLite: a bool column stored as boolean matches the model, so a migrated bool table is NoOp (QA F2)")]
    public async Task A_sqlite_bool_column_matches()
    {
        var (db, _) = Open(Flags(flag: true));

        var report = await DevelopmentSchemaSync.PreviewAsync(db, Model(Flags(flag: true)));

        Assert.Equal(SchemaDiffStatus.NoOp, report.Status);
        Assert.Empty(report.Changes);
    }

    [Fact(DisplayName = "SQLite: a missing nullable bool column is an additive change the upgrade applies (QA F2)")]
    public async Task A_missing_sqlite_bool_column_is_additive()
    {
        var (db, _) = Open(Flags(flag: false));
        var runner = new Runner();

        var report = await ApplyWith(db, Model(Flags(flag: true)), runner);

        Assert.Equal([(SchemaDiffChangeKind.AddNullableColumn, "flag")], report.Changes.Select(c => (c.Kind, c.Object.Column)));
        Assert.Equal(SchemaDiffFixtureMode.UpgradeObserved, Assert.Single(runner.Requests).Mode);
    }

    [Fact(DisplayName = "apply refuses a destructive difference, lists it and runs nothing")]
    public async Task Apply_refuses_a_destructive_change()
    {
        var (db, _) = Open(Items(added: true, extra: true));
        var runner = new Runner();

        var error = await Assert.ThrowsAsync<DevelopmentSchemaSyncException>(() =>
            ApplyWith(db, Model(Items(added: true)), runner));

        Assert.Equal(SchemaDiffStatus.ManualRequired, error.Report.Status);
        Assert.Contains("nothing was applied (ManualRequired)", error.Message, StringComparison.Ordinal);
        Assert.Contains("DropColumn items.extra (Destructive, absent-from-target)", error.Message, StringComparison.Ordinal);
        Assert.Empty(runner.Requests);
    }

    [Fact(DisplayName = "apply refuses an additive change that comes with a destructive one: nothing of the safe part runs")]
    public async Task Apply_refuses_a_mixed_plan_whole()
    {
        var (db, _) = Open(Items(added: false, extra: true));
        var runner = new Runner();

        var error = await Assert.ThrowsAsync<DevelopmentSchemaSyncException>(() =>
            ApplyWith(db, Model(Items(added: true)), runner));

        Assert.Contains("AddNullableColumn items.added (Additive", error.Message, StringComparison.Ordinal);
        Assert.Contains("DropColumn items.extra (Destructive", error.Message, StringComparison.Ordinal);
        Assert.Empty(runner.Requests);
    }

    [Fact(DisplayName = "apply refuses unknown metadata as incomplete and names the table")]
    public async Task Apply_refuses_unknown_metadata()
    {
        var (db, database) = Open(Items(added: true));
        database.UnknownTable = "items";

        var error = await Assert.ThrowsAsync<DevelopmentSchemaSyncException>(() =>
            ApplyWith(db, Model(Items(added: true)), new Runner()));

        Assert.Equal(SchemaDiffStatus.Incomplete, error.Report.Status);
        Assert.Contains("UnknownMetadata items (Unknown, existence)", error.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "apply refuses an inconsistent observation even with no change, and says there was none")]
    public async Task Apply_refuses_an_inconsistent_observation()
    {
        var (db, database) = Open(Items(added: true));
        database.Consistent = false;

        var error = await Assert.ThrowsAsync<DevelopmentSchemaSyncException>(() =>
            ApplyWith(db, Model(Items(added: true)), new Runner()));

        Assert.Contains("Changes: [].", error.Message, StringComparison.Ordinal);
        Assert.Contains("inconsistent-observation", error.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a provider without schema diff, or without a default namespace, is refused before any connection")]
    public async Task Unsupported_providers_are_refused()
    {
        var source = new RecordingDataSource();
        await using var plain = new OrmContext(source, new NoDiffProvider());
        await using var nameless = new OrmContext(source, new NoNamespaceProvider());
        var model = Model(Items(added: true));

        foreach (var db in new[] { plain, nameless })
        {
            var preview = await Assert.ThrowsAsync<SchemaDiffException>(() => DevelopmentSchemaSync.PreviewAsync(db, model));
            var apply = await Assert.ThrowsAsync<SchemaDiffException>(() => DevelopmentSchemaSync.ApplyAsync(db, model));
            Assert.Equal(SchemaDiffError.UnsupportedProvider, preview.Error);
            Assert.Equal(SchemaDiffError.UnsupportedProvider, apply.Error);
        }
        Assert.Equal(0, source.Opened);
    }

    [Fact(DisplayName = "a null context or model is an argument error")]
    public async Task Null_arguments_are_refused()
    {
        var (db, _) = Open();

        await Assert.ThrowsAsync<ArgumentNullException>(() => DevelopmentSchemaSync.PreviewAsync(null!, Model(Items(true))));
        await Assert.ThrowsAsync<ArgumentNullException>(() => DevelopmentSchemaSync.PreviewAsync(db, null!));
    }

    [Fact(DisplayName = "PostgreSQL inspects public and SQLite main by default")]
    public void The_shipped_providers_name_their_default_namespace()
    {
        Assert.Equal("public", PostgresProvider.Instance.DefaultNamespace);
        Assert.Equal("main", SqliteProvider.Instance.DefaultNamespace);
    }
}
