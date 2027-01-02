using Microsoft.CodeAnalysis;

namespace Neemle.OrmLite.Tests.Unit.Gaps.GeneratorIndexToTableName;

// ORML-341 slice 4: the diagnostics about the indexes of one entity and where they are placed.
public sealed class IndexDeclarationTests
{
    private const string SoftDelete = "[SoftDelete(Tenant = SoftDeleteAttribute.Platform)] ";

    private static string Source(string indexes, string onClass = "") => IndexRun.Usings + onClass + indexes
        + " [Table(\"work_item\")] public class WorkItem { public Guid Id { get; set; } "
        + "public string OrderItem { get; set; } = \"\"; public string TotalCode { get; set; } = \"\"; "
        + "public DateTime? DeletedAt { get; set; } }";

    private static string NotLive(string source, string index, string reason) => IndexRun.Error(
        IndexRun.At(source, "[", index), "ORMLITE004",
        "Index 'ix_work_item_order_item_live' on 'WorkItem' is declared LiveOnly but " + reason
        + ". A LiveOnly index is a partial unique index over the live rows of a [SoftDelete] entity.");

    private static string Repeated(string where, string name) => IndexRun.Error(where, "ORMLITE005",
        "Index name '" + name + "' on 'WorkItem' is declared explicitly and is already the name of another index on the "
        + "same table; the second index of that name would silently not be created. Give each index its own name.");

    private static string Conflicting(string where, string name) => IndexRun.Error(where, "ORMLITE021",
        "Index name '" + name + "' on 'WorkItem' is used by two indexes that differ in columns, order, collation, "
        + "uniqueness or predicate; only one would be created. Give each its own Name.");

    [Theory]
    [InlineData("", "Unique = true, LiveOnly = true", "the entity is not [SoftDelete]")]
    [InlineData(SoftDelete, "LiveOnly = true", "the index is not Unique")]
    [InlineData("", "LiveOnly = true", "the entity is not [SoftDelete] and the index is not Unique")]
    public void A_live_only_index_needs_soft_delete_and_uniqueness(string onClass, string arguments, string reason)
    {
        var index = "Index(\"OrderItem\", " + arguments + ")";
        var source = Source("[" + index + "]", onClass);

        var run = IndexRun.Generate(source);

        run.Reports(NotLive(source, index, reason));
    }

    [Fact]
    public void A_unique_live_only_index_of_a_soft_delete_entity_is_accepted()
    {
        var run = IndexRun.Generate(Source("[Index(\"OrderItem\", Unique = true, LiveOnly = true)]", SoftDelete));

        run.Reports();
        IndexRun.InOrder(
            [IndexRun.Flat("Index (\"ix_work_item_order_item_live\", true, true, \"order_item\")")],
            run.Calls("Index").Select(IndexRun.Flat));
    }

    [Fact]
    public void Each_of_two_indexes_of_one_explicit_name_is_reported()
    {
        const string first = "Index(\"OrderItem\", Name = \"ix_shared\")";
        const string second = "Index(\"TotalCode\", Name = \"ix_shared\")";
        var source = Source("[" + first + "] [" + second + "]");

        var run = IndexRun.Generate(source);

        run.Reports(
            Repeated(IndexRun.At(source, "[", first), "ix_shared"),
            Repeated(IndexRun.At(source, "[", second), "ix_shared"));
    }

    [Fact]
    public void An_explicit_name_that_repeats_a_derived_one_is_reported_on_both_counts()
    {
        const string derived = "Index(\"OrderItem\")";
        const string named = "Index(\"TotalCode\", Name = \"ix_work_item_order_item\")";
        var source = Source("[" + derived + "] [" + named + "]");

        var run = IndexRun.Generate(source);

        run.Reports(
            Conflicting(IndexRun.At(source, "[", derived), "ix_work_item_order_item"),
            Repeated(IndexRun.At(source, "[", named), "ix_work_item_order_item"));
    }

    [Theory]
    [InlineData("Unique = true")]
    [InlineData("Where = \"TotalCode is null\"")]
    public void Two_derived_names_with_different_definitions_are_reported_once_on_the_first(string argument)
    {
        const string first = "Index(\"OrderItem\")";
        var source = Source("[" + first + "] [Index(\"OrderItem\", " + argument + ")]");

        var run = IndexRun.Generate(source);

        run.Reports(Conflicting(IndexRun.At(source, "[", first), "ix_work_item_order_item"));
    }

    [Fact]
    public void The_same_definition_twice_under_a_derived_name_is_accepted()
    {
        var run = IndexRun.Generate(Source("[Index(\"OrderItem\")] [Index(\"OrderItem asc\")]"));

        run.Reports();
    }

    private static MetadataReference Library(string source)
    {
        var compilation = IndexRun.Compilation(
            "using Neemle.OrmLite; using System; namespace Shelf; " + source, assembly: "Shelf");
        using var image = new MemoryStream();
        var emitted = compilation.Emit(image);
        Assert.True(emitted.Success, string.Join("\n", emitted.Diagnostics));
        return MetadataReference.CreateFromImage(image.ToArray());
    }

    [Fact]
    public void An_index_inherited_from_a_referenced_class_is_reported_at_the_entity()
    {
        var library = Library("public class TrackedRow { public Guid Id { get; set; } "
            + "[Index(LiveOnly = true)] public string OrderItem { get; set; } = \"\"; }");
        const string source = "using Neemle.OrmLite;\nnamespace Fixture;\n"
            + "[Table(\"work_item\")] public class WorkItem : Shelf.TrackedRow { }";

        var run = IndexRun.Generate(IndexRun.Compilation(source, [library]));

        run.Reports(IndexRun.Error(
            IndexRun.At(source, "class ", "WorkItem"), "ORMLITE004",
            "Index 'ix_work_item_order_item_live' on 'WorkItem' is declared LiveOnly but the entity is not [SoftDelete] "
            + "and the index is not Unique. A LiveOnly index is a partial unique index over the live rows of a "
            + "[SoftDelete] entity."));
    }
}
