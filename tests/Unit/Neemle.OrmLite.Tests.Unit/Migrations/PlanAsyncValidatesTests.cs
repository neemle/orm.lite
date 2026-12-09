using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// Port contract of IMigrationUnit.PlanAsync: it is a public member, so a caller can reach it without the runner, and
// it validates the operation before it reads the catalogue (the SQLite unit refuses exactly what its planner's Validate
// refuses; the PostgreSQL unit validates with DdlCompiler.Validate and leaves what only the writer refuses to the
// writer). The migration runner validates first, so through the runner or a MigrationBuilder this is not reachable;
// here the unit is called directly, with a scripted catalogue that records every read. A refusal that came only after
// a read, or not at all, fails these tests.
public sealed class PlanAsyncValidatesTests
{
    private const string Member = "AddConstraint.table";

    private static IMigrationPlanner SqlitePlanner => SqliteProvider.Instance.Planner!;

    private static IMigrationPlanner PostgresPlanner => PostgresProvider.Instance.Planner!;

    private static readonly Dictionary<string, Func<TableConstraintDef>> Definitions = new()
    {
        ["unique"] = () => new UniqueDef("uq", [new ColumnRef("c")]),
        ["check"] = () => new CheckDef("ck", new BoolLit(true)),
    };

    private static AddColumn LiteralColumn() =>
        new("t", new ColumnDef("c", new TypeRef(ColumnType.Text), true, false, new StringLit("a\0b")));

    // What a PostgreSQL unit says about a node with a NUL, by the member the ArgumentException names. The two sequence
    // nodes return early (the unit decides them itself); a guarded AddForeignKey is refused by the name check of the
    // catalogue read, not by Validate (the planner's Validate says 'identifier' for it, as it renders the node too).
    private static readonly Dictionary<string, (Func<Node> Node, string Member)> PostgresPlanned = new()
    {
        ["a guarded CreateSequence, which the unit decides itself"] =
            (() => new CreateSequence("a\0b") { IfNotExists = true }, "CreateSequence.sequence"),
        ["a plain CreateSequence"] =
            (() => new CreateSequence("a\0b") { IfNotExists = false }, "CreateSequence.sequence"),
        ["a DropSequence of what the migration created, which the unit decides itself"] =
            (() => new DropSequence("a\0b") { OnlyIfCreated = true }, "DropSequence.sequence"),
        ["a NUL in the text literal, the default of an added column"] = (LiteralColumn, "StringLit.Value"),
        ["a NUL in a text literal inside a script statement"] =
            (() => new Script([LiteralColumn()]), "StringLit.Value"),
        ["a guarded AddForeignKey on a table with a NUL, refused by the name check of the catalogue read"] =
            (ForeignKey, "table"),
    };

    private static AddForeignKey ForeignKey() =>
        new("fk", "a\0b", [new ColumnRef("c")], "p", [new ColumnRef("id")]) { IfNotExists = true };

    // The nodes the SQLite planner's Validate refuses: its own checks and those of DdlCompiler.Validate. A direct
    // PlanAsync on SQLite must refuse each with the planner's own exception.
    private static readonly Dictionary<string, Func<Node>> Planned = new()
    {
        ["a bare default that is not a number"] = () => new AlterColumn("t", "c", Default: new BareLit("NaN")),
        ["a bare default of infinity"] = () => new AlterColumn("t", "c", Default: new BareLit("1e400")),
        ["a bare default with a NUL tail"] = () => new AlterColumn("t", "c", Default: new BareLit("1\0")),
        ["a NUL in the table of an added constraint"] = () => new AddConstraint("a\0b", Definitions["unique"]()),
        ["a lone low surrogate in the table"] = () => new AddConstraint("a\uDC00b", Definitions["check"]()),
        ["a lone high surrogate in the table"] = () => new AddConstraint("a\uD800b", Definitions["unique"]()),
        ["a NUL in the table of a script statement"] = () =>
            new Script([new AddConstraint("a\0b", Definitions["unique"]())]),
        ["a NUL in a text literal, the default of an added column"] = LiteralColumn,
        ["a NUL in a text literal inside a script statement"] = () => new Script([LiteralColumn()]),
        ["two key columns that SQLite reads as one"] = () =>
            new AddConstraint("t", new UniqueDef("uq", [new ColumnRef("a"), new ColumnRef("A")])),
        ["a history table, which SQLite does not plan"] = () =>
            new HistoryTableNode("t", "id", "deleted_at", "", [], "0123456789abcdef"),
    };

