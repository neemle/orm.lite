using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Tests.Unit.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.SingleTable;

public sealed class SingleTableStatementTests
{
    public abstract class Shape
    {
        public Guid Id { get; set; }
    }

    public sealed class Circle : Shape
    {
        public int Radius { get; set; }
    }

    private static readonly EntityDescriptor Root = EntityDescriptor.Of("Shape", "shapes", true)
        .Property("Id", "id", ColumnType.Uuid, false, true)
        .Property("Radius", "radius", ColumnType.Int32, true, false)
        .Discriminator("kind", null);

    private static readonly EntityDescriptor CircleOnly = EntityDescriptor.Of("Circle", "shapes", false)
        .Property("Id", "id", ColumnType.Uuid, false, true)
        .Property("Radius", "radius", ColumnType.Int32, true, false)
        .Discriminator("kind", "circle");

    static SingleTableStatementTests()
    {
        OrmMeta.Register<Shape>(Root);
        OrmMeta.Register<Circle>(CircleOnly);
    }

    private static string Sql(Node tree) => StatementCompiler.Compile(tree, PostgresProvider.Instance, StatementKind.Write).Text;

    [Fact(DisplayName = "a variant's get, update and delete by key also filter on its discriminator value")]
    public void Keyed_statements_filter_on_the_variant()
    {
        var key = Guid.NewGuid();

        Assert.EndsWith("WHERE \"id\" = @k AND \"kind\" = @kind", Sql(EntityStatements.Get(CircleOnly, key)));
        Assert.EndsWith("SET \"radius\" = @s0 WHERE \"id\" = @key AND \"kind\" = @kind", Sql(EntityStatements.Update(CircleOnly, [key, 2, "circle"])));
        Assert.EndsWith("WHERE \"id\" = @k AND \"kind\" = @kind", Sql(EntityStatements.Delete(CircleOnly, key)));
        Assert.EndsWith("WHERE \"id\" = @k", Sql(EntityStatements.Delete(Root, key)));
    }

    [Fact(DisplayName = "an update never sets the discriminator: the root filters on the instance's own kind, so no row is reclassified")]
    public void Updates_never_reclassify()
    {
        var update = EntityStatements.Update(Root, [Guid.NewGuid(), 2, "circle"]);

        Assert.EndsWith("SET \"radius\" = @s0 WHERE \"id\" = @key AND \"kind\" = @kind", Sql(update));
        Assert.Equal(["radius"], Root.SetColumns.Select(c => c.Column));
    }

    [Fact(DisplayName = "a variant query filters on its discriminator in WHERE, before ordering and paging, and so does its count")]
    public void Variant_queries_filter_in_sql()
    {
        var db = ClosedDataSource.Context();

        var page = new Query<Circle>(db, _ => new Circle()).Where(c => c.Radius > 1).OrderBy(c => c.Radius).Skip(2).Take(3).RenderSelect();
        var all = new Query<Shape>(db, _ => new Circle()).RenderSelect();

        Assert.Equal(
            "SELECT * FROM \"shapes\" WHERE \"kind\" = @p0 AND \"radius\" > @p1 ORDER BY \"radius\" ASC NULLS LAST LIMIT 3 OFFSET 2",
            page);
        Assert.DoesNotContain("kind", all);
    }

    [Fact(DisplayName = "the discriminator is a non-null text column appended to the descriptor")]
    public void The_discriminator_is_a_column()
    {
        Assert.Equal(new ColumnDescriptor("<discriminator>", "kind", ColumnType.Text, false, false), CircleOnly.Columns[^1]);
        Assert.Throws<ArgumentNullException>(() => global::Neemle.OrmLite.SingleTable.Unknown(null!, "x"));
    }
}
