using System.Reflection;
using Neemle.OrmLite.Generated;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration;

public sealed class MaterializedViewTests
{
    private static ViewDefinition Snapshot(OrmContext db) =>
        new MigrationBuilder(db.Provider).From<MvSource>().Where(s => s.Rank > 0)
            .AsView<MvSnapshot>(c => c.Column(v => v.Id, s => s.Id).Column(v => v.Label, s => s.Label));

    private static ViewDefinition Plain(OrmContext db) =>
        new MigrationBuilder(db.Provider).From<MvSource>()
            .AsView<MvPlain>(c => c.Column(v => v.Id, s => s.Id).Column(v => v.Label, s => s.Label));

    private static async Task SourceAsync(Scratch scratch, params (string Label, int Rank)[] rows)
    {
        foreach (var (label, rank) in rows)
            await MvSourceOrm.InsertAsync(scratch.Db, new MvSource { Id = Guid.NewGuid(), Label = label, Rank = rank });
    }

    private static async Task<string[]> LabelsAsync(OrmContext db) =>
        (await MvSnapshotOrm.Query(db).ToListAsync()).Select(r => r.Label).Order(StringComparer.Ordinal).ToArray();

    [SkippableFact(DisplayName = "PostgreSQL: create a materialized view, read it, change the" +
        " base rows, see stale rows, refresh, read the new rows")]
    public async Task Postgres_materialized_view_lifecycle()
    {
        await using var scratch = await Scratch.OpenAsync("postgres");
        await MigrationRunner.ApplyAsync(scratch.Db.DataSource, scratch.Db.Provider,
            OrmSchema.Of("mvit", MvSourceOrm.Descriptor).Baseline());
        await SourceAsync(scratch, ("a", 1), ("b", 2), ("hidden", 0));
        var create = new MigrationBuilder(scratch.Db.Provider).CreateViews(Snapshot(scratch.Db), Plain(scratch.Db));

        await MigrationRunner.ApplyAsync(scratch.Db.DataSource, scratch.Db.Provider, create.Nodes);

        Assert.Equal("m", await scratch.ScalarAsync("SELECT relkind FROM pg_class WHERE relname = 'mv_snapshot'"));
        Assert.Equal("v", await scratch.ScalarAsync("SELECT relkind FROM pg_class WHERE relname = 'mv_plain'"));
        Assert.Equal(Snapshot(scratch.Db).Marker(scratch.Db.Provider),
            await scratch.ScalarAsync("SELECT obj_description('mv_snapshot'::regclass, 'pg_class')"));
        Assert.Equal(["a", "b"], await LabelsAsync(scratch.Db));

        await SourceAsync(scratch, ("c", 3));
        await scratch.ExecuteAsync("UPDATE mv_source SET label = 'a2' WHERE label = 'a'");
        Assert.Equal(["a", "b"], await LabelsAsync(scratch.Db));

        await scratch.Db.RefreshMaterializedViewAsync<MvSnapshot>();
        Assert.Equal(["a2", "b", "c"], await LabelsAsync(scratch.Db));
        Assert.Equal(3, (await MvPlainOrm.Query(scratch.Db).ToListAsync()).Count(r => r.Label != "hidden"));

        await MigrationRunner.ApplyAsync(scratch.Db.DataSource, scratch.Db.Provider,
            new MigrationBuilder(scratch.Db.Provider).DropViews(Snapshot(scratch.Db), Plain(scratch.Db)).Nodes);
        Assert.Equal("0",
            await scratch.ScalarAsync("SELECT count(*) FROM pg_class WHERE relname IN ('mv_snapshot', 'mv_plain')"));
    }

    [SkippableFact(DisplayName =
        "PostgreSQL: the diagnostics sink reports the refresh as a Ddl statement, as the provider builds it (QA F3)")]
    public async Task Postgres_refresh_is_reported_as_ddl()
    {
        await using var scratch = await Scratch.OpenAsync("postgres");
        await MigrationRunner.ApplyAsync(scratch.Db.DataSource, scratch.Db.Provider,
            OrmSchema.Of("mvit", MvSourceOrm.Descriptor).Baseline());
        await MigrationRunner.ApplyAsync(scratch.Db.DataSource, scratch.Db.Provider,
            new MigrationBuilder(scratch.Db.Provider).CreateView(Snapshot(scratch.Db)).Nodes);
        var sink = new RecordingSink();
        var options = new OrmLiteOptions { Provider = "postgres", ConnectionString = scratch.PostgresConnection };
        options.Diagnostics.Sink = sink;
        options.Diagnostics.StatementLevel = OrmLogLevel.Debug;
        await using var observed = await OrmLite.OpenAsync(options);

        await observed.RefreshMaterializedViewAsync<MvSnapshot>();

        var refresh = Assert.Single(sink.Statements,
            s => s.Text.StartsWith("REFRESH MATERIALIZED VIEW", StringComparison.Ordinal));
        Assert.Equal(StatementKind.Ddl, refresh.Kind);
        Assert.Null(refresh.Error);
    }

    private sealed class RecordingSink : IOrmDiagnosticsSink
    {
        private readonly List<StatementEvent> _statements = [];

