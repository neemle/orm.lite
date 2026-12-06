using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-386 (ADR D-L1), a RenameTable as a member of a Script on SQLite. The property: a Script is planned in full
// before any member runs, so the history check of a rename that is a member cannot see what an earlier member
// installs; the rename is therefore its own operation, and as a member of a Script (any siblings, nested included) it
// is refused with NotSupportedException naming the history and the remedy, by validation (before any unit of any
// pending version) and, for a caller that plans without validating, by the unit; PostgreSQL decides at run time and
// is not affected.
public sealed class SqliteScriptRenameRefusalTests
{
    private static readonly Node Rename = new RenameTable("t", "u");

    private static Script Of(params Node[] members) => new(NodeList.Of(members));

    private static Node Install() => RowHistoryDdl.Install([new RowHistoryTable("t", "id", "deleted_at", "", [])]);

    private static Node Create() =>
        new CreateTable("v", NodeList.Of([new ColumnDef("id", new TypeRef(ColumnType.Text))]));

    public static TheoryData<string, Node> Refused() => new()
    {
        { "alone", Of(Rename) },
        { "after a history install", Of(Install(), Rename) },
        { "before a history install", Of(Rename, Install()) },
        { "beside a raw statement", Of(new RawSql("sqlite", "SELECT 1"), Rename) },
        { "beside a soft-delete change", Of(new SoftDeleteColumn("t", "0100_soft", false), Rename) },
        { "beside a create", Of(Create(), Rename) },
        { "nested one level", Of(Of(Rename)) },
        { "nested among siblings", Of(new DropTable("x"), Of(new DropTable("y"), Of(Install(), Rename))) },
    };

    private static void AssertRefusal(NotSupportedException refusal)
    {
        Assert.Contains("history", refusal.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("'t' to 'u'", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("operation of its own", refusal.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "validation refuses a Script that holds a RenameTable, whatever its siblings and its depth")]
    [MemberData(nameof(Refused))]
    public void Validate_refuses(string where, Node script)
    {
        Assert.NotEmpty(where);

        AssertRefusal(Assert.Throws<NotSupportedException>(() => SqliteProvider.Instance.Planner!.Validate([script])));
    }

    [Fact(DisplayName = "validation refuses the Script among other valid operations of the same version")]
    public void Validate_refuses_among_valid_operations()
    {
        var operations = new Node[] { new DropTable("x"), Of(Install(), Rename), new DropTable("y") };

        AssertRefusal(Assert.Throws<NotSupportedException>(
            () => SqliteProvider.Instance.Planner!.Validate(operations)));
    }

    [Theory(DisplayName = "the unit refuses the same Scripts when it plans them without validation, before it reads "
        + "the catalogue")]
    [MemberData(nameof(Refused))]
    public async Task The_unit_refuses(string where, Node script)
    {
        Assert.NotEmpty(where);
        var catalog = new RoutedCatalog(_ => null);
        await using var connection = catalog.Connection();
        await using var unit = await SqliteProvider.Instance.Planner!
            .BeginUnitAsync(connection, [script], CancellationToken.None);

        var refusal = await Assert.ThrowsAsync<NotSupportedException>(() =>
            unit.PlanAsync(script, new RoutedCatalog.Transaction(connection), CancellationToken.None));

        AssertRefusal(refusal);
        Assert.Empty(catalog.Executed);
    }

    [Fact(DisplayName = "a RenameTable that is an operation of its own, and a Script without one, still pass "
        + "validation and plan")]
    public async Task Other_shapes_still_plan()
    {
        var planner = SqliteProvider.Instance.Planner!;
        var scripts = new Node[] { Of(new DropTable("x")), Of(Of(new DropTable("x")), new DropTable("y")), Of() };
        var catalog = new RoutedCatalog(_ => null);
        await using var connection = catalog.Connection();
        await using var unit = await planner.BeginUnitAsync(connection, [Rename], CancellationToken.None);

        planner.Validate([Rename, .. scripts]);

        var planned = new List<int>();
        foreach (var script in scripts)
        {
            var plan = await unit.PlanAsync(script, new RoutedCatalog.Transaction(connection), CancellationToken.None);
            planned.Add(plan.Count);
        }
        Assert.Equal([1, 2, 0], planned);
    }

    [Fact(DisplayName = "PostgreSQL validates a Script that holds a RenameTable: the refusal is SQLite's, where the "
        + "plan precedes the run")]
    public void Postgres_is_not_affected()
    {
        var scripts = new Node[] { Of(Rename), Of(Create(), Rename) };

        PostgresProvider.Instance.Planner!.Validate(scripts);
    }
}
