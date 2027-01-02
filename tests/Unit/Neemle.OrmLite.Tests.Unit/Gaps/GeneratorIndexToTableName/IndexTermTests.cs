namespace Neemle.OrmLite.Tests.Unit.Gaps.GeneratorIndexToTableName;

// ORML-341 slice 4: the written terms of an [Index] declaration.
public sealed class IndexTermTests
{
    private const string Item = " [Table(\"work_item\")] public class WorkItem { public Guid Id { get; set; } "
        + "public int DuePriority { get; set; } public string OrderItem { get; set; } = \"\"; }";

    private const string Terms = "; a term is a column or lower of a column, then optionally asc or desc, nulls first "
        + "or nulls last, and collate with a name";

    private static string Source(string index) => IndexRun.Usings + "[" + index + "]" + Item;

    private static string Refused(string source, string index, string name, string problem) => IndexRun.Error(
        IndexRun.At(source, "[", index), "ORMLITE020", "Index '" + name + "' on 'WorkItem': " + problem);

    private static string Term(bool descending, string nulls) =>
        "Index (\"ix_work_item_due_priority\", false, false, IndexTerm.Of(\"due_priority\", "
        + (descending ? "true" : "false") + ", Nodes.NullsPlacement." + nulls + ", null, false))";

    [Theory]
    [InlineData("DuePriority nulls first", false, "First")]
    [InlineData("DuePriority nulls last", false, "Last")]
    [InlineData("DuePriority desc NULLS LAST", true, "Last")]
    public void A_nulls_placement_reaches_the_index(string term, bool descending, string nulls)
    {
        var run = IndexRun.Generate(Source("Index(\"" + term + "\")"));

        run.Reports();
        IndexRun.InOrder([IndexRun.Flat(Term(descending, nulls))], run.Calls("Index").Select(IndexRun.Flat));
    }

    [Theory]
    [InlineData("DuePriority nulls", "nulls")]
    [InlineData("DuePriority nulls middle", "nulls")]
    [InlineData("DuePriority nulls first nulls last", "nulls")]
    [InlineData("DuePriority sideways", "sideways")]
    public void A_word_that_is_no_modifier_refuses_the_term(string term, string word)
    {
        var index = "Index(\"" + term + "\")";
        var source = Source(index);

        var run = IndexRun.Generate(source);

        run.Reports(Refused(source, index, "ix_work_item_", "cannot read '" + word + "' in the term '" + term + "'" + Terms));
        Assert.Empty(run.Calls("Index"));
    }

    [Theory]
    [InlineData("Index(\"\")", "the term '' names no column")]
    [InlineData("Index(\"  \")", "the term '  ' names no column")]
    [InlineData("Index(new string[] { null! })", "the term '' names no column")]
    [InlineData("Index((string[])null!)", "it names no column")]
    [InlineData("Index", "it names no column")]
    [InlineData("Index(\"MissingColumn\")", "'MissingColumn' is not a property or column of the entity")]
    public void A_declaration_without_a_usable_term_is_refused(string index, string problem)
    {
        var source = Source(index);

        var run = IndexRun.Generate(source);

        run.Reports(Refused(source, index, "ix_work_item_", problem));
        Assert.Empty(run.Calls("Index"));
    }

    [Fact]
    public void Lower_over_a_number_column_is_refused_and_the_term_is_kept()
    {
        const string index = "Index(\"lower(DuePriority)\")";
        var source = Source(index);

        var run = IndexRun.Generate(source);

        run.Reports(Refused(source, index, "ix_work_item_due_priority",
            "collate and lower apply to text columns, and 'DuePriority' is int"));
    }

    [Fact]
    public void Terms_on_a_property_index_are_refused()
    {
        const string index = "Index(\"OrderItem\")";
        var source = IndexRun.Usings + "[Table(\"work_item\")] public class WorkItem { public Guid Id { get; set; } "
            + "[" + index + "] public int DuePriority { get; set; } public string OrderItem { get; set; } = \"\"; }";

        var run = IndexRun.Generate(source);

        run.Reports(Refused(source, index, "ix_work_item_due_priority",
            "an [Index] on a property takes no terms; list further columns in an [Index] on the class"));
    }

    [Theory]
    [InlineData("Index((string[])null!)")]
    [InlineData("Index")]
    public void A_property_index_with_no_term_written_indexes_the_property(string index)
    {
        var run = IndexRun.Generate(IndexRun.Usings + "[Table(\"work_item\")] public class WorkItem { "
            + "public Guid Id { get; set; } [" + index + "] public int DuePriority { get; set; } }");

        run.Reports();
        IndexRun.InOrder(
            [IndexRun.Flat("Index (\"ix_work_item_due_priority\", false, false, \"due_priority\")")],
            run.Calls("Index").Select(IndexRun.Flat));
    }
}
