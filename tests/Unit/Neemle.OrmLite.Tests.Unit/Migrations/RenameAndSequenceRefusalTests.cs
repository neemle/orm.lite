using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

public sealed class RenameAndSequenceRefusalTests
{
    private sealed class CountingSource(UnitLog log) : DbDataSource
    {
        public int Opened { get; private set; }

        public override string ConnectionString => "unit://refusal";

        protected override DbConnection CreateDbConnection()
        {
            Opened++;
            return new UnitConnection(log);
        }
    }

    private sealed class DriverlessSqlite : ISqlProvider
    {
        private readonly ISqlProvider _inner = SqliteProvider.Instance;

        public string Id => _inner.Id;

        public CapabilitySet Capabilities => CapabilitySet.Declare(Enum.GetValues<Capability>()
            .Select(c => (c, c == Capability.Sequence ? Support.None : _inner.Capabilities.Of(c))).ToArray());

        public IMigrationPlanner? Planner => _inner.Planner;

        public ISerializer CreateSerializer() => _inner.CreateSerializer();

        public Node Lower(Node tree) => _inner.Lower(tree);
    }

    private static Node Table(string name) =>
        new CreateTable(name, [new ColumnDef("id", new TypeRef(ColumnType.Uuid), false, true)]);

    public static TheoryData<string> Sequences() => new() { nameof(CreateSequence), nameof(DropSequence) };

    private static Node Sequence(string kind) => kind == nameof(CreateSequence) ? new CreateSequence("s") : new DropSequence("s");

    [Theory(DisplayName = "ApplyAsync for a provider without sequences refuses a list holding a sequence node by name, with no connection opened and no command run")]
    [MemberData(nameof(Sequences))]
    public async Task Apply_refuses_before_any_connection(string kind)
    {
        var log = new UnitLog();
        var source = new CountingSource(log);

        var refusal = await Assert.ThrowsAsync<CapabilityNotSupportedException>(() =>
            MigrationRunner.ApplyAsync(source, new DriverlessSqlite(), [Table("t"), Sequence(kind)]));

        Assert.Equal(kind, refusal.Node);
        Assert.Equal(Capability.Sequence, refusal.Capability);
        Assert.Equal("sqlite", refusal.Provider);
        Assert.Equal(0, source.Opened);
        Assert.Empty(log.Lines);
    }

    [Theory(DisplayName = "RunAsync for a provider without sequences refuses a version holding a sequence node by name, and no statement of the version runs")]
    [MemberData(nameof(Sequences))]
    public async Task Run_refuses_before_any_unit(string kind)
    {
        var log = new UnitLog();
        var source = new CountingSource(log);
        var version = MigrationContribution.Of("0100_seq", Reversibility.Irreversible, [Table("made"), Sequence(kind)]);

        var refusal = await Assert.ThrowsAsync<CapabilityNotSupportedException>(() =>
            MigrationRunner.RunAsync(source, new DriverlessSqlite(), [version]));

        Assert.Equal(kind, refusal.Node);
        Assert.Equal(Capability.Sequence, refusal.Capability);
        Assert.DoesNotContain(log.Commands, c => c.Text.Contains("\"made\"", StringComparison.Ordinal));
        Assert.DoesNotContain(log.Commands, c => c.Text.StartsWith("INSERT INTO \"schema_migrations\"", StringComparison.Ordinal));
        Assert.DoesNotContain(log.Commands, c => c.Text.Contains("SEQUENCE", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "with two pending versions the second holding a sequence, the first applies nothing")]
    public async Task An_earlier_version_applies_nothing()
    {
        var log = new UnitLog();
        var first = MigrationContribution.Of("0100_first", Reversibility.Irreversible, [Table("first_table")]);
        var second = MigrationContribution.Of("0200_second", Reversibility.Irreversible, [new CreateSequence("s")]);

        await Assert.ThrowsAsync<CapabilityNotSupportedException>(() =>
            MigrationRunner.RunAsync(new CountingSource(log), new DriverlessSqlite(), [first, second]));

        Assert.DoesNotContain(log.Commands, c => c.Text.Contains("first_table", StringComparison.Ordinal));
        Assert.DoesNotContain(log.Commands, c => c.Text.StartsWith("INSERT INTO \"schema_migrations\"", StringComparison.Ordinal));
    }

    [Theory(DisplayName = "a direct compile of a sequence node for a provider without sequences is refused by name")]
    [MemberData(nameof(Sequences))]
    public void A_direct_compile_is_refused(string kind)
    {
        var refusal = Assert.Throws<CapabilityNotSupportedException>(() =>
            StatementCompiler.Compile(Sequence(kind), new DriverlessSqlite(), StatementKind.Ddl));

        Assert.Equal(kind, refusal.Node);
        Assert.Equal(Capability.Sequence, refusal.Capability);
    }

    [Theory(DisplayName = "the DDL compiler refuses a sequence node for a provider without sequences too, before it lowers anything")]
    [MemberData(nameof(Sequences))]
    public void The_ddl_compiler_refuses(string kind) =>
        Assert.Throws<CapabilityNotSupportedException>(() => DdlCompiler.Compile(Sequence(kind), new DriverlessSqlite()));

    [Fact(DisplayName = "PostgreSQL accepts the list with a sequence")]
    public void Postgres_accepts_the_list()
    {
        var statements = DdlCompiler.Render([Table("t"), new CreateSequence("s"), new DropSequence("s")], PostgresProvider.Instance);

        Assert.Equal(3, statements.Count);
        PostgresProvider.Instance.Planner!.Validate([Table("t"), new CreateSequence("s"), new DropSequence("s")]);
    }

    [Fact(DisplayName = "SQLite plans a rename as a statement: its disposition is Statement, and the two sequence nodes are Planned")]
    public void The_dispositions_are_recorded()
    {
        Assert.Equal(Disposition.Statement, SqliteDispositions.Of(new RenameTable("a", "b")));
        Assert.Equal(Disposition.Planned, SqliteDispositions.Of(new CreateSequence("s")));
        Assert.Equal(Disposition.Planned, SqliteDispositions.Of(new DropSequence("s")));
    }
}
