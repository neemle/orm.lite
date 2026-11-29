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

    public sealed class Dot
    {
        public Guid Id { get; set; }

        public int Size { get; set; }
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
        OrmMeta.Register<Dot>(EntityDescriptor.Of("Dot", "dots", true)
            .Property("Id", "id", ColumnType.Uuid, false, true)
            .Property("Size", "size", ColumnType.Int32, false, false));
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

    [Fact(DisplayName = "an ordinary entity's update by key keeps its plain key filter")]
    public void Ordinary_updates_are_unchanged()
    {
        var plain = EntityDescriptor.Of("Plain", "plain", true)
            .Property("Id", "id", ColumnType.Uuid, false, true)
            .Property("Name", "name", ColumnType.Text, false, false);

        Assert.Equal("UPDATE \"plain\" SET \"name\" = @s0 WHERE \"id\" = @key", Sql(EntityStatements.Update(plain, [Guid.Empty, "n"])));
    }

    [Fact(DisplayName = "a variant query filters on its discriminator in WHERE, before ordering and paging, and so does its count")]
    public void Variant_queries_filter_in_sql()
    {
        var db = ClosedDataSource.Context();

        var page = new Query<Circle>(db, _ => new Circle()).Where(c => c.Radius > 1).OrderBy(c => c.Radius).Skip(2).Take(3).RenderSelect();
        var all = new Query<Shape>(db, _ => new Circle()).RenderSelect();

        Assert.Equal(
            "SELECT * FROM \"shapes\" WHERE \"kind\" = 'circle' AND \"radius\" > @p0 ORDER BY \"radius\" ASC NULLS LAST LIMIT 3 OFFSET 2",
            page);
        Assert.DoesNotContain("kind", all);
    }

    [Fact(DisplayName = "a variant subquery under WhereIn keeps the outer parameters: its discriminator is a literal")]
    public void Variant_subqueries_keep_the_outer_parameters()
    {
        var db = ClosedDataSource.Context();

        var statement = new Query<Shape>(db, _ => new Circle()).Where(s => s.Id != Guid.Empty)
            .WhereIn<Circle>(s => s.Id, q => q.Where(c => c.Radius > 4), c => c.Id).CompileSelect();

        Assert.Equal(
            "SELECT * FROM \"shapes\" WHERE \"id\" <> @p0 AND \"id\" IN (SELECT \"id\" FROM \"shapes\" WHERE \"kind\" = 'circle' "
            + "AND \"radius\" > @p1)",
            statement.Text);
        Assert.Equal([Guid.Empty, (object)4], statement.Parameters.Select(p => p.Value));
    }

    [Fact(DisplayName = "a variant's upsert writes its kind and updates only a conflicting row of that kind")]
    public void Variant_upserts_keep_to_their_kind()
    {
        var circles = new Query<Circle>(ClosedDataSource.Context(), _ => new Circle());

        var (sql, parameters) = circles.RenderUpsert(
            new Row<Circle>().With(c => c.Id, Guid.Empty).With(c => c.Radius, 3), [c => c.Id], OnConflict.DoUpdate,
            [UpsertSet<Circle>.Inserted(c => c.Radius)]);

        Assert.Equal(
            "INSERT INTO \"shapes\" (\"id\", \"radius\", \"kind\") VALUES (@p0, @p1, @p2) ON CONFLICT (\"id\") DO UPDATE "
            + "SET \"radius\" = @p3 WHERE \"shapes\".\"kind\" = 'circle'",
            sql);
        Assert.Equal([Guid.Empty, (object)3, "circle", 3], parameters);
    }

    [Fact(DisplayName = "a variant's bulk insert writes its kind on every row; the root's refuses, as its rows name no variant")]
    public void Bulk_inserts_carry_the_kind()
    {
        var db = ClosedDataSource.Context();

        var (sql, parameters) = new Query<Circle>(db, _ => new Circle()).RenderInsertMany(
            [new Row<Circle>().With(c => c.Id, Guid.Empty).With(c => c.Radius, 1)]);
        var root = Assert.Throws<InvalidOperationException>(() => new Query<Shape>(db, _ => new Circle())
            .RenderInsertMany([new Row<Shape>().With(s => s.Id, Guid.Empty)]));

        Assert.Equal("INSERT INTO \"shapes\" (\"id\", \"radius\", \"kind\") VALUES (@p0, @p1, @p2)", sql);
        Assert.Equal([Guid.Empty, (object)1, "circle"], parameters);
        Assert.StartsWith("shapes is the table of a single-table family, and a bulk insert through its root names no variant",
            root.Message);
    }

    [Fact(DisplayName = "an entity outside a family upserts and bulk inserts its own columns only")]
    public async Task Ordinary_row_writes_are_unchanged()
    {
        var dots = new Query<Dot>(ClosedDataSource.Context(), _ => new Dot());
        var row = new Row<Dot>().With(d => d.Id, Guid.Empty).With(d => d.Size, 2);

        var upsert = dots.RenderUpsert(row, [d => d.Id], OnConflict.DoUpdate, [UpsertSet<Dot>.Inserted(d => d.Size)]).Sql;
        var insert = dots.RenderInsertMany([row]).Sql;
        var executed = await Assert.ThrowsAsync<InvalidOperationException>(() => dots.InsertManyAsync([row]));

        Assert.Equal("INSERT INTO \"dots\" (\"id\", \"size\") VALUES (@p0, @p1) ON CONFLICT (\"id\") DO UPDATE SET \"size\" = @p2", upsert);
        Assert.Equal("INSERT INTO \"dots\" (\"id\", \"size\") VALUES (@p0, @p1)", insert);
        Assert.Equal("the Unit tier opens no connection", executed.Message);
    }

    [Fact(DisplayName = "an EXISTS over a variant counts only rows of its kind")]
    public void Exists_over_a_variant_filters_on_its_kind()
    {
        var sql = new Query<Shape>(ClosedDataSource.Context(), _ => new Circle())
            .WhereExists<Circle>((s, c) => c.Radius == 2).RenderSelect();

        Assert.EndsWith("\"kind\" = 'circle')", sql);
    }

    [Fact(DisplayName = "the discriminator is a non-null text column appended to the descriptor")]
    public void The_discriminator_is_a_column()
    {
        Assert.Equal(new ColumnDescriptor("<discriminator>", "kind", ColumnType.Text, false, false), CircleOnly.Columns[^1]);
        Assert.Throws<ArgumentNullException>(() => global::Neemle.OrmLite.SingleTable.Unknown(null!, "x"));
    }
}
