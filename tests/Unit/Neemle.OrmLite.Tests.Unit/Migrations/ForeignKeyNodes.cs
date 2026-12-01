using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// What the foreign key tests of this tier share: the node a builder call is expected to leave, and the one operation a
// builder holds afterwards.
internal static class ForeignKeyNodes
{
    public static MigrationBuilder Builder() => new(PostgresProvider.Instance);

    public static NodeList Columns(params string[] names) => NodeList.Of(names.Select(n => (Node)new ColumnRef(n)));

    public static AddForeignKey Expected(
        string[] columns, string[] referenced, ReferentialAction? onDelete = null, ReferentialAction? onUpdate = null) =>
        new("fk", "child", Columns(columns), "parent", Columns(referenced), onDelete, onUpdate);

    public static AddForeignKey Only(MigrationBuilder builder) => Assert.IsType<AddForeignKey>(Assert.Single(builder.Nodes));
}
