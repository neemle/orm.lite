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
            builder.AddForeignKey("fk", "child", new string[] { null! }, "parent", new[] { "id" }));

        Assert.IsAssignableFrom<ArgumentException>(error); // fails on HEAD: error is null
        Assert.Empty(builder.Nodes);
    }
}
