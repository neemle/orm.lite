using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Fakes;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit;

public sealed class MaterializedViewTests
{
    private const string Select =
        "SELECT \"unit_source\".\"id\" AS \"id\", \"unit_source\".\"label\" AS \"label\" FROM \"unit_source\"";

    public MaterializedViewTests() => MaterializedViewModel.Ensure();

    [Fact(DisplayName = "[View] is an ordinary view unless Materialized is set")]
    public void The_attribute_carries_the_flag()
    {
        Assert.False(new ViewAttribute("v").Materialized);
        Assert.True(new ViewAttribute("v") { Materialized = true }.Materialized);
    }

    [Fact(DisplayName = "a materialized descriptor is also a view, an ordinary view is not materialized")]
    public void The_descriptor_flags_a_materialized_view()
    {
        var materialized = EntityDescriptor.Of("M", "m", false).MaterializedView();
        var plain = EntityDescriptor.Of("P", "p", false).View();

        Assert.True(materialized.IsView);
        Assert.True(materialized.IsMaterializedView);
        Assert.True(plain.IsView);
        Assert.False(plain.IsMaterializedView);
    }

    [Fact(DisplayName = "re-registering a type as an ordinary view clears its materialized flag")]
    public void Registration_follows_the_last_descriptor()
    {
        OrmMeta.Register<UnitReRegistered>(
            MaterializedViewModel.Describe<UnitReRegistered>("unit_re", false).MaterializedView());
        Assert.True(ReRegistered().Materialized);

        OrmMeta.Register<UnitReRegistered>(MaterializedViewModel.Describe<UnitReRegistered>("unit_re", false).View());

        Assert.False(ReRegistered().Materialized);
        Assert.True(OrmMeta.IsView(typeof(UnitReRegistered)));
    }

    private static ViewDefinition ReRegistered() =>
        new MigrationBuilder(PostgresProvider.Instance).From<UnitSource>()
            .AsView<UnitReRegistered>(c => c.Column(v => v.Id, s => s.Id).Column(v => v.Label, s => s.Label));

    [Fact(DisplayName = "AsView copies the materialized flag of the view entity into the definition")]
    public void AsView_copies_the_flag()
    {
        Assert.True(MaterializedViewModel.Snapshot(PostgresProvider.Instance).Materialized);
        Assert.False(MaterializedViewModel.Plain(PostgresProvider.Instance).Materialized);
    }

    [Fact(DisplayName = "PostgreSQL: a materialized definition is created with CREATE MATERIALIZED" +
        " VIEW and marked with a comment on the materialized view")]
    public void Postgres_creates_a_materialized_view()
    {
        var view = MaterializedViewModel.Snapshot(PostgresProvider.Instance);

        var text = new MigrationBuilder(PostgresProvider.Instance).CreateView(view).Render(PostgresProvider.Instance);

        Assert.Equal(
        [
            "CREATE MATERIALIZED VIEW \"unit_snapshot\" AS " + Select,
            "COMMENT ON MATERIALIZED VIEW \"unit_snapshot\" IS '" + view.Marker(PostgresProvider.Instance) + "'",
        ], text);
    }

    [Fact(DisplayName = "PostgreSQL: an ordinary definition keeps CREATE VIEW and COMMENT ON VIEW")]
    public void Postgres_keeps_an_ordinary_view()
    {
        var view = MaterializedViewModel.Plain(PostgresProvider.Instance);

        var text = new MigrationBuilder(PostgresProvider.Instance).CreateView(view).Render(PostgresProvider.Instance);

        Assert.StartsWith("CREATE VIEW \"unit_plain_snapshot\" AS SELECT ", text[0], StringComparison.Ordinal);
        Assert.StartsWith("COMMENT ON VIEW \"unit_plain_snapshot\" IS '", text[1], StringComparison.Ordinal);
    }

    [Fact(DisplayName = "PostgreSQL: ReplaceView passes the flag through, and the server, which" +
        " has no CREATE OR REPLACE for a materialized view, decides")]
    public void Postgres_replace_passes_the_flag_through()
    {
        var view = MaterializedViewModel.Snapshot(PostgresProvider.Instance);

        var text = new MigrationBuilder(PostgresProvider.Instance).ReplaceView(view).Render(PostgresProvider.Instance);

        Assert.Equal("CREATE OR REPLACE MATERIALIZED VIEW \"unit_snapshot\" AS " + Select, text[0]);
    }

    [Fact(DisplayName = "PostgreSQL: DropViews drops a materialized view with DROP" +
        " MATERIALIZED VIEW and an ordinary one with DROP VIEW")]
    public void Postgres_drops_each_kind()
    {
        var text = new MigrationBuilder(PostgresProvider.Instance)
            .DropViews(MaterializedViewModel.Snapshot(PostgresProvider.Instance),
                MaterializedViewModel.Plain(PostgresProvider.Instance))
            .Render(PostgresProvider.Instance);

        Assert.Equal(["DROP VIEW IF EXISTS \"unit_plain_snapshot\"",
            "DROP MATERIALIZED VIEW IF EXISTS \"unit_snapshot\""], text);
    }

