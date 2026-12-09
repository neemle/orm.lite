// Provenance (ORML-278, FULL, round 2): reviewer-authored test source, placed unchanged except this header. It FAILED at 4d42e55f for the
// stated reason (a null element of a column list was accepted by the builder and failed only when the migration was rendered); the
// builder now refuses it and the test passes unedited (section 803.8: never deleted, never weakened).
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

public sealed class ForeignKeyNullElementTests
{
    [Fact]
    public void A_null_name_in_a_column_list_is_refused_where_the_builder_is_called()
    {
        var builder = ForeignKeyNodes.Builder();

        var error = Record.Exception(() =>
            builder.AddCompositeForeignKey("fk", "child", new string[] { null! }, "parent", new[] { "id" }));

        Assert.IsAssignableFrom<ArgumentException>(error); // fails on HEAD: error is null
        Assert.Empty(builder.Nodes);
    }

    // Added at the landing replay (ORML-278, tech lead ruling on the QA point M2): the reviewer test above pins the column list only;
    // this one pins the referenced list: the argument type, the parameter, the position of the element and that nothing was added.
    [Fact]
    public void A_null_name_in_the_referenced_list_is_refused_by_parameter_and_position_before_any_operation_is_added()
    {
        var builder = ForeignKeyNodes.Builder();

        var error = Assert.Throws<ArgumentNullException>(() =>
            builder.AddCompositeForeignKey("fk", "child", new[] { "a", "b" }, "parent", new string[] { "a", null! }));

        Assert.Equal("refColumns", error.ParamName);
        Assert.Contains("element 2", error.Message);
        Assert.Empty(builder.Nodes);
    }
}
