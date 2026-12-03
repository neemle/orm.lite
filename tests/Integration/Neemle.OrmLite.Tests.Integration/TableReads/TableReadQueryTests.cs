using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Integration.DataOps;
using static Neemle.OrmLite.Tests.Integration.DataOps.Dop;

namespace Neemle.OrmLite.Tests.Integration.TableReads;

// ORML-291 I2 on a real engine: the typed filter, the order by named columns and the page of a whole-row read select exactly the
// rows the expectation names, on a table that no entity class describes. What a test expects is written as plain ids.
public sealed class TableReadQueryTests
{
    private static async Task<DataOpDb> SeedAsync(string engine)
    {
        var db = await DataOpDb.OpenAsync(engine);
        await db.ApplyAsync(b => b
            .CreateTable("tr_rows", t => t
                .Column("id", ColumnType.Int64, false, true)
                .Column("name", ColumnType.Text)
                .Column("rank", ColumnType.Int32)
                .DecimalColumn("amt", 12, 2)
                .JsonbColumn("doc"))
            .InsertData(
                "tr_rows", ["id", "name", "rank", "amt", "doc"],
                [1L, "ann", 2, 1.50m, "{\"k\": \"a\"}"],
                [2L, "bob", 1, 2.25m, "{\"k\": \"b\"}"],
                [3L, null, 2, 0.75m, "{\"k\": \"a\"}"],
                [4L, "dan", null, 10.00m, null],
                [5L, "eve", 3, null, "{\"k\": \"c\"}"],
                [6L, "fay", 1, 2.25m, "{\"k\": \"b\"}"]));
        return db;
    }

    private static long[] Ids(TableReadResult read) => [.. read.Rows.Select(r => (long)r["id"]!)];

    private static async Task<long[]> WhereAsync(DataOpDb db, ColumnPredicate where) =>
        Ids(await db.Db.ReadTableAsync("tr_rows", new TableReadOptions { Where = where, OrderBy = [new TableOrder("id")] }));

    [SkippableTheory(DisplayName = "ORML-291 AC4 an unfiltered read returns every row, a filtered one exactly the rows the predicate selects: decimal compare, JSON key, IN, NOT, NULL tests, AND and OR")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task The_predicate_selects_exactly_its_rows(string engine)
    {
        await using var db = await SeedAsync(engine);

        Assert.Equal(new long[] { 1, 2, 3, 4, 5, 6 }, Ids(await db.Db.ReadTableAsync("tr_rows", new TableReadOptions { OrderBy = [new TableOrder("id")] })));
        Assert.Equal(new long[] { 1, 2, 4, 6 }, await WhereAsync(db, ColumnPredicate.Greater(C("amt"), ColumnValue.Decimal(1.49m))));
        Assert.Equal(new long[] { 2, 4, 6 }, await WhereAsync(db, ColumnPredicate.GreaterOrEqual(C("amt"), ColumnValue.Decimal(2.25m))));
        Assert.Equal(new long[] { 1, 3 }, await WhereAsync(db, ColumnPredicate.Equal(ColumnValue.JsonKeyValue("doc", new JsonKey("k")), T("a"))));
        Assert.Equal(new long[] { 1, 5 }, await WhereAsync(db, ColumnPredicate.In(C("name"), T("ann"), T("eve"), T("zed"))));
        Assert.Equal(new long[] { 3 }, await WhereAsync(db, ColumnPredicate.IsNull(C("name"))));
        Assert.Equal(new long[] { 1, 2, 4, 5, 6 }, await WhereAsync(db, ColumnPredicate.IsNotNull(C("name"))));
        // NOT over a missing value stays unknown, as in the database: row 3 has no name and is not selected by "name <> 'ann'" either way.
        Assert.Equal(new long[] { 2, 4, 5, 6 }, await WhereAsync(db, ColumnPredicate.Not(ColumnPredicate.Equal(C("name"), T("ann")))));
        Assert.Equal(new long[] { 1 }, await WhereAsync(db, ColumnPredicate.And(ColumnPredicate.Equal(C("rank"), I(2)), ColumnPredicate.IsNotNull(C("name")))));
        Assert.Equal(new long[] { 1, 3, 4 }, await WhereAsync(db, ColumnPredicate.Or(ColumnPredicate.Equal(C("rank"), I(2)), ColumnPredicate.IsNull(C("rank")))));
        Assert.Equal(new long[] { 1, 2, 3, 4, 5, 6 }, await WhereAsync(db, ColumnPredicate.Always()));
        Assert.Empty(await WhereAsync(db, ColumnPredicate.Equal(C("name"), T("nobody"))));
    }

    [SkippableTheory(DisplayName = "ORML-291 AC2 AC10 order by two columns ascending and descending puts NULLs last on both engines, Limit and Offset pages cover the table once and Limit 0 reads no row")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Order_and_page(string engine)
    {
        await using var db = await SeedAsync(engine);

        var ascending = await db.Db.ReadTableAsync("tr_rows", new TableReadOptions { OrderBy = [new TableOrder("rank"), new TableOrder("id", true)] });
        Assert.Equal(new long[] { 6, 2, 3, 1, 5, 4 }, Ids(ascending));

        var descending = await db.Db.ReadTableAsync("tr_rows", new TableReadOptions { OrderBy = [new TableOrder("rank", true), new TableOrder("id")] });
        Assert.Equal(new long[] { 5, 1, 3, 2, 6, 4 }, Ids(descending));

        var paged = new List<long>();
        for (var offset = 0; offset < 6; offset += 4)
            paged.AddRange(Ids(await db.Db.ReadTableAsync("tr_rows", new TableReadOptions { OrderBy = [new TableOrder("id")], Limit = 4, Offset = offset })));
        Assert.Equal(new long[] { 1, 2, 3, 4, 5, 6 }, paged);
        Assert.Equal(new long[] { 5, 6 }, Ids(await db.Db.ReadTableAsync("tr_rows", new TableReadOptions { OrderBy = [new TableOrder("id")], Offset = 4 })));

        var none = await db.Db.ReadTableAsync("tr_rows", new TableReadOptions { Limit = 0 });
        Assert.Empty(none.Rows);
        Assert.Equal(5, none.Schema.Columns.Count);
    }

    [SkippableTheory(DisplayName = "ORML-291 AC2 the spelling of a column in an order is accepted as the catalogue spells it, and as any case on a provider that folds names")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Column_spelling_follows_the_provider(string engine)
    {
        await using var db = await SeedAsync(engine);

        var read = db.Postgres
            ? await Assert.ThrowsAsync<TableReadException>(() => db.Db.ReadTableAsync("tr_rows", new TableReadOptions { OrderBy = [new TableOrder("ID")] }))
            : null;

        if (read is not null)
        {
            Assert.Equal(TableReadError.UnknownColumn, read.Error);
            Assert.Equal("ID", read.Column);
            return;
        }
        Assert.Equal(new long[] { 1, 2, 3, 4, 5, 6 }, Ids(await db.Db.ReadTableAsync("TR_ROWS", new TableReadOptions { OrderBy = [new TableOrder("ID")] })));
    }
}
