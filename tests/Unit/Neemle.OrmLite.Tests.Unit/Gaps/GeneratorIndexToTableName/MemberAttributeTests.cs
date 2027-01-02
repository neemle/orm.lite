namespace Neemle.OrmLite.Tests.Unit.Gaps.GeneratorIndexToTableName;

// ORML-341 slice 4: which attributes are in effect on a property, and how their arguments read.
public sealed class MemberAttributeTests
{
    private static string Property(string name, string column, string type, bool nullable, string shape = "") =>
        "Property (\"" + name + "\", \"" + column + "\", Nodes.ColumnType." + type + ", "
        + (nullable ? "true" : "false") + ", false" + shape + ")";

    private const string IdProperty = "Property (\"Id\", \"id\", Nodes.ColumnType.Uuid, false, true)";

    private static void Columns(IndexOutcome run, params string[] calls) => IndexRun.InOrder(
        calls.Select(IndexRun.Flat), run.Calls("Property", "Index").Select(IndexRun.Flat));

    private static string Chain(string onRoot) => IndexRun.Usings
        + "[AttributeUsage(AttributeTargets.Property)] public sealed class TrackedAttribute : Attribute { }\n"
        + "public sealed class LooseAttribute : Attribute { }\n"
        + "[AttributeUsage(AttributeTargets.Property, Inherited = false)] public sealed class LocalAttribute : Attribute "
        + "{ }\n"
        + "public class TicketRow { public Guid Id { get; set; } [Index, Column(\"legacy_code\")] " + onRoot
        + "public virtual string TicketCode { get; set; } = \"\"; }\n"
        + "public class MiddleRow : TicketRow { [Index(Unique = true)] "
        + "public override string TicketCode { get; set; } = \"\"; }\n"
        + "[Table(\"ticket\")] public class Ticket : MiddleRow { public override string TicketCode { get; set; } = \"\"; }";

    [Theory]
    [InlineData("", null)]
    [InlineData("[Tracked] ", null)]
    [InlineData("[Loose] ", null)]
    [InlineData("[Local] ", null)]
    [InlineData("[Missing] ", "CS0246")]
    public void The_nearest_declaration_of_each_attribute_is_in_effect_through_overrides(
        string onRoot, string? inputError)
    {
        var run = IndexRun.Generate(Chain(onRoot), inputError is null ? [] : [inputError, inputError]);

        run.Reports();
        Columns(run, IdProperty, Property("TicketCode", "legacy_code", "Text", false),
            "Index (\"ix_ticket_legacy_code\", true, false, \"legacy_code\")");
    }

    private static string Item(string member) => IndexRun.Usings
        + "[Table(\"item\")] public class Item { public Guid Id { get; set; } " + member + " }";

    [Theory]
    [InlineData("public System.Nullable<int> StockRank { get; set; }", "Int32", true, "")]
    [InlineData("public int StockRank { get; set; }", "Int32", false, "")]
    [InlineData("[Numeric(scale: 4, precision: 18)] public decimal StockRank { get; set; }", "Decimal", false,
        ", 18, 4")]
    [InlineData("public decimal StockRank { get; set; }", "Decimal", false, "")]
    [InlineData("\n#nullable disable\npublic System.Nullable<int> StockRank { get; set; }\n#nullable restore\n",
        "Int32", true, "")]
    [InlineData("[JsonColumn] public int[] StockRank { get; set; } = new int[0];", "Json", false, "")]
    [InlineData("[JsonColumn] public int[]? StockRank { get; set; }", "Json", true, "")]
    public void A_column_takes_the_nullability_and_the_shape_of_its_property(
        string member, string type, bool nullable, string shape)
    {
        var run = IndexRun.Generate(Item(member));

        run.Reports();
        Columns(run, IdProperty, Property("StockRank", "stock_rank", type, nullable, shape));
    }

    private static string Term(bool unique, bool descending, string nulls, bool lower) =>
        "Index (\"ix_item_item_code\", " + Flag(unique) + ", false, IndexTerm.Of(\"item_code\", " + Flag(descending)
        + ", Nodes.NullsPlacement." + nulls + ", null, " + Flag(lower) + "))";

    private static string Flag(bool value) => value ? "true" : "false";

    private static string Plain(bool unique) =>
        "Index (\"ix_item_item_code\", " + Flag(unique) + ", false, \"item_code\")";

    private static void Indexes(string arguments, string expected, params string[] inputErrors)
    {
        var run = IndexRun.Generate(
            Item("[Index(" + arguments + ")] public string ItemCode { get; set; } = \"\";"), inputErrors);

        run.Reports();
        Columns(run, IdProperty, Property("ItemCode", "item_code", "Text", false), expected);
    }

    [Fact]
    public void A_flag_written_false_is_not_set() =>
        Indexes("Unique = false, Descending = false, Lower = false", Plain(false));

    [Fact]
    public void A_flag_written_true_is_set() =>
        Indexes("Unique = true, Descending = true, Lower = true", Term(true, true, "Unspecified", true));

    [Fact]
    public void A_nulls_argument_that_is_no_value_reads_as_unset() => Indexes("Nulls = null", Plain(false), "CS0037");

    [Fact]
    public void A_flag_that_is_no_constant_is_not_set()
    {
        var run = IndexRun.Generate(
            Item("public static bool Chosen = true; [Index(Unique = Chosen)] public string ItemCode { get; set; } = \"\";"),
            "CS0182");

        run.Reports();
        Columns(run, IdProperty, Property("ItemCode", "item_code", "Text", false), Plain(false));
    }

    [Theory]
    [InlineData("Digits, 2", "")]
    [InlineData("12, Digits", ", 12, 0")]
    public void A_numeric_part_that_is_no_constant_reads_as_zero(string arguments, string shape)
    {
        var run = IndexRun.Generate(
            Item("public static int Digits = 6; [Numeric(" + arguments + ")] public decimal StockRank { get; set; }"),
            "CS0182");

        run.Reports();
        Columns(run, IdProperty, Property("StockRank", "stock_rank", "Decimal", false, shape));
    }

    [Fact]
    public void A_nulls_argument_places_the_nulls() =>
        Indexes("Nulls = NullsPlacement.Last", Term(false, false, "Last", false));
}
