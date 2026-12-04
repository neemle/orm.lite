using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// How a migration's options are declared and read: the ends of the range the engines hold, the version a refusal names
// when the runner reads a migration that declared a bad value on its builder, and the statement timeout a planner's own
// commands carry. Doubles only; an engine is the Integration tier's.
public sealed class MigrationDeclarationTests
{
    private static readonly Node[] Statement = [new RawSql(null, "SELECT 1")];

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
