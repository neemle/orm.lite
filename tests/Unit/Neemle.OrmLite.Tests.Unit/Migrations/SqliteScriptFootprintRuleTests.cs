using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-386 (ADR a4b0ba86 v3, D-S): the one ordered rule over the members of a Script on SQLite. The property: a Script is
// refused when some earlier member writes a family of state that a later member's plan reads, whatever the depth, with a
// message that names both members, the family and the remedy; a Script whose later members read nothing an earlier one
// wrote applies, in either order; the same Script is not refused by PostgreSQL.
public sealed class SqliteScriptFootprintRuleTests
{
    private static Script Of(params Node[] members) => new(NodeList.Of(members));

    private static ColumnDef Column(string name) => new(name, new TypeRef(ColumnType.Text));

    private static Node Create() => new CreateTable("v", NodeList.Of([new ColumnDef("id", new TypeRef(ColumnType.Text))]));

    private static Node Install() => RowHistoryDdl.Install([new RowHistoryTable("t", "id", "deleted_at", "", [])]);

    private static readonly Node Foreign = new AddForeignKey(
        "fk", "t", [new ColumnRef("c")], "o", [new ColumnRef("id")], ReferentialAction.Cascade, ReferentialAction.NoAction);

    public static TheoryData<string, Node> Refused() => new()
    {
        { "two columns added to one table", Of(new AddColumn("t", Column("a")), new AddColumn("t", Column("b"))) },
        { "a history install then a foreign key", Of(Install(), Foreign) },
        { "an index then a foreign key", Of(new CreateIndex("i", "t", [new ColumnRef("c")]), Foreign) },
        { "a native column then a rebuilding one", Of(new AddColumn("t", Column("a")), new AddColumn("t", new ColumnDef("b", new TypeRef(ColumnType.Text), false))) },
        { "two foreign keys", Of(Foreign, Foreign) },
        { "an index then its live-only conversion", Of(
            new CreateIndex("t_total", "t", [new ColumnRef("c")], true),
            new ConvertToLiveOnlyIndex("t", [new ColumnRef("c")], "deleted_at", "t_total", "t_live", true, "v1", false)) },
        { "rows updated then a soft column removed", Of(
            new UpdateData("t", [new Assignment(new ColumnRef("c"), new IntLit(1))], new BoolLit(true)),
            new SoftDeleteColumn("t", "v1", true)) },
        { "a table created then an index reconciled", Of(
            Create(), new ReconcileIndex(new CreateIndex("i", "v", [new ColumnRef("id")]), [new ColumnRef("id")])) },
        { "nested one level", Of(Of(new AddColumn("t", Column("a"))), new AddColumn("t", Column("b"))) },
        { "split between two nested scripts", Of(Of(new AddColumn("t", Column("a"))), Of(new AddColumn("t", Column("b")))) },
        { "a soft column added then removed", Of(new SoftDeleteColumn("t", "v1", false), new SoftDeleteColumn("t", "v1", true)) },
    };

    public static TheoryData<string, Node> Applied() => new()
    {
        { "a table then an index", Of(Create(), new CreateIndex("i", "v", [new ColumnRef("id")])) },
        { "a table then rows", Of(Create(), new InsertData("v", [new ColumnRef("id")], [new DataRow([new StringLit("a")])])) },
        { "a column then rows", Of(new AddColumn("t", Column("a")), new UpdateData("t", [new Assignment(new ColumnRef("a"), new IntLit(1))], new BoolLit(true))) },
        { "an index dropped then created", Of(new DropIndex("i"), new CreateIndex("i", "t", [new ColumnRef("c")])) },
        { "a view dropped then replaced", Of(new DropView("v"), new CreateView("v", new Select([new IntLit(1)], new TableRef("t")), false)) },
        { "a raw statement beside a column", Of(new RawSql("sqlite", "SELECT 1"), new AddColumn("t", Column("a"))) },
        { "one member", Of(new AddColumn("t", Column("a"))) },
        { "no member", Of() },
    };

    [Theory(DisplayName = "validation refuses a Script whose earlier member writes what a later member reads, with both "
        + "members, the family and the remedy named")]
    [MemberData(nameof(Refused))]
    public void Validate_refuses(string where, Node script)
    {
        Assert.NotEmpty(where);

        var refusal = Assert.Throws<NotSupportedException>(() => SqliteProvider.Instance.Planner!.Validate([script]));

        Assert.Contains("history", refusal.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("operation of its own", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("nothing was executed", refusal.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "validation accepts a Script whose later members read nothing an earlier one wrote")]
    [MemberData(nameof(Applied))]
    public void Validate_accepts(string where, Node script)
    {
        Assert.NotEmpty(where);

        SqliteProvider.Instance.Planner!.Validate([script]);
    }

    [Fact(DisplayName = "the refusal names the later member, the earlier member and the family they share")]
    public void The_message_names_both_members_and_the_family()
    {
        var refusal = Assert.Throws<NotSupportedException>(() => SqliteProvider.Instance.Planner!.Validate(
            [Of(new AddColumn("t", Column("a")), new SoftDeleteColumn("t", "v1", false))]));

        Assert.StartsWith("SoftDeleteColumn is a member of a Script after AddColumn", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("tables and columns", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a family shared on several counts is named once for each")]
    public void Several_shared_families_are_all_named()
    {
        var refusal = Assert.Throws<NotSupportedException>(() => SqliteProvider.Instance.Planner!.Validate([Of(Foreign, Foreign)]));

        Assert.Contains("tables and columns, indexes, triggers and views, row history", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an operation that is not a Script is not judged by the rule")]
    public void A_plain_operation_is_not_refused()
    {
        SqliteProvider.Instance.Planner!.Validate([new AddColumn("t", Column("a")), new AddColumn("t", Column("b"))]);
    }

    [Fact(DisplayName = "a unit that plans a Script without validation refuses an overlapping one before any member is planned")]
    public async Task The_unit_backstops_the_rule()
    {
        var script = Of(new AddColumn("t", Column("a")), new AddColumn("t", Column("b")));
        var catalog = new Doubles.RoutedCatalog(_ => null);
        await using var connection = catalog.Connection();
        await using var unit = await SqliteProvider.Instance.Planner!.BeginUnitAsync(connection, [script], CancellationToken.None);

        await Assert.ThrowsAsync<NotSupportedException>(
            () => unit.PlanAsync(script, new Doubles.RoutedCatalog.Transaction(connection), CancellationToken.None));

        Assert.Empty(catalog.Executed);
    }

    [Fact(DisplayName = "PostgreSQL does not apply the SQLite rule to the same Script")]
    public void PostgreSQL_is_unaffected()
    {
        PostgresProvider.Instance.Planner!.Validate([Of(new AddColumn("t", Column("a")), new AddColumn("t", Column("b")))]);
    }
}
