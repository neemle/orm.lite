using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Unit.Gaps.SqliteMigrationPlanner;

public sealed class PlannerRefusalTests
{
    private static void Validate(Node operation) => Planning.Planner.Validate([operation]);

    private static string Refused(Node operation) =>
        Assert.Throws<NotSupportedException>(() => Validate(operation)).Message;

    private static NodeList Columns(params string[] names) => NodeList.Of(names.Select(n => (Node)new ColumnRef(n)));

    private static CreateTable Priced(int precision, int scale) =>
        new("s2_priced", [new ColumnDef("price", new TypeRef(ColumnType.Decimal, precision, scale))]);

    [Theory(DisplayName = "a decimal column is accepted up to 28 digits with a scale inside the precision")]
    [InlineData(0, 0)]
    [InlineData(28, 28)]
    [InlineData(10, 2)]
    public void A_storable_decimal_is_accepted(int precision, int scale) => Validate(Priced(precision, scale));

    [Theory(DisplayName = "a decimal column SQLite cannot store exactly is refused by its precision and scale")]
    [InlineData(29, 2)]
    [InlineData(5, 6)]
    [InlineData(0, 2)]
    public void An_unstorable_decimal_is_refused(int precision, int scale) =>
        Assert.Contains($"precision {precision} and scale {scale}", Refused(Priced(precision, scale)), StringComparison.Ordinal);

    private static CreateIndex Collated(string? collation) =>
        new("ix", "s2_docs", [new OrderTerm(new ColumnRef("name"), false, Collation: collation)]);

    [Theory(DisplayName = "an index term keeps a collation SQLite has, in any ASCII case, or none")]
    [InlineData("BINARY")]
    [InlineData("nocase")]
    [InlineData("RTrim")]
    [InlineData(null)]
    public void A_known_collation_is_accepted(string? collation) => Validate(Collated(collation));

    [Fact(DisplayName = "an index term with a collation SQLite does not have is refused, naming the ones it has")]
    public void An_unknown_collation_is_refused()
    {
        var message = Refused(Collated("de_DE"));

        Assert.Contains("collation 'de_DE'", message, StringComparison.Ordinal);
        Assert.Contains("BINARY, NOCASE, RTRIM", message, StringComparison.Ordinal);
    }

    private static UpdateData Update(params Node[] slots) =>
        new("s2_docs", NodeList.Of(slots), new BoolLit(true));

    private static Assignment Set(string column) => new(new ColumnRef(column), new IntLit(1));

    [Fact(DisplayName = "an UpdateData assigns two columns, and not one column in two cases")]
    public void An_update_assigns_a_column_once()
    {
        Validate(Update(Set("a"), Set("b")));

        Assert.Contains("assigns the columns 'a' and 'A'", Refused(Update(Set("a"), Set("A"))), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an UpdateData with a slot that is not an assignment is refused")]
    public void A_slot_that_is_no_assignment_is_refused() =>
        Assert.Contains(
            "not an Assignment", Refused(Update(Set("a"), new IntLit(1))), StringComparison.Ordinal);

    private static InsertSelect Insert(string[] columns, Conflict? conflict = null) =>
        new("s2_docs", Columns(columns), new Select(Columns("x", "y"), new TableRef("s2_source")), conflict);

    [Fact(DisplayName = "an InsertSelect names each target column and conflict key column once")]
    public void An_insert_select_names_a_column_once()
    {
        Validate(Insert(["a", "b"]));
        Validate(Insert(["a", "b"], new Conflict(Columns("a", "b"), null)));

        Assert.Contains("inserts into the columns 'a' and 'A'", Refused(Insert(["a", "A"])), StringComparison.Ordinal);
        Assert.Contains(
            "names the conflict key columns 'b' and 'B'",
            Refused(Insert(["a", "b"], new Conflict(Columns("b", "B"), null))),
            StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a unique constraint and a primary key name each column once, in any ASCII case")]
    public void A_key_names_a_column_once()
    {
        Validate(new AddConstraint("s2_docs", new UniqueDef("uq", Columns("a", "b"))));

        Assert.Contains(
            "the UNIQUE constraint 'uq' names the columns 'a' and 'A'",
            Refused(new AddConstraint("s2_docs", new UniqueDef("uq", Columns("a", "A")))),
            StringComparison.Ordinal);
        Assert.Contains(
            "the PRIMARY KEY names the columns 'k' and 'K'",
            Refused(new CreateTable(
                "s2_keyed",
                [new ColumnDef("k", new TypeRef(ColumnType.Int64), false)],
                [new TablePrimaryKey(Columns("k", "K"))])),
            StringComparison.Ordinal);
    }

    [Fact(DisplayName = "no operation is no operation to validate")]
    public void A_missing_operation_is_refused() =>
        Assert.Throws<ArgumentNullException>(() => Planning.Planner.Validate([null!]));
}
