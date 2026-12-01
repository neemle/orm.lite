using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// How a migration's options are declared and read: the ends of the range the engines hold, the version a refusal names
// when the runner reads a migration that declared a bad value on its builder, and the statement timeout a planner's own
// commands carry. Doubles only; an engine is the Integration tier's.
public sealed class MigrationDeclarationTests
{
    private static readonly Node[] Statement = [new RawSql(null, "SELECT 1")];

    [Fact(DisplayName = "the builder, Validated and Of accept exactly the longest timeout the engines hold and refuse one tick more")]
    public void The_longest_timeout_is_the_edge()
    {
        var over = MigrationOptions.Longest + TimeSpan.FromTicks(1);
        var builder = new MigrationBuilder(PostgresProvider.Instance)
            .LockTimeout(MigrationOptions.Longest)
            .StatementTimeout(MigrationOptions.Longest);

        Assert.Equal(new MigrationOptions(MigrationOptions.Longest, MigrationOptions.Longest), builder.Options);
        Assert.Same(builder.Options, builder.Options.Validated("0100_a"));
        Assert.NotNull(MigrationContribution.Of("0100_a", Reversibility.Irreversible, Statement, builder.Options).Plan);
        Assert.Throws<ArgumentOutOfRangeException>(() => builder.LockTimeout(over));
        Assert.Throws<ArgumentOutOfRangeException>(() => builder.StatementTimeout(over));
        Assert.Throws<ArgumentOutOfRangeException>(() => new MigrationOptions(over).Validated("0100_a"));
        Assert.Throws<ArgumentOutOfRangeException>(() => MigrationContribution.Of(
            "0100_a", Reversibility.Irreversible, Statement, new MigrationOptions(StatementTimeout: over)));
        Assert.Equal(MigrationOptions.Longest, builder.Options.LockTimeout);
    }

    [Fact(DisplayName = "an explicit contribution refuses options that are null")]
    public void Null_options_are_refused() =>
        Assert.Throws<ArgumentNullException>(() => MigrationContribution.Of(
            "0100_a", Reversibility.Irreversible, Statement, (MigrationOptions)null!));

    private sealed class ZeroLock : Migration
    {
        public override void Up(MigrationBuilder builder) => builder.LockTimeout(TimeSpan.Zero);
    }

    private sealed class NegativeStatement : Migration
    {
        public override void Up(MigrationBuilder builder) => builder.StatementTimeout(TimeSpan.FromSeconds(-1));
    }

    private static Task RunAsync(MigrationContribution contribution, UnitLog log) =>
        MigrationRunner.RunAsync(new UnitSource(log), PostgresProvider.Instance, [contribution]);

    [Fact(DisplayName = "a zero lock timeout declared in Up is refused naming the migration, the option and the value, before anything runs")]
    public async Task A_zero_lock_timeout_names_the_migration()
    {
        var log = new UnitLog();

        var refusal = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => RunAsync(
            MigrationContribution.For<ZeroLock>("0100_zero", Reversibility.Irreversible, overridesDown: false), log));

        Assert.Equal("LockTimeout", refusal.ParamName);
        Assert.Contains("migration 0100_zero: LockTimeout", refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("BEGIN", log.Lines);
    }

    [Fact(DisplayName = "a negative statement timeout declared in Up is refused naming the migration, the option and the value")]
    public async Task A_negative_statement_timeout_names_the_migration()
    {
        var refusal = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => RunAsync(
            MigrationContribution.For<NegativeStatement>("0100_negative", Reversibility.Irreversible, overridesDown: false), new UnitLog()));

        Assert.Equal("StatementTimeout", refusal.ParamName);
        Assert.Contains("migration 0100_negative: StatementTimeout", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a zero limit declared in a written Down is refused naming the migration when it is reverted")]
    public async Task A_zero_limit_in_a_written_down_names_the_migration()
    {
        var contribution = MigrationContribution.Of(
            "0100_made", Reversibility.Reversible, Statement, down: b => b.LockTimeout(TimeSpan.Zero));

        var refusal = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            MigrationRunner.RevertAsync(new UnitSource(new UnitLog()), PostgresProvider.Instance, contribution));

        Assert.Equal("LockTimeout", refusal.ParamName);
        Assert.Contains("migration 0100_made: LockTimeout", refusal.Message, StringComparison.Ordinal);
    }

    public static TheoryData<ArgumentOutOfRangeException> NotOptionRefusals => new()
    {
        new ArgumentOutOfRangeException("other", TimeSpan.Zero, "raised by the migration itself"),
        new ArgumentOutOfRangeException("LockTimeout", 0, "raised by the migration itself"),
    };

    [Theory(DisplayName = "a range error the migration raises for something else reaches the caller as it was raised")]
    [MemberData(nameof(NotOptionRefusals))]
    public async Task Other_range_errors_pass_through(ArgumentOutOfRangeException raised)
    {
        var contribution = MigrationContribution.Of("0100_a", Reversibility.Irreversible, Statement) with
        {
            Plan = _ => throw raised,
        };

        var caught = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => RunAsync(contribution, new UnitLog()));

