using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Maintenance;
using Neemle.OrmLite.Tests.Unit.Migrations;

namespace Neemle.OrmLite.Tests.Unit.Comments;

// ORML-283: ObjectComment is Native on PostgreSQL and None on SQLite, which refuses a comment op by name for the whole
// pending run before any migration statement.
public sealed class CommentCapabilityTests
{
    private static readonly SetComment Table = new("docs", null, "x");

    private static readonly SetComment Column = new("docs", "title", "x");

    private static Node[] CreateThenComment() =>
        [new MigrationBuilder(SqliteProvider.Instance).CreateTable("docs", t => t.Column("id", ColumnType.Int64)).Nodes.Single(), Table];

    private static string[] Manifest(string folder, string provider) =>
        File.ReadAllLines(Path.Combine(Repository.Root, "src", folder, "assets", "ormlite.capabilities." + provider + ".txt"));

    [Fact(DisplayName = "ObjectComment is Native on PostgreSQL and None on SQLite, in code and in the manifest each package ships")]
    public void The_levels()
    {
        Assert.Equal(Support.Native, PostgresProvider.Instance.Capabilities.Of(Capability.ObjectComment));
        Assert.Equal(Support.None, SqliteProvider.Instance.Capabilities.Of(Capability.ObjectComment));
        Assert.Contains("ObjectComment=Native", Manifest("Postgres", "postgres"));
        Assert.Contains("ObjectComment=None", Manifest("Sqlite", "sqlite"));
    }

    [Fact(DisplayName = "each manifest is exactly what its provider declares, line for line")]
    public void The_manifests_equal_the_declarations()
    {
        Assert.Equal(PostgresProvider.Instance.Capabilities.Manifest(), Manifest("Postgres", "postgres").Where(l => l.Length > 0));
        Assert.Equal(SqliteProvider.Instance.Capabilities.Manifest(), Manifest("Sqlite", "sqlite").Where(l => l.Length > 0));
    }

    [Fact(DisplayName = "ObjectComment is declared after MaterializedView, and no ordinal or last place is asserted")]
    public void Declared_after_the_view_capability()
    {
        var all = Enum.GetValues<Capability>().ToList();

        Assert.True(all.IndexOf(Capability.ObjectComment) > all.IndexOf(Capability.MaterializedView));
    }

    [Fact(DisplayName = "a comment node asks the provider for ObjectComment and nothing else, and has no children")]
    public void The_node_requires_the_capability()
    {
        Assert.Equal([Capability.ObjectComment], Table.Requires());
        Assert.Equal([Capability.ObjectComment], Column.Requires());
        Assert.Empty(Table.Children());
        Assert.Equal("SetComment", Table.Name);
    }

    public static TheoryData<string, SetComment> Nodes => new()
    {
        { "a table comment", new SetComment("docs", null, "x") },
        { "a column comment", new SetComment("docs", "title", "x") },
        { "a removal", new SetComment("docs", null, null) },
        { "a removal with its prior", new SetComment("docs", "title", null) { Prior = PriorComment.Was("old") } },
    };

    [Theory(DisplayName = "SQLite refuses to compile or validate a comment node, naming the provider, the node and the capability")]
    [MemberData(nameof(Nodes))]
    public void Sqlite_refuses_by_name(string why, SetComment node)
    {
        var compile = Assert.Throws<CapabilityNotSupportedException>(() => DdlCompiler.Compile(node, SqliteProvider.Instance));
        var validate = Assert.Throws<CapabilityNotSupportedException>(() => DdlCompiler.Validate(node, SqliteProvider.Instance));

        foreach (var refusal in new[] { compile, validate })
        {
            Assert.Equal(Capability.ObjectComment, refusal.Capability);
            Assert.Equal("sqlite", refusal.Provider);
            Assert.Equal("SetComment", refusal.Node);
            Assert.Contains("'sqlite'", refusal.Message, StringComparison.Ordinal);
            Assert.Contains("ObjectComment", refusal.Message, StringComparison.Ordinal);
            Assert.Contains("SetComment", refusal.Message, StringComparison.Ordinal);
        }
        Assert.True(why.Length > 0);
    }

    [Fact(DisplayName = "a table comment, a column comment and a removal are all valid on PostgreSQL")]
    public void Postgres_accepts()
    {
        foreach (var node in new[] { Table, Column, Table with { Text = null }, Column with { Prior = PriorComment.Absent } })
            DdlCompiler.Validate(node, PostgresProvider.Instance);
    }