        public IReadOnlyList<StatementEvent> Statements
        {
            get { lock (_statements) return _statements.ToArray(); }
        }

        public void OnStatement(StatementEvent statement)
        {
            lock (_statements) _statements.Add(statement);
        }

        public void OnTransaction(TransactionEvent transaction) { }
    }

    [SkippableFact(DisplayName = "PostgreSQL: the derived Down drops the materialized view, and" +
        " a refresh of a missing one is the server's error")]
    public async Task Postgres_down_and_driver_error()
    {
        await using var scratch = await Scratch.OpenAsync("postgres");
        await MigrationRunner.ApplyAsync(scratch.Db.DataSource, scratch.Db.Provider,
            OrmSchema.Of("mvit", MvSourceOrm.Descriptor).Baseline());
        var create = new MigrationBuilder(scratch.Db.Provider).CreateView(Snapshot(scratch.Db)).Nodes.Single();
        await MigrationRunner.ApplyAsync(scratch.Db.DataSource, scratch.Db.Provider, [create]);

        await MigrationRunner.ApplyAsync(scratch.Db.DataSource, scratch.Db.Provider, [MigrationOps.Inverse(create)!]);

        Assert.Equal("0", await scratch.ScalarAsync("SELECT count(*) FROM pg_class WHERE relname = 'mv_snapshot'"));
        var missing = await Assert.ThrowsAsync<Npgsql.PostgresException>(
            () => scratch.Db.RefreshMaterializedViewAsync<MvSnapshot>());
        Assert.Equal("42P01", missing.SqlState);
    }

    [SkippableFact(DisplayName = "PostgreSQL: ReplaceView of a materialized view reaches the server, which" +
        " has no CREATE OR REPLACE for it, and its error propagates")]
    public async Task Postgres_replace_is_the_servers_call()
    {
        await using var scratch = await Scratch.OpenAsync("postgres");
        await MigrationRunner.ApplyAsync(scratch.Db.DataSource, scratch.Db.Provider,
            OrmSchema.Of("mvit", MvSourceOrm.Descriptor).Baseline());

        await Assert.ThrowsAnyAsync<Npgsql.PostgresException>(() => MigrationRunner.ApplyAsync(scratch.Db.DataSource,
            scratch.Db.Provider, new MigrationBuilder(scratch.Db.Provider).ReplaceView(Snapshot(scratch.Db)).Nodes));

        Assert.Equal("0", await scratch.ScalarAsync("SELECT count(*) FROM pg_class WHERE relname = 'mv_snapshot'"));
    }

    [SkippableFact(DisplayName = "SQLite: creating, dropping or refreshing a materialized view" +
        " is refused with CapabilityNotSupportedException, and nothing is created")]
    public async Task Sqlite_refuses_before_io()
    {
        await using var scratch = await Scratch.OpenAsync("sqlite");
        await MigrationRunner.ApplyAsync(scratch.Db.DataSource, scratch.Db.Provider,
            OrmSchema.Of("mvit", MvSourceOrm.Descriptor).Baseline());
        var before = await scratch.ScalarAsync(
            "SELECT group_concat(name, ',') FROM (SELECT name FROM sqlite_master ORDER BY name)");

        var create = await Assert.ThrowsAsync<CapabilityNotSupportedException>(() => MigrationRunner.ApplyAsync(
            scratch.Db.DataSource, scratch.Db.Provider,
            new MigrationBuilder(scratch.Db.Provider).CreateView(Snapshot(scratch.Db)).Nodes));
        var drop = await Assert.ThrowsAsync<CapabilityNotSupportedException>(() => MigrationRunner.ApplyAsync(
            scratch.Db.DataSource, scratch.Db.Provider,
            new MigrationBuilder(scratch.Db.Provider).DropViews(Snapshot(scratch.Db)).Nodes));
        var refresh = await Assert.ThrowsAsync<CapabilityNotSupportedException>(
            () => scratch.Db.RefreshMaterializedViewAsync<MvSnapshot>());

        Assert.All(new[] { create, drop, refresh }, e => Assert.Equal(Capability.MaterializedView, e.Capability));
        Assert.Equal(before,
            await scratch.ScalarAsync(
                "SELECT group_concat(name, ',') FROM (SELECT name FROM sqlite_master ORDER BY name)"));
    }

    [SkippableFact(DisplayName = "a refresh of an ordinary view or of no context is refused before any statement")]
    public async Task Refresh_refuses_what_is_not_materialized()
    {
        await using var scratch = await Scratch.OpenAsync("sqlite");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => scratch.Db.RefreshMaterializedViewAsync<MvPlain>());
        await Assert.ThrowsAsync<ArgumentNullException>(
            () => MaterializedViews.RefreshMaterializedViewAsync<MvSnapshot>(null!));

        Assert.Contains("'mv_plain' is not a materialized view", error.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the compiled consumer keeps the declaration:" +
        " mv_snapshot is declared materialized, mv_plain is not")]
    public void The_declaration_is_compiled_in()
    {
        Assert.True(typeof(MvSnapshot).GetCustomAttribute<ViewAttribute>()!.Materialized);
        Assert.False(typeof(MvPlain).GetCustomAttribute<ViewAttribute>()!.Materialized);
    }
}