    [Fact(DisplayName = "the derived Down of a materialized CreateView drops the materialized view")]
    public void The_derived_down_drops_the_materialized_view()
    {
        var view = MaterializedViewModel.Snapshot(PostgresProvider.Instance);

        var down = MigrationOps.Inverse(new CreateView(view.View, view.Query) { Materialized = true });

        Assert.Equal(new DropView("unit_snapshot") { Materialized = true }, down);
        Assert.Equal(new DropView("unit_snapshot"), MigrationOps.Inverse(new CreateView(view.View, view.Query)));
    }

    [Fact(DisplayName = "the materialized nodes require the MaterializedView capability, the ordinary ones do not")]
    public void The_nodes_require_the_capability()
    {
        var view = MaterializedViewModel.Snapshot(PostgresProvider.Instance);

        Assert.Equal([Capability.ObjectMarker, Capability.MaterializedView],
            new CreateView(view.View, view.Query) { Materialized = true }.Requires());
        Assert.Equal([Capability.ObjectMarker], new CreateView(view.View, view.Query).Requires());
        Assert.Equal([Capability.MaterializedView], new DropView("v") { Materialized = true }.Requires());
        Assert.Empty(new DropView("v").Requires());
    }

    [Fact(DisplayName = "PostgreSQL has materialized views natively, SQLite has none")]
    public void The_capability_per_provider()
    {
        Assert.Equal(Support.Native, PostgresProvider.Instance.Capabilities.Of(Capability.MaterializedView));
        Assert.Equal(Support.None, SqliteProvider.Instance.Capabilities.Of(Capability.MaterializedView));
        Assert.Contains("MaterializedView=Native", PostgresProvider.Instance.Capabilities.Manifest());
        Assert.Contains("MaterializedView=None", SqliteProvider.Instance.Capabilities.Manifest());
    }

    [Fact(DisplayName = "SQLite refuses every materialized node with CapabilityNotSupportedException while validating")]
    public void Sqlite_refuses_the_materialized_nodes()
    {
        var view = MaterializedViewModel.Snapshot(SqliteProvider.Instance);
        var planner = SqliteProvider.Instance.Planner!;

        var create = Assert.Throws<CapabilityNotSupportedException>(() =>
            planner.Validate([new CreateView(view.View, view.Query) { Materialized = true }]));
        var drop = Assert.Throws<CapabilityNotSupportedException>(() =>
            planner.Validate([new DropView(view.View) { Materialized = true }]));
        var refresh = Assert.Throws<CapabilityNotSupportedException>(() =>
            ((ISqlProvider)SqliteProvider.Instance).RefreshMaterializedView(view.View));

        Assert.All(new[] { create, drop, refresh }, e => Assert.Equal(Capability.MaterializedView, e.Capability));
        Assert.Equal("sqlite", refresh.Provider);
        Assert.Equal("unit_snapshot", refresh.Table);
    }

    [Fact(DisplayName = "PostgreSQL writes REFRESH MATERIALIZED VIEW with the name quoted")]
    public void Postgres_writes_the_refresh()
    {
        var statement = PostgresProvider.Instance.RefreshMaterializedView("unit \"snapshot\"");

        Assert.Equal("REFRESH MATERIALIZED VIEW \"unit \"\"snapshot\"\"\"", statement.Text);
        Assert.Empty(statement.Parameters);
        Assert.Equal(StatementKind.Ddl, statement.Kind);
    }

    [Fact(DisplayName = "RefreshMaterializedViewAsync runs one REFRESH statement on one connection")]
    public async Task Refresh_runs_one_statement()
    {
        var source = new RecordingDataSource();
        await using var db = new OrmContext(source, PostgresProvider.Instance);

        await db.RefreshMaterializedViewAsync<UnitSnapshot>();

        Assert.Equal(1, source.Opened);
        Assert.Equal(["REFRESH MATERIALIZED VIEW \"unit_snapshot\""], source.Executed);
    }

    [Fact(DisplayName = "RefreshMaterializedViewAsync on SQLite refuses with" +
        " CapabilityNotSupportedException and opens no connection")]
    public async Task Refresh_is_refused_before_io_on_sqlite()
    {
        var source = new RecordingDataSource();
        await using var db = new OrmContext(source, SqliteProvider.Instance);

        var error = await Assert.ThrowsAsync<CapabilityNotSupportedException>(
            () => db.RefreshMaterializedViewAsync<UnitSnapshot>());

        Assert.Equal(Capability.MaterializedView, error.Capability);
        Assert.Equal(0, source.Opened);
        Assert.Empty(source.Executed);
    }

    [Fact(DisplayName = "RefreshMaterializedViewAsync refuses an ordinary view and a table, and opens no connection")]
    public async Task Refresh_refuses_what_is_not_materialized()
    {
        var source = new RecordingDataSource();
        await using var db = new OrmContext(source, PostgresProvider.Instance);

        var view = await Assert.ThrowsAsync<InvalidOperationException>(
            () => db.RefreshMaterializedViewAsync<UnitPlainSnapshot>());
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.RefreshMaterializedViewAsync<UnitSource>());

        Assert.Contains("'unit_plain_snapshot' is not a materialized view", view.Message, StringComparison.Ordinal);
        Assert.Equal(0, source.Opened);
        await Assert.ThrowsAsync<ArgumentNullException>(
            () => MaterializedViews.RefreshMaterializedViewAsync<UnitSnapshot>(null!));
    }
}