    [Fact(DisplayName = "the SQLite planner refuses a unit that holds a comment op after a good op, and the disposition of the node is Refused")]
    public void The_planner_and_the_disposition()
    {
        var refusal = Assert.Throws<CapabilityNotSupportedException>(() => SqliteProvider.Instance.Planner!.Validate(CreateThenComment()));

        Assert.Equal(Capability.ObjectComment, refusal.Capability);
        Assert.Equal(Disposition.Refused, SqliteDispositions.Of(Table));
        Assert.Equal(Disposition.Refused, SqliteDispositions.Of(Column));
    }

    [Fact(DisplayName = "ApplyAsync of a unit with a comment op on SQLite is refused by name before a connection opens")]
    public async Task Apply_is_refused_before_any_io()
    {
        var log = new UnitLog();
        await using var source = new Migrations.UnitSource(log);

        var refusal = await Assert.ThrowsAsync<CapabilityNotSupportedException>(
            () => MigrationRunner.ApplyAsync(source, SqliteProvider.Instance, CreateThenComment()));

        Assert.Equal(Capability.ObjectComment, refusal.Capability);
        Assert.Empty(log.Lines);
    }

    // PostgreSQL as it renders, with ObjectComment declared None and the runner's own planner: the order of the run (history
    // table, history read, every pending unit validated, then the first unit) is the runner's, not the provider's, so a
    // driver double can show it. The same run on real SQLite is the Integration tier's.
    private sealed class WithoutComments : ISqlProvider
    {
        private readonly ISqlProvider _inner = PostgresProvider.Instance;

        public string Id => "without-comments";

        public CapabilitySet Capabilities => _inner.Capabilities.With(Capability.ObjectComment, Support.None);

        public ISerializer CreateSerializer() => _inner.CreateSerializer();

        public Node Lower(Node tree) => _inner.Lower(tree);

        public Task StampActorAsync(System.Data.Common.DbConnection connection, DbActorValue actor, CancellationToken ct) =>
            _inner.StampActorAsync(connection, actor, ct);
    }

    [Fact(DisplayName = "a pending run of two migrations whose second comments is refused after the history is read and before the first unit begins: nothing of either migration runs and no version is recorded")]
    public async Task A_run_is_refused_before_any_migration_statement()
    {
        var log = new UnitLog();
        await using var source = new Migrations.UnitSource(log);
        var first = MigrationContribution.Of(
            "0100_first", Reversibility.Irreversible,
            [new RawSql(null, "CREATE TABLE unit_first (id integer)")]);
        var second = MigrationContribution.Of(
            "0200_second", Reversibility.Irreversible, [Table]);

        var refusal = await Assert.ThrowsAsync<CapabilityNotSupportedException>(
            () => MigrationRunner.RunAsync(source, new WithoutComments(), [first, second]));

        Assert.Equal(Capability.ObjectComment, refusal.Capability);
        Assert.Equal("without-comments", refusal.Provider);
        Assert.Contains(log.Commands, c => c.Text.Contains("schema_migrations", StringComparison.Ordinal));
        Assert.DoesNotContain(log.Commands, c => c.Text.Contains("unit_first", StringComparison.Ordinal));
        Assert.DoesNotContain(log.Commands, c => c.Text.StartsWith("INSERT INTO \"schema_migrations\"", StringComparison.Ordinal));
        Assert.Single(log.Lines, l => l == "BEGIN");
    }

    // A provider that claims every capability and lowers nothing: the node reaches the serializer unlowered.
    private sealed class ClaimsEverything : ISqlProvider
    {
        public string Id => "claims-everything";

        public CapabilitySet Capabilities => TestCapabilities.All(Support.Native);

        public ISerializer CreateSerializer() => new PostgresSerializer();
    }

    [Fact(DisplayName = "a provider that holds the capability but has not lowered the node meets the serializer's refusal, which says the node must be lowered")]
    public void An_unlowered_node_is_refused_by_the_serializer()
    {
        var refusal = Assert.Throws<NotSupportedException>(() => DdlCompiler.Compile(Table, new ClaimsEverything()));

        Assert.Contains("SetComment", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("lowered", refusal.Message, StringComparison.Ordinal);
    }
}
