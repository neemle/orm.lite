using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-418 (design: F9 ADR 7d7cc616, D1): every AddForeignKey member refuses a null name, table, column and referenced
// column at the call, with ArgumentNullException naming the parameter, before any operation is added. Until then the
// single-column members took a null and the migration failed only when it ran. The list member keeps its element check
// (ForeignKeyNullElementTests).
public sealed class ForeignKeyNullArgumentTests
{
    // One call per member and per argument; the other arguments are valid, so the null is the only reason to refuse.
    public static TheoryData<string, string, Action<MigrationBuilder>> Calls() => new()
    {
        { "name", "five-string", b => b.AddForeignKey(null!, "child", "a", "parent", "id") },
        { "table", "five-string", b => b.AddForeignKey("fk", null!, "a", "parent", "id") },
        { "column", "five-string", b => b.AddForeignKey("fk", "child", (string)null!, "parent", "id") },
        { "refTable", "five-string", b => b.AddForeignKey("fk", "child", "a", null!, "id") },
        { "refColumn", "five-string", b => b.AddForeignKey("fk", "child", "a", "parent", (string)null!) },
        { "name", "single-column",
            b => b.AddForeignKeyWithActions(null!, "child", "a", "parent", "id", ReferentialAction.Cascade) },
        { "table", "single-column",
            b => b.AddForeignKeyWithActions("fk", null!, "a", "parent", "id", ReferentialAction.Cascade) },
        { "column", "single-column",
            b => b.AddForeignKeyWithActions("fk", "child", (string)null!, "parent", "id", onDelete: null) },
        { "refTable", "single-column",
            b => b.AddForeignKeyWithActions("fk", "child", "a", null!, "id", ReferentialAction.Cascade) },
        { "refColumn", "single-column",
            b => b.AddForeignKeyWithActions("fk", "child", "a", "parent", (string)null!, null, null, true) },
        { "name", "list", b => b.AddCompositeForeignKey(null!, "child", ["a"], "parent", ["id"]) },
        { "table", "list", b => b.AddCompositeForeignKey("fk", null!, ["a"], "parent", ["id"]) },
        { "refTable", "list", b => b.AddCompositeForeignKey("fk", "child", ["a"], null!, ["id"]) },
    };

    [Theory(DisplayName = "a null name, table or column is refused by parameter before any operation is added")]
    [MemberData(nameof(Calls))]
    public void A_null_argument_is_refused_at_the_call(string parameter, string member, Action<MigrationBuilder> call)
    {
        var builder = ForeignKeyNodes.Builder();

        var error = Assert.Throws<ArgumentNullException>(() => call(builder));

        Assert.True(parameter == error.ParamName, $"the {member} member named '{error.ParamName}', not '{parameter}'");
        Assert.Empty(builder.Nodes);
    }

    [Fact(DisplayName = "an untyped null still binds to a member and is refused by its parameter name")]
    public void An_untyped_null_binds_and_is_refused()
    {
        var builder = ForeignKeyNodes.Builder();

        var column = Assert.Throws<ArgumentNullException>(() => builder.AddForeignKey("fk", "t", null!, "o", "id"));
        var reference = Assert.Throws<ArgumentNullException>(() => builder.AddForeignKey("fk", "t", "a", "o", null!));

        Assert.Equal("column", column.ParamName);
        Assert.Equal("refColumn", reference.ParamName);
        Assert.Empty(builder.Nodes);
    }

    [Fact(DisplayName = "a valid call after a refused one adds its node: the refusal leaves the builder usable")]
    public void A_refusal_leaves_the_builder_usable()
    {
        var builder = ForeignKeyNodes.Builder();
        Assert.Throws<ArgumentNullException>(() => builder.AddForeignKey("fk", "child", (string)null!, "parent", "id"));

        builder.AddForeignKey("fk", "child", "a", "parent", "id");

        Assert.Equal(ForeignKeyNodes.Expected(["a"], ["id"]), ForeignKeyNodes.Only(builder));
    }
}