        Assert.Same(raised, caught);
    }

    [Fact(DisplayName = "a contribution with neither a Down nor operations still says it has no Down when it is reverted")]
    public async Task A_bare_contribution_has_no_down()
    {
        var bare = new MigrationContribution("0100_bare", Reversibility.Reversible, _ => ["SELECT 1"], null);

        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            MigrationRunner.RevertAsync(new UnitSource(new UnitLog()), PostgresProvider.Instance, bare));

        Assert.Contains("migration 0100_bare has no Down.", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a generated contribution still gives its operations to whoever reads Nodes, the options aside")]
    public void A_generated_contribution_gives_its_nodes()
    {
        var contribution = MigrationContribution.For<MigrationOptionsTests.Declared>(
            "0100_declares", Reversibility.Reversible, overridesDown: false);

        Assert.IsType<CreateTable>(Assert.Single(contribution.Nodes!(PostgresProvider.Instance)));
    }

    // A planner that reports the command timeout of a command made on the unit's connection and stops the run there, so
    // nothing past the planner needs an engine. The connection is a real SQLite one that is never opened: making a
    // command needs no engine, and the connection is where the unit's statement timeout is read from.
    private sealed class StopHere : Exception;

    private sealed class ProbePlanner(DbConnection expected) : IMigrationPlanner
    {
        public int? Seen { get; private set; }

        public Dictionary<string, int> ByText { get; } = [];

        public void Validate(IReadOnlyList<Node> operations)
        {
        }

        public ValueTask<IMigrationUnit> BeginUnitAsync(DbConnection connection, IReadOnlyList<Node> operations, CancellationToken ct)
        {
            Assert.Same(expected, connection);
            Seen = connection.CreateCommand().CommandTimeout;
            foreach (var text in Texts)
            {
                var command = connection.CreateCommand();
                command.CommandText = text;
                Assert.Equal(text, command.CommandText);
                ByText[text] = command.CommandTimeout;
            }
            throw new StopHere();
        }
    }

    private sealed class ProbeProvider(IMigrationPlanner planner) : ISqlProvider
    {
        private readonly ISqlProvider _inner = SqliteProvider.Instance;

        public string Id => _inner.Id;

        public CapabilitySet Capabilities => _inner.Capabilities;

        public IMigrationPlanner? Planner => planner;

        public ISerializer CreateSerializer() => _inner.CreateSerializer();

        public Node Lower(Node tree) => _inner.Lower(tree);

        public Task StampActorAsync(DbConnection connection, DbActorValue actor, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class OneConnection(DbConnection connection) : DbDataSource
    {
        public override string ConnectionString => "unit://one-connection";

        protected override DbConnection CreateDbConnection() => connection;

        protected override ValueTask<DbConnection> OpenDbConnectionAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(connection);
    }

    private static async Task<(int? Seen, int Before, int After, Dictionary<string, int> ByText)> RevertAsync(
        Action<MigrationBuilder> down)
    {
        var path = Path.Combine(Path.GetTempPath(), "ormlite-unit-never-opened-" + Guid.NewGuid().ToString("N") + ".db");
        var source = SqliteProviderFactory.Instance.CreateDataSource(
            new OrmLiteOptions { Provider = "sqlite", Path = path }, DbLaneKind.Request);
        var connection = source.CreateConnection();
        var before = connection.CreateCommand().CommandTimeout;
        var planner = new ProbePlanner(connection);
        var contribution = MigrationContribution.Of("0100_a", Reversibility.Reversible, Statement, down: down);

        await Assert.ThrowsAsync<StopHere>(() =>
            MigrationRunner.RevertAsync(new OneConnection(connection), new ProbeProvider(planner), contribution));

        return (planner.Seen, before, connection.CreateCommand().CommandTimeout, planner.ByText);
    }

    [Fact(DisplayName = "the commands a planner makes on the unit's connection carry the unit's statement timeout, and the connection has none again after the unit")]
    public async Task A_planners_commands_carry_the_statement_timeout()
    {
        var (seen, before, after, _) = await RevertAsync(
            down => down.StatementTimeout(TimeSpan.FromMilliseconds(6500)).Add(new RawSql(null, "SELECT 1")));

        Assert.Equal(7, seen);
        Assert.NotEqual(7, before);
        Assert.Equal(before, after);
    }

    [Fact(DisplayName = "a unit that declares no statement timeout leaves the commands a planner makes at the connection's own wait")]
    public async Task Without_a_statement_timeout_the_connections_wait_stands()
    {
        var (seen, before, _, _) = await RevertAsync(
            down => down.LockTimeout(TimeSpan.FromSeconds(3)).Add(new RawSql(null, "SELECT 1")));

        Assert.Equal(before, seen);
    }

    // What a command's text says it is: the statements that take or give up the write lock, which the driver makes
    // itself (BEGIN IMMEDIATE, COMMIT, ROLLBACK), and everything else.
    private static readonly string[] Texts =
    [
        "BEGIN IMMEDIATE;", "begin deferred", "COMMIT", "  commit;", "END TRANSACTION", "ROLLBACK",
        "SELECT 1", "PRAGMA foreign_keys = OFF", "BEGINNING", "",
    ];

    public static TheoryData<string, bool> TextsAndWhetherTheyTakeTheLockWait => new()
    {
        { "BEGIN IMMEDIATE;", true },
        { "begin deferred", true },
        { "COMMIT", true },
        { "  commit;", true },
        { "END TRANSACTION", true },
        { "ROLLBACK", true },
        { "SELECT 1", false },
        { "PRAGMA foreign_keys = OFF", false },
        { "BEGINNING", false },
        { "", false },
    };

    [Theory(DisplayName = "the statement timeout never governs the commands that take or give up the write lock, which wait as long as the connection's wait")]
    [MemberData(nameof(TextsAndWhetherTheyTakeTheLockWait))]
    public async Task The_statement_timeout_does_not_govern_the_lock_commands(string text, bool takesTheLockWait)
    {
        var (_, before, _, byText) = await RevertAsync(
            down => down.StatementTimeout(TimeSpan.FromMilliseconds(6500)).Add(new RawSql(null, "SELECT 1")));

        Assert.Equal(takesTheLockWait ? before : 7, byText[text]);
    }
}
