namespace Neemle.OrmLite.Tests.Unit.Gaps.GeneratorIndexToTableName;

// ORML-341 slice 4: the Where text of an [Index], each operator and each column type.
public sealed class IndexFilterTests
{
    private static string Source(string where) => IndexRun.Usings + "public enum Level { Low, High }\n"
        + "[Index(\"OrderItem\", Where = \"" + where + "\")] [Table(\"work_item\")] public class WorkItem { "
        + "public Guid Id { get; set; } public string OrderItem { get; set; } = \"\"; "
        + "public int DuePriority { get; set; } public long TotalCount { get; set; } "
        + "public double UnitWeight { get; set; } public decimal ListPrice { get; set; } "
        + "public Level Severity { get; set; } public bool IsDone { get; set; } public Guid OwnerId { get; set; } }";

    private const string Index =
        "Index (\"ix_work_item_order_item\", false, false, IndexTerm.Of(\"order_item\", false, "
        + "Nodes.NullsPlacement.Unspecified, null, false))";

    private static string Filter(params string[] conditions) => "Filter (" + string.Join(", ", conditions) + ")";

    private static string Compared(string column, string operation, string value) =>
        "IndexCondition.Of(\"" + column + "\", IndexFilterOp." + operation + ", " + value + ")";

    [Theory]
    [InlineData("DuePriority = 5", "due_priority", "Equal", "5L")]
    [InlineData("DuePriority <> 6", "due_priority", "NotEqual", "6L")]
    [InlineData("DuePriority < 7", "due_priority", "Less", "7L")]
    [InlineData("DuePriority <= 8", "due_priority", "LessOrEqual", "8L")]
    [InlineData("DuePriority > 9", "due_priority", "Greater", "9L")]
    [InlineData("DuePriority >= 10", "due_priority", "GreaterOrEqual", "10L")]
    [InlineData("TotalCount > 9000000000", "total_count", "Greater", "9000000000L")]
    [InlineData("UnitWeight >= 2", "unit_weight", "GreaterOrEqual", "2L")]
    [InlineData("ListPrice < 3", "list_price", "Less", "3L")]
    [InlineData("OrderItem = 'a''b'", "order_item", "Equal", "\"a'b\"")]
    [InlineData("Severity = 'High'", "severity", "Equal", "\"High\"")]
    [InlineData("IsDone = FALSE", "is_done", "Equal", "false")]
    [InlineData("IsDone <> true", "is_done", "NotEqual", "true")]
    public void A_condition_reaches_the_filter_of_the_index(string where, string column, string operation, string value)
    {
        var run = IndexRun.Generate(Source(where));

        run.Reports();
        IndexRun.InOrder(
            [IndexRun.Flat(Index), IndexRun.Flat(Filter(Compared(column, operation, value)))],
            run.Calls("Index", "Filter").Select(IndexRun.Flat));
    }

    [Theory]
    [InlineData("OrderItem is null", "IndexCondition.Null(\"order_item\")")]
    [InlineData("OrderItem IS NOT NULL", "IndexCondition.NotNull(\"order_item\")")]
    public void A_null_test_reaches_the_filter_of_the_index(string where, string condition)
    {
        var run = IndexRun.Generate(Source(where));

        run.Reports();
        IndexRun.InOrder(
            [IndexRun.Flat(Index), IndexRun.Flat(Filter(condition))],
            run.Calls("Index", "Filter").Select(IndexRun.Flat));
    }

    [Fact]
    public void Conditions_joined_by_and_keep_their_written_order()
    {
        var run = IndexRun.Generate(Source("DuePriority < 9 and DuePriority > -1"));

        run.Reports();
        IndexRun.InOrder(
            [IndexRun.Flat(Index),
                IndexRun.Flat(Filter(Compared("due_priority", "Less", "9L"), Compared("due_priority", "Greater", "-1L")))],
            run.Calls("Index", "Filter").Select(IndexRun.Flat));
    }

    private const string Unreadable = "cannot read the condition 'DuePriority ~ 1' in Where; a condition is a "
        + "column compared with a text, number or flag by one of = <> < <= > >=, or a column that is null or is "
        + "not null, joined by and";

    [Theory]
    [InlineData("DuePriority = 'x'", "'DuePriority' is int and cannot be compared with 'x'")]
    [InlineData("DuePriority = true", "'DuePriority' is int and cannot be compared with true")]
    [InlineData("OrderItem = 5", "'OrderItem' is string and cannot be compared with 5")]
    [InlineData("IsDone = 1", "'IsDone' is bool and cannot be compared with 1")]
    [InlineData("IsDone = 'yes'", "'IsDone' is bool and cannot be compared with 'yes'")]
    [InlineData("OwnerId = 1", "'OwnerId' is global::System.Guid and cannot be compared with 1")]
    [InlineData("Severity = 1", "'Severity' is global::Fixture.Level and cannot be compared with 1")]
    [InlineData("TotalCount = 9223372036854775808",
        "the number 9223372036854775808 does not fit a 64-bit integer, the range a Where condition compares with")]
    [InlineData("MissingColumn = 1", "'MissingColumn' is not a property or column of the entity")]
    [InlineData("DuePriority ~ 1", Unreadable)]
    [InlineData("ListPrice > 1.5", "the condition 'ListPrice > 1.5' in Where compares with a decimal number; a Where "
        + "condition compares with a whole number, a text or a flag, so write the bound as a whole number of the "
        + "smallest unit or leave it out of the index")]
    public void A_condition_the_column_cannot_take_is_refused_and_left_out(string where, string problem)
    {
        var source = Source(where);

        var run = IndexRun.Generate(source);

        run.Reports(IndexRun.Error(
            IndexRun.At(source, "[", "Index(\"OrderItem\", Where = \"" + where + "\")"), "ORMLITE020",
            "Index 'ix_work_item_order_item' on 'WorkItem': " + problem));
        IndexRun.InOrder(
            [IndexRun.Flat("Index (\"ix_work_item_order_item\", false, false, \"order_item\")")],
            run.Calls("Index", "Filter").Select(IndexRun.Flat));
    }
}