    // A lone surrogate does not survive as theory data either (xUnit's serializer drops the row), so a row names the
    // text and the test builds it.
    private static readonly Dictionary<string, string> Tables = new()
    {
        ["a NUL inside"] = "a\0b",
        ["only a NUL"] = "\0",
        ["a lone high surrogate"] = "a\uD800b",
        ["a lone low surrogate"] = "a\uDC00b",
    };

    public static TheoryData<string, string, bool> Refused
    {
        get
        {
            var data = new TheoryData<string, string, bool>();
            foreach (var kind in Definitions.Keys)
                foreach (var text in Tables.Keys)
                    foreach (var guarded in new[] { false, true })
                        data.Add(kind, text, guarded);
            return data;
        }
    }

    public static TheoryData<string> PlannedNames => [.. Planned.Keys];

    public static TheoryData<string> PostgresPlannedNames => [.. PostgresPlanned.Keys];

    private static AddConstraint Add(string kind, string table, bool guarded) =>
        new(table, Definitions[kind]()) { IfNotExists = guarded };

    private sealed class Probe
    {
        public int Reads { get; set; }
    }

    // Plans one operation on a unit begun for it; the probe says how many commands the unit sent to the catalogue after
    // it began (beginning a unit may send its own), whether the plan came back or threw.
    private static async Task<IReadOnlyList<Statement>> Direct(IMigrationPlanner planner, Node? operation, Probe probe)
    {
        var catalog = new RoutedCatalog(_ => null);
        await using var connection = catalog.Connection();
        await using var unit = await planner.BeginUnitAsync(
            connection, operation is null ? [] : [operation], CancellationToken.None);
        var before = catalog.Executed.Count;
        try
        {
            return await unit.PlanAsync(operation!, new RoutedCatalog.Transaction(connection), CancellationToken.None);
        }
        finally
        {
            probe.Reads = catalog.Executed.Count - before;
        }
    }

    [Theory(DisplayName = "SQLite: a direct PlanAsync refuses an AddConstraint on a table with a NUL or lone surrogate "
        + "by AddConstraint.table, before any catalogue read")]
    [MemberData(nameof(Refused))]
    public async Task Sqlite_refuses_a_defective_table(string kind, string text, bool guarded)
    {
        var node = Add(kind, Tables[text], guarded);
        var probe = new Probe();

        var refusal = await Assert.ThrowsAnyAsync<ArgumentException>(
            () => Direct(SqlitePlanner, node, probe));

        Assert.Equal(Member, refusal.ParamName);
        Assert.Equal(0, probe.Reads);
    }

    [Theory(DisplayName = "PostgreSQL: a direct PlanAsync refuses an AddConstraint on a table with a NUL or lone "
        + "surrogate by AddConstraint.table, before any catalogue read, guarded or not")]
    [MemberData(nameof(Refused))]
    public async Task Postgres_refuses_a_defective_table(string kind, string text, bool guarded)
    {
        var node = Add(kind, Tables[text], guarded);
        var probe = new Probe();

        var refusal = await Assert.ThrowsAnyAsync<ArgumentException>(
            () => Direct(PostgresPlanner, node, probe));

        Assert.Equal(Member, refusal.ParamName);
        Assert.Equal(0, probe.Reads);
    }

