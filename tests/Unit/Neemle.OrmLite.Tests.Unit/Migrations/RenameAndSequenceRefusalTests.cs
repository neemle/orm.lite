using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-287 (AC2), the refusal of a sequence on SQLite: by name, from the validate pass, before any statement of any
// unit. The data source is a double that counts the connections opened and records every command.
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

    // The real SQLite capabilities, serializer and planner over a connection that is no driver connection: only the
    // stamp of the actor, which needs the driver's own connection type, is left out.
    private sealed class DriverlessSqlite : ISqlProvider
    {
        private readonly ISqlProvider _inner = SqliteProvider.Instance;

        public string Id => _inner.Id;

        public CapabilitySet Capabilities => _inner.Capabilities;

        public IMigrationPlanner? Planner => _inner.Planner;

        public ISerializer CreateSerializer() => _inner.CreateSerializer();

        public Node Lower(Node tree) => _inner.Lower(tree);

        public Task StampActorAsync(DbConnection connection, DbActorValue actor, CancellationToken ct) => Task.CompletedTask;
    }

    private static Node Table(string name) =>
        new CreateTable(name, [new ColumnDef("id", new TypeRef(ColumnType.Uuid), false, true)]);

    public static TheoryData<string> Sequences() => new() { nameof(CreateSequence), nameof(DropSequence) };

    private static Node Sequence(string kind) => kind == nameof(CreateSequence) ? new CreateSequence("s") : new DropSequence("s");

    [Theory(DisplayName = "ApplyAsync on SQLite refuses a list holding a sequence node by name, with no connection opened and no command run")]
    [MemberData(nameof(Sequences))]
    public async Task Apply_refuses_before_any_connection(string kind)
    {
        var log = new UnitLog();
        var source = new CountingSource(log);

        var refusal = await Assert.ThrowsAsync<CapabilityNotSupportedException>(() =>
            MigrationRunner.ApplyAsync(source, SqliteProvider.Instance, [Table("t"), Sequence(kind)]));

        Assert.Equal(kind, refusal.Node);
        Assert.Equal(Capability.Sequence, refusal.Capability);
        Assert.Equal("sqlite", refusal.Provider);
        Assert.Equal(0, source.Opened);
        Assert.Empty(log.Lines);
    }

    [Theory(DisplayName = "RunAsync on SQLite refuses a version holding a sequence node by name, and no statement of the version runs")]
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

    [Theory(DisplayName = "a direct compile of a sequence node for SQLite is refused by name")]
    [MemberData(nameof(Sequences))]
    public void A_direct_compile_is_refused(string kind)
    {
        var refusal = Assert.Throws<CapabilityNotSupportedException>(() =>
            StatementCompiler.Compile(Sequence(kind), SqliteProvider.Instance, StatementKind.Ddl));

        Assert.Equal(kind, refusal.Node);
        Assert.Equal(Capability.Sequence, refusal.Capability);
    }

    [Theory(DisplayName = "the DDL compiler refuses a sequence node for SQLite too, before it lowers anything")]
    [MemberData(nameof(Sequences))]
    public void The_ddl_compiler_refuses(string kind) =>
        Assert.Throws<CapabilityNotSupportedException>(() => DdlCompiler.Compile(Sequence(kind), SqliteProvider.Instance));

    [Fact(DisplayName = "PostgreSQL accepts the same list that SQLite refuses")]
    public void Postgres_accepts_the_list()
    {
        var statements = DdlCompiler.Render([Table("t"), new CreateSequence("s"), new DropSequence("s")], PostgresProvider.Instance);

        Assert.Equal(3, statements.Count);
        PostgresProvider.Instance.Planner!.Validate([Table("t"), new CreateSequence("s"), new DropSequence("s")]);
    }

    [Fact(DisplayName = "SQLite plans a rename as a statement: its disposition is Statement, and the two sequence nodes are Refused")]
    public void The_dispositions_are_recorded()
    {
        Assert.Equal(Disposition.Statement, SqliteDispositions.Of(new RenameTable("a", "b")));
        Assert.Equal(Disposition.Refused, SqliteDispositions.Of(new CreateSequence("s")));
        Assert.Equal(Disposition.Refused, SqliteDispositions.Of(new DropSequence("s")));
    }
}
