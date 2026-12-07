using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.StoredObjects;

// ORML-434 (F10 verifier delta 2). The runner holds the operations to the owned names of the provider it was handed
// when that provider hands out a planner of its own, and it decides that from the planner it resolved ONCE for the
// call, not from a second read of the getter. A provider whose Planner getter answers differently on its second read
// (a planner and then null, or null and then a planner) must be refused the names of the id it reports through
// ApplyAsync, RevertAsync and a run, and the getter must be read exactly once per call. The second half pins the one
// property a migration that changes a library table must keep: a typed drop of a history trigger later in the same
// migration is still refused.
public sealed class OwnedNameHoldFollowsPlannerTests
{
    private const string Postgres = "postgres";

    private const string Sqlite = "sqlite";

    // Reports sqlite, forwards the PostgreSQL provider's facts and serializer, and answers the Planner getter with the
    // PostgreSQL planner on the read the flag names and with null on every other read. Counts the reads.
    private sealed class Flicker(bool plannerFirst) : ISqlProvider
    {
        public int Reads { get; private set; }

        public string Id => Sqlite;

        public CapabilitySet Capabilities => PostgresProvider.Instance.Capabilities;

        public IMigrationPlanner? Planner => ++Reads == 1 == plannerFirst ? PostgresProvider.Instance.Planner : null;

        public ISerializer CreateSerializer() => PostgresProvider.Instance.CreateSerializer();

        public Node Lower(Node tree) => PostgresProvider.Instance.Lower(tree);

        public Task StampActorAsync(DbConnection connection, DbActorValue actor, CancellationToken ct) =>
            Task.CompletedTask;
    }

    private static Task Call(string method, DriverSource source, ISqlProvider provider, Node drop) => method switch
    {
        "apply" => MigrationRunner.ApplyAsync(source, provider, [drop]),
        "revert" => MigrationRunner.RevertAsync(source, provider, MigrationContribution.Of(
            "0001_revert", Reversibility.Reversible,
            [new CreateTable("scratch", [new ColumnDef("id", new TypeRef(ColumnType.Uuid), false, true)])],
            down: b => b.Add(drop))),
        "run" => MigrationRunner.RunAsync(
            source, provider, [MigrationContribution.Of("0001_run", Reversibility.Irreversible, [drop])]),
        _ => throw new ArgumentOutOfRangeException(nameof(method)),
    };

    [Theory(DisplayName = "the hold follows the planner the call resolved once: a Planner getter that answers a "
        + "planner and then null, or null and then a planner, is refused the names of its id and is read once")]
    [InlineData("apply", true)]
    [InlineData("apply", false)]
    [InlineData("revert", true)]
    [InlineData("revert", false)]
    [InlineData("run", true)]
    [InlineData("run", false)]
    public async Task The_hold_follows_the_planner_the_call_resolved(string method, bool plannerFirst)
    {
        var log = new DriverLog();
        var provider = new Flicker(plannerFirst);
        var drop = new DropTrigger("orders", "orm_history_orders_u");

        var refusal = await Assert.ThrowsAsync<LibraryOwnedObjectException>(
            () => Call(method, new DriverSource("Host=fake", log), provider, drop));

        Assert.Equal((Sqlite, "trigger", "orm_history_orders_u"), (refusal.Provider, refusal.Kind, refusal.Name));
        Assert.Equal(1, provider.Reads);
        Assert.DoesNotContain(log.Commands, command => command.Contains("DROP", StringComparison.OrdinalIgnoreCase));
    }

    // One migration: an operation on a library table the rule permits, then a typed drop of a history trigger.
    private static readonly (string Dialect, Node Change, string Trigger)[] Rows =
    [
        (Postgres, new DropTable("row_history"), "row_history_u"),
        (Postgres, new RenameTable("schema_migrations", "sm_old"), "row_history_d"),
        (Postgres, new AlterColumn("schema_migrations", "applied_at", Nullable: true), "row_history_u"),
        (Sqlite, new DropTable("row_history"), "orm_history_orders_u"),
        (Sqlite, new RenameTable("orm_object_markers", "markers_old"), "orm_history_orders_d"),
        (Sqlite, new AlterColumn("schema_migrations", "applied_at", Nullable: true), "ORM_HISTORY_ORDERS_U"),
    ];

    public static TheoryData<string, Node, string, bool> LibraryTableThenTrigger()
    {
        var data = new TheoryData<string, Node, string, bool>();
        // A run on SQLite needs a real SQLite connection (the double is not one): ApplyAsync carries those rows.
        foreach (var row in Rows) data.Add(row.Dialect, row.Change, row.Trigger, false);
        foreach (var row in Rows.Where(row => row.Dialect == Postgres))
            data.Add(row.Dialect, row.Change, row.Trigger, true);
        return data;
    }

    [Theory(DisplayName = "a typed drop of a history trigger after a permitted change of a library table in the same "
        + "migration is still refused, through ApplyAsync and through a run")]
    [MemberData(nameof(LibraryTableThenTrigger))]
    public async Task A_history_trigger_stays_refused_after_a_library_table_change(
        string dialect, Node change, string name, bool run)
    {
        var log = new DriverLog();
        var drop = new DropTrigger("orders", name);
        var provider = dialect == Sqlite ? (ISqlProvider)SqliteProvider.Instance : PostgresProvider.Instance;
        var source = new DriverSource(dialect == Sqlite ? "Data Source=fake" : "Host=fake", log);

        var refusal = await Assert.ThrowsAsync<LibraryOwnedObjectException>(() => run
            ? MigrationRunner.RunAsync(
                source, provider, [MigrationContribution.Of("0001_two", Reversibility.Irreversible, [change, drop])])
            : MigrationRunner.ApplyAsync(source, provider, [change, drop]));

        Assert.Equal((dialect, "trigger", name), (refusal.Provider, refusal.Kind, refusal.Name));
        Assert.DoesNotContain(
            log.Commands, command => command.Contains("DROP", StringComparison.OrdinalIgnoreCase)
                || command.Contains("RENAME", StringComparison.OrdinalIgnoreCase)
                || command.Contains("ALTER", StringComparison.OrdinalIgnoreCase));
    }
}