    [Theory(DisplayName = "SQLite: a direct PlanAsync refuses what the planner's Validate refuses, with the same "
        + "exception, before any catalogue read")]
    [MemberData(nameof(PlannedNames))]
    public async Task Sqlite_refuses_what_validate_refuses(string name)
    {
        var node = Planned[name]();
        var probe = new Probe();
        var expected = Assert.ThrowsAny<Exception>(() => SqlitePlanner.Validate([node]));

        var actual = await Assert.ThrowsAnyAsync<Exception>(
            () => Direct(SqlitePlanner, node, probe));

        Assert.Equal(expected.GetType(), actual.GetType());
        Assert.Equal(expected.Message, actual.Message);
        Assert.Equal(0, probe.Reads);
    }

    [Theory(DisplayName = "PostgreSQL: a direct PlanAsync refuses a node with a NUL, early-returning or not, by the "
        + "member that names it, before any catalogue read")]
    [MemberData(nameof(PostgresPlannedNames))]
    public async Task Postgres_refuses_by_the_member_before_any_read(string name)
    {
        var (build, member) = PostgresPlanned[name];
        var probe = new Probe();

        var refusal = await Assert.ThrowsAnyAsync<ArgumentException>(
            () => Direct(PostgresPlanner, build(), probe));

        Assert.Equal(member, refusal.ParamName);
        Assert.Equal(0, probe.Reads);
    }

    [Fact(DisplayName = "SQLite: a direct PlanAsync of an AlterColumn whose bare default is NaN is the refusal of the "
        + "AlterColumn rule, which names the column and the table")]
    public async Task Sqlite_refuses_a_bare_default_that_is_not_a_number()
    {
        var probe = new Probe();
        var node = new AlterColumn("t", "c", Default: new BareLit("NaN"));

        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Direct(SqlitePlanner, node, probe));

        Assert.Contains("not a plain finite number", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("'c'", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("'t'", refusal.Message, StringComparison.Ordinal);
        Assert.Equal(0, probe.Reads);
    }

    [Fact(DisplayName = "PostgreSQL: a direct PlanAsync of an AlterColumn that states its type and whose bare default "
        + "is NaN is refused before the live column is read")]
    public async Task Postgres_refuses_a_bare_default_before_the_guard_read()
    {
        var probe = new Probe();
        var node = new AlterColumn(
            "t", "c", new TypeRef(ColumnType.Int32), new TypeRef(ColumnType.Int64), new BareLit("NaN"));

        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Direct(PostgresPlanner, node, probe));

        Assert.Contains("not a plain finite number", refusal.Message, StringComparison.Ordinal);
        Assert.Equal(0, probe.Reads);
    }

    [Fact(DisplayName = "control: a well-formed guarded AddConstraint on PostgreSQL still reads the catalogue once and "
        + "plans the plain add")]
    public async Task Postgres_control_a_valid_guarded_add_is_read_and_planned()
    {
        var catalog = new RoutedCatalog(_ => null);
        await using var connection = catalog.Connection();
        var node = Add("unique", "t", true);
        await using var unit = await PostgresPlanner.BeginUnitAsync(
            connection, [node], CancellationToken.None);

        var plan = await unit.PlanAsync(node, new RoutedCatalog.Transaction(connection), CancellationToken.None);

        Assert.Single(catalog.Executed);
        Assert.StartsWith(
            "ALTER TABLE \"t\" ADD CONSTRAINT \"uq\" UNIQUE", Assert.Single(plan).Text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "control: a well-formed CreateTable on SQLite is planned as its one statement without a read")]
    public async Task Sqlite_control_a_valid_node_is_planned()
    {
        var node = new CreateTable("t", [new ColumnDef("id", new TypeRef(ColumnType.Int32), false, true)]);
        var probe = new Probe();

        var plan = await Direct(SqlitePlanner, node, probe);

        Assert.StartsWith("CREATE TABLE IF NOT EXISTS \"t\"", Assert.Single(plan).Text, StringComparison.Ordinal);
        Assert.Equal(0, probe.Reads);
    }

    [Fact(DisplayName = "a direct PlanAsync of no operation is an ArgumentNullException on both units")]
    public async Task A_null_operation_is_refused()
    {
        foreach (var planner in new[] { SqlitePlanner, PostgresPlanner })
            await Assert.ThrowsAsync<ArgumentNullException>(() => Direct(planner, null, new Probe()));
    }
}
